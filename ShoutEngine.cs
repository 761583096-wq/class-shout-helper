using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace ClassShout
{
    // 播报状态机：负责消息排队、逐条朗读、重复次数、停止指令、播放完成回执。
    // 只在 UI 线程调用（SAPI COM 需要 STA 线程），网络请求一律交给后台线程。
    public sealed class ShoutEngine
    {
        private readonly object _sync = new object();
        private readonly Queue<ShoutMessage> _queue = new Queue<ShoutMessage>();
        private readonly Queue<long> _pendingAck = new Queue<long>();
        private readonly Queue<long> _pendingStopped = new Queue<long>();
        private readonly HashSet<long> _handled = new HashSet<long>();
        private readonly Queue<long> _handledOrder = new Queue<long>();
        private readonly Speaker _speaker;

        private ShoutMessage _current;
        private int _repeatLeft;
        private bool _speakStarted;
        private DateTime _simulateUntil = DateTime.MinValue;
        private DateTime _speakDeadline = DateTime.MaxValue;
        private DateTime _hideAt = DateTime.MaxValue;
        private bool _stopRequested;
        private string _lastText = "";

        public event Action<string, string> MessageShown;   // 文本、署名信息
        public event Action OverlayHide;
        public event Action<string> StateChanged;

        public ShoutEngine(Speaker speaker)
        {
            _speaker = speaker;
        }

        public int QueuedCount { get { lock (_sync) return _queue.Count; } }
        public bool IsPlaying { get { return _current != null; } }
        public string LastText { get { return _lastText; } }

        public void Enqueue(IEnumerable<ShoutMessage> messages)
        {
            lock (_sync)
            {
                foreach (var msg in messages)
                {
                    if (msg == null) continue;
                    // Id<=0 为本机测试消息，不参与去重，也不回执。
                    if (msg.Id > 0)
                    {
                        if (_handled.Contains(msg.Id)) continue;
                        _handled.Add(msg.Id);
                        _handledOrder.Enqueue(msg.Id);
                    }
                    while (_handledOrder.Count > 500)
                    {
                        long old = _handledOrder.Dequeue();
                        _handled.Remove(old);
                    }
                    _queue.Enqueue(msg);
                }
            }
        }

        public void RequestStop()
        {
            _stopRequested = true;
        }

        public List<long> DrainAcks()
        {
            var ids = new List<long>();
            lock (_sync)
            {
                while (_pendingAck.Count > 0) ids.Add(_pendingAck.Dequeue());
            }
            return ids;
        }

        public List<long> DrainStopped()
        {
            var ids = new List<long>();
            lock (_sync)
            {
                while (_pendingStopped.Count > 0) ids.Add(_pendingStopped.Dequeue());
            }
            return ids;
        }

        // 回执失败时放回队列头部，下轮重试（不重复朗读，只补回执）。
        public void RequeueAcks(IList<long> ids)
        {
            if (ids == null || ids.Count == 0) return;
            lock (_sync)
            {
                var rest = new List<long>();
                while (_pendingAck.Count > 0) rest.Add(_pendingAck.Dequeue());
                foreach (long id in ids) _pendingAck.Enqueue(id);
                foreach (long id in rest) _pendingAck.Enqueue(id);
            }
        }

        public void Tick()
        {
            if (_stopRequested)
            {
                _stopRequested = false;
                // 被停止的当前条与排队条：上报"已停止"，避免手机端一直显示"播报中"。
                lock (_sync)
                {
                    if (_current != null && _current.Id > 0) _pendingStopped.Enqueue(_current.Id);
                    foreach (var msg in _queue)
                        if (msg.Id > 0) _pendingStopped.Enqueue(msg.Id);
                    _queue.Clear();
                }
                if (_speaker != null) _speaker.Stop();
                FinishCurrent(false);
                RaiseHide();
                RaiseState("已停止播报，队列已清空");
                return;
            }

            if (_current == null)
            {
                ShoutMessage next = null;
                lock (_sync)
                {
                    if (_queue.Count > 0) next = _queue.Dequeue();
                }
                if (next != null) StartMessage(next);
                else if (_hideAt != DateTime.MaxValue && DateTime.Now >= _hideAt)
                {
                    _hideAt = DateTime.MaxValue;
                    RaiseHide();
                }
                return;
            }

            // 当前消息：等待这一遍朗读结束
            bool finished;
            if (_simulateUntil != DateTime.MinValue)
            {
                finished = DateTime.Now >= _simulateUntil;
            }
            else
            {
                finished = _speaker == null || !_speaker.IsSpeaking;
                if (!finished && DateTime.Now > _speakDeadline)
                {
                    Logger.Write("朗读超时看门狗触发，强制结束本条：" + _current.Id);
                    if (_speaker != null) _speaker.Stop();
                    finished = true;
                }
            }
            if (!_speakStarted || !finished) return;

            if (_repeatLeft > 1)
            {
                _repeatLeft--;
                BeginPass();
                return;
            }
            long id = _current.Id;
            FinishCurrent(true);
            if (id > 0)
            {
                lock (_sync) _pendingAck.Enqueue(id);
            }
            _hideAt = DateTime.Now.AddSeconds(8);
        }

        private void StartMessage(ShoutMessage msg)
        {
            _current = msg;
            _repeatLeft = Math.Max(1, msg.Repeat);
            _lastText = msg.Text;
            string meta = (string.IsNullOrEmpty(msg.Sender) ? "" : msg.Sender + " · ") +
                          DateTime.Now.ToString("HH:mm:ss") + " · 共 " + _repeatLeft + " 遍";
            var handler = MessageShown;
            if (handler != null) handler(msg.Text, meta);
            RaiseState("正在播报：" + Trim(msg.Text, 40));
            Logger.Write("开始播报 #" + msg.Id + "（" + _repeatLeft + " 遍）：" + Trim(msg.Text, 80));
            BeginPass();
        }

        private void BeginPass()
        {
            _speakStarted = true;
            _simulateUntil = DateTime.MinValue;
            int estimatedMs = AppConfig.Clamp(_current.Text.Length * 260, 2500, 60000);
            _speakDeadline = DateTime.Now.AddMilliseconds(estimatedMs * 3 + 15000);

            bool chineseVoice = _speaker != null && _speaker.VoiceName != "none";
            if (!chineseVoice)
            {
                // 没有中文语音：只显示大字，按字数估算展示时长，不发出乱码朗读。
                _simulateUntil = DateTime.Now.AddMilliseconds(estimatedMs);
                return;
            }
            if (!_speaker.SpeakAsync(_current.Text))
            {
                Logger.Write("语音不可用，本条只显示大字");
                _simulateUntil = DateTime.Now.AddMilliseconds(estimatedMs);
            }
        }

        private void FinishCurrent(bool logPlayed)
        {
            if (_current != null && logPlayed)
                Logger.Write("播报完成 #" + _current.Id);
            _current = null;
            _speakStarted = false;
            _simulateUntil = DateTime.MinValue;
            _speakDeadline = DateTime.MaxValue;
        }

        private void RaiseHide()
        {
            var handler = OverlayHide;
            if (handler != null) handler();
        }

        private void RaiseState(string text)
        {
            var handler = StateChanged;
            if (handler != null) handler(text);
        }

        private static string Trim(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }
    }
}
