using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace ClassShout
{
    // 端到端实测：按真实客户端的方式跑（独立线程轮询 + 100ms 播报循环），
    // 验证"手机发送 → 班级电脑朗读 → 回执 → 在线状态"全链路，并测量延迟。
    public static class E2E
    {
        public static int Run(string baseUrl)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            ApiClient.TryEnableTls12();
            var cfg = new AppConfig
            {
                BaseUrl = baseUrl.TrimEnd('/'),
                ClientId = "e2e-" + Guid.NewGuid().ToString("N").Substring(0, 8)
            };
            var api = new ApiClient(cfg);

            string created = Post(baseUrl + "/api/shout/classes", "{\"name\":\"端到端实测\"}");
            string code = Json.GetString(Json.ParseObject(created), "code");
            cfg.ClassCode = code;
            Console.WriteLine("测试班级码：" + code);

            // 走 MAC 自动认班路径（模拟开机还原后客户端只带 MAC 的场景）
            string mac = DeviceIdentity.GetPrimaryMac();
            if (mac.Length > 0)
            {
                api.DeviceBind(mac, DeviceIdentity.GetHostName(), code);
                var check = api.DeviceCheck(mac, DeviceIdentity.GetHostName());
                string boundCode = Json.GetString(check, "classCode");
                Console.WriteLine("MAC 自动认班结果：" + boundCode);
                if (boundCode != code) { Console.WriteLine("FAIL：认班班级不一致"); return 1; }
            }

            using (var speaker = Speaker.Create())
            {
                var engine = new ShoutEngine(speaker);
                var sendTime = DateTime.MinValue;
                var firstShown = TimeSpan.Zero;
                engine.MessageShown += (text, meta) =>
                {
                    firstShown = DateTime.Now - sendTime;
                    Console.WriteLine("大屏显示：" + text + "（" + meta + "），距发送 " + firstShown.TotalSeconds.ToString("0.0") + " 秒");
                };

                sendTime = DateTime.Now;
                string sendBody = Post(baseUrl + "/api/shout/send",
                    "{\"classCode\":\"" + code + "\",\"text\":\"端到端测试，请同学们保持安静\",\"sender\":\"实测\",\"repeat\":1}");
                long messageId = Json.GetLong(Json.ParseObject(sendBody), "id", 0);
                Console.WriteLine("已发送消息 id=" + messageId + "，等待班级电脑轮询朗读（真实发声）…");

                var sw = Stopwatch.StartNew();
                var acked = new List<long>();
                var lastPoll = DateTime.MinValue;
                bool stopCommandSent = false;
                while (sw.ElapsedMilliseconds < 45000)
                {
                    if ((DateTime.Now - lastPoll).TotalMilliseconds >= 1500)
                    {
                        lastPoll = DateTime.Now;
                        var result = api.Poll(speaker == null ? "none" : speaker.VoiceName, "e2e");
                        engine.Enqueue(result.Messages);
                        var cmdIds = new List<long>();
                        foreach (var cmd in result.Commands)
                        {
                            Console.WriteLine("收到指令：" + cmd.Type);
                            if (cmd.Type == "stop") engine.RequestStop();
                            if (cmd.Id > 0) cmdIds.Add(cmd.Id);
                        }
                        var ackIds = engine.DrainAcks();
                        var stoppedIds = engine.DrainStopped();
                        if (stoppedIds.Count > 0)
                            Console.WriteLine("上报已停止：" + string.Join(",", stoppedIds.ConvertAll(x => x.ToString()).ToArray()));
                        if (ackIds.Count > 0 || cmdIds.Count > 0 || stoppedIds.Count > 0)
                        {
                            api.Ack(ackIds, cmdIds, stoppedIds);
                            foreach (long id in ackIds)
                            {
                                acked.Add(id);
                                Console.WriteLine("已回执 id=" + id + "，距发送 " + (DateTime.Now - sendTime).TotalSeconds.ToString("0.0") + " 秒");
                            }
                        }
                    }
                    engine.Tick();

                    // 第二条消息验证"停止播报"
                    if (acked.Count == 1 && !stopCommandSent)
                    {
                        stopCommandSent = true;
                        Post(baseUrl + "/api/shout/send",
                            "{\"classCode\":\"" + code + "\",\"text\":\"这条消息很长，用来验证停止播报是否会立刻中断朗读，同学们请安静听讲\",\"repeat\":3}");
                        Thread.Sleep(2500);
                        Post(baseUrl + "/api/shout/command", "{\"classCode\":\"" + code + "\",\"type\":\"stop\"}");
                        Console.WriteLine("已发送长消息（重复 3 遍）并下发停止指令");
                    }
                    if (stopCommandSent && acked.Count >= 1 && !engine.IsPlaying && engine.QueuedCount == 0 &&
                        sw.ElapsedMilliseconds > 15000) break;
                    Thread.Sleep(100);
                }

                Console.WriteLine("回执消息数：" + acked.Count);
                string history = Get(baseUrl + "/api/shout/history?classCode=" + code + "&limit=5");
                Console.WriteLine("历史记录：" + history);
                string status = Get(baseUrl + "/api/shout/status?classCode=" + code);
                Console.WriteLine("班级状态：" + status);

                bool ok = acked.Contains(messageId) && firstShown.TotalSeconds > 0 && firstShown.TotalSeconds < 10;
                if (mac.Length > 0) Post(baseUrl + "/api/shout/device/unbind", "{\"mac\":\"" + mac + "\"}");
                api.DeleteClass(code);
                Console.WriteLine("测试班级 " + code + " 已清理");
                Console.WriteLine(ok ? "E2E PASS" : "E2E FAIL");
                return ok ? 0 : 1;
            }
        }

        private static string Post(string url, string json)
        {
            var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            ApiClient.ApplyWebRequestDefaults(request);
            byte[] payload = new System.Text.UTF8Encoding(false).GetBytes(json);
            request.ContentLength = payload.Length;
            using (var stream = request.GetRequestStream()) stream.Write(payload, 0, payload.Length);
            using (var response = (System.Net.HttpWebResponse)request.GetResponse())
            using (var reader = new System.IO.StreamReader(response.GetResponseStream(), System.Text.Encoding.UTF8))
                return reader.ReadToEnd();
        }

        private static string Get(string url)
        {
            var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            ApiClient.ApplyWebRequestDefaults(request);
            using (var response = (System.Net.HttpWebResponse)request.GetResponse())
            using (var reader = new System.IO.StreamReader(response.GetResponseStream(), System.Text.Encoding.UTF8))
                return reader.ReadToEnd();
        }
    }
}
