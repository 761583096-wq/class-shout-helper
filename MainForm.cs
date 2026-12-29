using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace ClassShout
{
    public sealed class MainForm : Form
    {
        public const string Version = "1.0.0";

        private readonly AppConfig _cfg;
        private readonly ApiClient _api;
        private readonly Speaker _speaker;
        private readonly ShoutEngine _engine;
        private readonly OverlayForm _overlay;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly NotifyIcon _tray;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly string _mac;
        private readonly string _host;

        private volatile bool _exit;
        private volatile bool _needsBind;
        private bool _bound;
        private bool _probed;
        private bool _online;
        private int _failCount;
        private string _status = "正在启动…";
        private string _note = "";
        private DateTime _lastPoll = DateTime.MinValue;

        private readonly Label _lblStatus;
        private readonly Label _lblVoice;
        private readonly Label _lblDevice;
        private readonly Label _lblQueue;
        private readonly Label _lblLast;
        private readonly TextBox _txtClassCode;
        private readonly Button _btnBind;
        private readonly TrackBar _volume;
        private readonly TrackBar _rate;
        private readonly Label _lblVolume;
        private readonly Label _lblRate;
        private readonly CheckBox _chkAutoStart;
        private readonly CheckBox _chkTopFull;

        public MainForm()
        {
            Text = "班级喊话助手 · 班级电脑端 " + Version;
            Width = 640;
            Height = 560;
            MinimumSize = new Size(600, 540);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 10f);
            BackColor = Color.White;

            _cfg = AppConfig.Load();
            _mac = DeviceIdentity.GetPrimaryMac();
            _host = DeviceIdentity.GetHostName();
            _api = new ApiClient(_cfg);
            _speaker = Speaker.Create();
            _engine = new ShoutEngine(_speaker);
            _overlay = new OverlayForm();
            _engine.MessageShown += (text, meta) => _overlay.ShowMessage(text, meta, _cfg.Volume);
            _engine.OverlayHide += () => _overlay.HideOverlay();

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 11,
                Padding = new Padding(16),
                AutoScroll = true
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(layout);

            _lblStatus = MakeValue(layout, "连接状态", _status, 0);
            _lblDevice = MakeValue(layout, "本机 MAC", string.IsNullOrEmpty(_mac) ? "未检测到（将使用固定班级码）" : _mac, 1);
            _lblVoice = MakeValue(layout, "语音", _speaker == null ? "不可用（只显示大字）" : _speaker.VoiceName, 2);
            _lblQueue = MakeValue(layout, "播报队列", "0 条待播", 3);
            _lblLast = MakeValue(layout, "最近一条", "（还没有）", 4);

            layout.Controls.Add(new Label { Text = "班级码", Anchor = AnchorStyles.Left, AutoSize = true }, 0, 5);
            var bindPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
            _txtClassCode = new TextBox { Text = _cfg.ClassCode, Width = 120, Font = new Font("Consolas", 12f) };
            _btnBind = new Button { Text = "绑定本机到此班级", AutoSize = true, Height = 32 };
            _btnBind.Click += (s, e) => BindManually();
            bindPanel.Controls.Add(_txtClassCode);
            bindPanel.Controls.Add(_btnBind);
            layout.Controls.Add(bindPanel, 1, 5);

            layout.Controls.Add(new Label { Text = "音量", Anchor = AnchorStyles.Left, AutoSize = true }, 0, 6);
            _volume = new TrackBar { Minimum = 0, Maximum = 100, Value = _cfg.Volume, TickFrequency = 10, Dock = DockStyle.Fill };
            _lblVolume = new Label { Text = _cfg.Volume + " / 100", AutoSize = true };
            _volume.ValueChanged += (s, e) =>
            {
                _cfg.Volume = _volume.Value;
                _lblVolume.Text = _cfg.Volume + " / 100";
                if (_speaker != null) _speaker.SetVolume(_cfg.Volume);
            };
            var volPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Fill, AutoSize = true };
            _volume.Width = 320;
            volPanel.Controls.Add(_volume);
            volPanel.Controls.Add(_lblVolume);
            layout.Controls.Add(volPanel, 1, 6);

            layout.Controls.Add(new Label { Text = "语速", Anchor = AnchorStyles.Left, AutoSize = true }, 0, 7);
            _rate = new TrackBar { Minimum = -10, Maximum = 10, Value = _cfg.Rate, TickFrequency = 2, Width = 320 };
            _lblRate = new Label { Text = _cfg.Rate + "（0 为正常）", AutoSize = true };
            _rate.ValueChanged += (s, e) =>
            {
                _cfg.Rate = _rate.Value;
                _lblRate.Text = _cfg.Rate + "（0 为正常）";
                if (_speaker != null) _speaker.SetRate(_cfg.Rate);
            };
            var ratePanel = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Fill, AutoSize = true };
            ratePanel.Controls.Add(_rate);
            ratePanel.Controls.Add(_lblRate);
            layout.Controls.Add(ratePanel, 1, 7);

            var options = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Fill, AutoSize = true };
            _chkAutoStart = new CheckBox { Text = "开机自动启动", AutoSize = true, Checked = StartupHelper.IsEnabled() };
            _chkAutoStart.CheckedChanged += (s, e) =>
            {
                try { StartupHelper.SetEnabled(_chkAutoStart.Checked); }
                catch (Exception ex) { MessageBox.Show(this, "设置开机自启失败：" + ex.Message); }
            };
            _chkTopFull = new CheckBox { Text = "大字默认全屏", AutoSize = true, Checked = _cfg.FullScreen };
            _chkTopFull.CheckedChanged += (s, e) =>
            {
                _cfg.FullScreen = _chkTopFull.Checked;
                if (_overlay.FullMode != _cfg.FullScreen) _overlay.ToggleFull();
            };
            options.Controls.Add(_chkAutoStart);
            options.Controls.Add(_chkTopFull);
            layout.Controls.Add(options, 1, 8);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            AddButton(buttons, "测试语音", () => TestVoice());
            AddButton(buttons, "停止播报", () => _engine.RequestStop());
            AddButton(buttons, "显示大字窗口", () => _overlay.ShowMessage("班级喊话助手已就绪", "这是一条预览，不会回执", _cfg.Volume));
            AddButton(buttons, "打开大屏页（兜底）", () =>
            {
                try { Process.Start(_cfg.BaseUrl + "/board"); } catch (Exception ex) { MessageBox.Show(ex.Message); }
            });
            AddButton(buttons, "保存设置", () =>
            {
                try { _cfg.Save(); MessageBox.Show(this, "已保存到 " + AppConfig.FilePath); }
                catch (Exception ex) { MessageBox.Show(this, "保存失败：" + ex.Message); }
            });
            AddButton(buttons, "打开日志目录", () =>
            {
                try { Process.Start("explorer.exe", AppConfig.DataDirectory); } catch { }
            });
            layout.Controls.Add(buttons, 1, 9);

            layout.Controls.Add(new Label
            {
                Text = "说明：窗口最小化后仍在右下角托盘运行；右键托盘图标可退出。\n" +
                       "关机还原的机器只要装过一次，重启后按网卡 MAC 自动认班。",
                Dock = DockStyle.Fill,
                ForeColor = Color.Gray,
                AutoSize = false,
                Height = 60
            }, 1, 10);

            _tray = new NotifyIcon
            {
                Text = "班级喊话助手",
                Icon = SystemIcons.Information,
                Visible = true,
                ContextMenuStrip = BuildTrayMenu()
            };
            _tray.DoubleClick += (s, e) => RestoreWindow();

            _timer = new System.Windows.Forms.Timer { Interval = 100 };
            _timer.Tick += (s, e) => UiTick();
            _timer.Start();

            Shown += (s, e) => StartPolling();
            FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    HideToTray();
                }
                else
                {
                    Shutdown();
                }
            };
        }

        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开主界面", null, (s, e) => RestoreWindow());
            menu.Items.Add("停止播报", null, (s, e) => _engine.RequestStop());
            menu.Items.Add("测试语音", null, (s, e) => TestVoice());
            menu.Items.Add("退出", null, (s, e) => { Shutdown(); Application.Exit(); });
            return menu;
        }

        private static Button AddButton(FlowLayoutPanel panel, string text, Action action)
        {
            var btn = new Button { Text = text, AutoSize = true, Height = 32, Margin = new Padding(0, 0, 8, 8) };
            btn.Click += (s, e) => action();
            panel.Controls.Add(btn);
            return btn;
        }

        private Label MakeValue(TableLayoutPanel layout, string name, string value, int row)
        {
            layout.Controls.Add(new Label { Text = name, Anchor = AnchorStyles.Left, AutoSize = true, ForeColor = Color.DimGray }, 0, row);
            var label = new Label { Text = value, Dock = DockStyle.Fill, AutoSize = false, Height = 30, AutoEllipsis = true };
            layout.Controls.Add(label, 1, row);
            return label;
        }

        private void RestoreWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void HideToTray()
        {
            Hide();
            _tray.ShowBalloonTip(2000, "班级喊话助手", "仍在后台接收喊话。右键图标可退出。", ToolTipIcon.Info);
        }

        private void TestVoice()
        {
            _engine.Enqueue(new[]
            {
                new ShoutMessage { Id = -DateTime.Now.Ticks, Text = "同学们好，班级喊话助手已经就绪，现在可以接收老师的通知。", Sender = "本机测试", Repeat = 1 }
            });
        }

        private void UiTick()
        {
            try { _engine.Tick(); }
            catch (Exception ex) { Logger.Write("播报循环异常：" + ex); }

            _lblStatus.Text = (_online ? "已连接 · " : "未连接 · ") + _status +
                              (_lastPoll == DateTime.MinValue ? "" : " · 最近轮询 " + _lastPoll.ToString("HH:mm:ss"));
            _lblStatus.ForeColor = _online ? Color.ForestGreen : Color.Firebrick;
            _lblQueue.Text = _engine.QueuedCount + " 条待播" + (_engine.IsPlaying ? "，正在播报" : "");
            _lblLast.Text = string.IsNullOrEmpty(_engine.LastText) ? "（还没有）" : _engine.LastText;
            if (_note.Length > 0 && !_lblDevice.Text.EndsWith(_note)) _lblDevice.Text = _mac + " · " + _note;
            _btnBind.Enabled = _needsBind || !_bound;
        }

        private void SetStatus(string text, bool online)
        {
            _status = text;
            _online = online;
        }

        private void StartPolling()
        {
            var thread = new Thread(PollLoop) { IsBackground = true, Name = "shout-poll" };
            thread.Start();
        }

        private void BindManually()
        {
            string code = _txtClassCode.Text.Trim();
            if (code.Length == 0)
            {
                MessageBox.Show(this, "请输入班级码");
                return;
            }
            _btnBind.Enabled = false;
            new Thread(() =>
            {
                try
                {
                    if (_cfg.Mode == "auto" && _mac.Length > 0)
                    {
                        _api.ProbeDeviceBinding(_mac, _host);
                        if (_api.DeviceBindingSupported)
                        {
                            _api.DeviceBind(_mac, _host, code);
                            _note = "已按 MAC 绑定，重启自动认班";
                        }
                        else
                        {
                            _note = "云端未启用自动认班，使用固定班级码";
                        }
                    }
                    _cfg.ClassCode = code;
                    _cfg.Save();
                    _needsBind = false;
                    _bound = true;
                    SetStatus("已绑定班级 " + code, false);
                    Logger.Write("手动绑定班级 " + code);
                }
                catch (Exception ex)
                {
                    SetStatus(ex.Message, false);
                    Logger.Write("绑定失败：" + ex.Message);
                }
                _wake.Set();
            }) { IsBackground = true }.Start();
        }

        private void PollLoop()
        {
            Logger.Write("客户端启动 " + Version + "，MAC=" + _mac + "，模式=" + _cfg.Mode + "，班级码=" + _cfg.ClassCode);
            Logger.Write("TLS1.2 可用：" + ApiClient.Tls12Available);
            while (!_exit)
            {
                try
                {
                    if (!_bound && !_needsBind) EnsureBound();
                    if (_bound && !_needsBind) PollOnce();
                }
                catch (Exception ex)
                {
                    _failCount++;
                    SetStatus(ex.Message, false);
                    if (_failCount == 1 || _failCount % 30 == 0) Logger.Write("轮询异常（第 " + _failCount + " 次）：" + ex.Message);
                }
                _wake.WaitOne(_bound && !_needsBind ? _cfg.PollIntervalMs : 5000);
            }
        }

        private void EnsureBound()
        {
            SetStatus("正在连接服务器…", false);
            if (_cfg.Mode != "auto" || _mac.Length == 0)
            {
                _bound = true;
                _note = "固定班级码模式";
                return;
            }
            if (!_probed)
            {
                _probed = true;
                _api.ProbeDeviceBinding(_mac, _host);
            }
            if (!_api.DeviceBindingSupported)
            {
                _bound = true;
                _note = "云端未启用 MAC 认班，使用固定班级码";
                Logger.Write(_note);
                return;
            }
            var result = _api.DeviceCheck(_mac, _host);
            bool bound = false;
            object rawBound;
            if (result.TryGetValue("bound", out rawBound) && rawBound is bool) bound = (bool)rawBound;
            if (bound)
            {
                string code = Json.GetString(result, "classCode");
                if (!string.IsNullOrEmpty(code)) _cfg.ClassCode = code;
                _bound = true;
                _note = "已按 MAC 自动认班";
                SetStatus("已自动认班 " + _cfg.ClassCode, false);
                Logger.Write("MAC 自动认班成功，班级码 " + _cfg.ClassCode);
            }
            else
            {
                _needsBind = true;
                _note = "等待绑定班级";
                SetStatus("本机未绑定班级，请在窗口输入班级码后点击绑定", false);
            }
        }

        private void PollOnce()
        {
            PollResult result;
            try
            {
                result = _api.Poll(_speaker == null ? "none" : _speaker.VoiceName, Version);
            }
            catch (ApiException ex)
            {
                if (ex.Message == "class_not_found")
                {
                    _bound = false;
                    _probed = false;
                    if (_cfg.Mode == "auto") _needsBind = true;
                    throw new ApiException("班级码 " + _cfg.ClassCode + " 不存在，请重新绑定");
                }
                throw;
            }

            _failCount = 0;
            _lastPoll = DateTime.Now;
            SetStatus("班级 " + (string.IsNullOrEmpty(result.ClassName) ? _cfg.ClassCode : result.ClassName), true);

            _engine.Enqueue(result.Messages);

            var commandIds = new List<long>();
            foreach (var cmd in result.Commands)
            {
                ApplyCommand(cmd);
                if (cmd.Id > 0) commandIds.Add(cmd.Id);
            }

            var messageIds = _engine.DrainAcks();
            var stoppedIds = _engine.DrainStopped();
            if (messageIds.Count > 0 || commandIds.Count > 0 || stoppedIds.Count > 0)
            {
                try
                {
                    _api.Ack(messageIds, commandIds, stoppedIds);
                }
                catch (Exception ex)
                {
                    _engine.RequeueAcks(messageIds);
                    Logger.Write("回执失败，稍后重试：" + ex.Message);
                }
            }
        }

        private void ApplyCommand(ShoutCommand cmd)
        {
            Logger.Write("收到指令 " + cmd.Type + " " + (cmd.Value.HasValue ? cmd.Value.Value.ToString() : ""));
            switch (cmd.Type)
            {
                case "stop":
                    _engine.RequestStop();
                    break;
                case "volume":
                    if (!cmd.Value.HasValue) break;
                    _cfg.Volume = AppConfig.Clamp(cmd.Value.Value, 0, 100);
                    BeginInvoke((Action)(() =>
                    {
                        _volume.Value = _cfg.Volume;
                        if (_speaker != null) _speaker.SetVolume(_cfg.Volume);
                    }));
                    break;
                case "rate":
                    if (!cmd.Value.HasValue) break;
                    _cfg.Rate = AppConfig.Clamp(cmd.Value.Value, -10, 10);
                    BeginInvoke((Action)(() =>
                    {
                        _rate.Value = _cfg.Rate;
                        if (_speaker != null) _speaker.SetRate(_cfg.Rate);
                    }));
                    break;
            }
        }

        private void Shutdown()
        {
            _exit = true;
            _wake.Set();
            try { _engine.RequestStop(); } catch { }
            try { if (_speaker != null) _speaker.Stop(); } catch { }
            try { _tray.Visible = false; } catch { }
        }
    }
}
