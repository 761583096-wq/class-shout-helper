using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace ClassShout
{
    // 可重复执行的验证程序：
    //   ClassShoutTests.exe           运行本地测试（JSON、MAC、语音、播报状态机）
    //   ClassShoutTests.exe --live    额外运行真实服务器联调（会新建一个专用测试班级，结束后自动删除）
    //   ClassShoutTests.exe --e2e     端到端实测（真实朗读 + 延迟 + 停止指令 + 在线状态）
    public static class TestHarness
    {
        private static int _failed;
        private static int _passed;

        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            ApiClient.TryEnableTls12();
            if (args.Length > 0 && args[0] == "--e2e")
                return E2E.Run(args.Length > 1 ? args[1] : new AppConfig().BaseUrl);
            Console.WriteLine("TLS1.2 已启用：" + ApiClient.Tls12Available);
            bool live = args.Length > 0 && args[0] == "--live";
            string baseUrl = args.Length > 1 ? args[1] : new AppConfig().BaseUrl;

            Run("JSON 解析轮询响应", TestJsonPoll);
            Run("JSON 转义与回读", TestJsonEscape);
            Run("配置参数边界", TestConfigClamp);
            Run("读取本机 MAC", TestMac);
            Run("中文语音朗读与停止", TestSpeaker);
            Run("播报状态机（含重复与停止）", TestEngine);
            if (live) Run("真实服务器发送→轮询→回执", () => TestLive(baseUrl));

            Console.WriteLine();
            Console.WriteLine("通过 " + _passed + " 项，失败 " + _failed + " 项");
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            Console.WriteLine("== " + name);
            try
            {
                test();
                _passed++;
                Console.WriteLine("   PASS");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("   FAIL: " + ex.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void TestJsonPoll()
        {
            const string body = "{\"ok\":true,\"className\":\"我的班级\",\"serverTime\":\"2026-12-29T10:00:00Z\"," +
                "\"messages\":[{\"id\":101,\"text\":\"请同学们回到座位，带上生物书\\n第二行\\\"引号\\\"\",\"sender\":\"张老师\",\"repeat\":2,\"createdAt\":\"2026-12-29T10:00:00Z\"}]," +
                "\"commands\":[{\"id\":5,\"type\":\"volume\",\"value\":80},{\"id\":6,\"type\":\"stop\",\"value\":null}]}";
            var root = Json.ParseObject(body);
            Assert(Json.GetString(root, "className") == "我的班级", "className 解析错误");
            var messages = Json.GetArray(root, "messages");
            Assert(messages.Count == 1, "messages 数量错误");
            var msg = (Dictionary<string, object>)messages[0];
            Assert(Json.GetLong(msg, "id", 0) == 101, "id 解析错误");
            Assert(Json.GetInt(msg, "repeat", 1) == 2, "repeat 解析错误");
            string text = Json.GetString(msg, "text");
            Assert(text.Contains("生物书\n第二行\"引号\""), "中文与转义解析错误：" + text);
            var commands = Json.GetArray(root, "commands");
            Assert(commands.Count == 2, "commands 数量错误");
            var first = (Dictionary<string, object>)commands[0];
            Assert(Json.GetInt(first, "value", -1) == 80, "指令 value 解析错误");
            object nullValue;
            var second = (Dictionary<string, object>)commands[1];
            Assert(second.TryGetValue("value", out nullValue) && nullValue == null, "null value 解析错误");
        }

        private static void TestJsonEscape()
        {
            string original = "中文\"引号\"\\反斜杠\n换行\t制表" + '\u0001';
            string escaped = Json.Escape(original);
            var parsed = Json.ParseObject("{\"text\":" + escaped + "}");
            Assert(Json.GetString(parsed, "text") == original, "转义后回读不一致");
        }

        private static void TestConfigClamp()
        {
            Assert(AppConfig.Clamp(150, 0, 100) == 100, "音量上限错误");
            Assert(AppConfig.Clamp(-20, 0, 100) == 0, "音量下限错误");
            Assert(AppConfig.Clamp(-20, -10, 10) == -10, "语速下限错误");
            var cfg = new AppConfig();
            Assert(cfg.BaseUrl.StartsWith("https://"), "默认服务器地址异常");
            string url = cfg.PollUrl("Microsoft Huihui Desktop", "1.0.0");
            Assert(url.Contains("clientType=win7-exe"), "轮询 URL 缺少客户端类型");
            Assert(url.Contains("voice=Microsoft%20Huihui%20Desktop"), "轮询 URL 语音参数编码错误：" + url);
        }

        private static void TestMac()
        {
            string mac = DeviceIdentity.GetPrimaryMac();
            Console.WriteLine("   MAC=" + mac + "，主机=" + DeviceIdentity.GetHostName());
            Assert(!string.IsNullOrEmpty(mac), "未读到 MAC（虚拟机或无网卡时可接受，但自动认班不可用）");
            Assert(mac.Length == 17, "MAC 格式异常");
        }

        private static void TestSpeaker()
        {
            var voices = Speaker.ListVoices();
            Console.WriteLine("   语音列表：" + string.Join("；", voices.ToArray()));
            using (var speaker = Speaker.Create())
            {
                Assert(speaker != null, "SAPI 初始化失败");
                Console.WriteLine("   选中语音：" + speaker.VoiceName);
                if (speaker.VoiceName == "none")
                {
                    Console.WriteLine("   本机无中文语音，跳过朗读断言（客户端将只显示大字）");
                    return;
                }
                Assert(speaker.SpeakAsync("请同学们回到座位"), "启动朗读失败");
                var sw = Stopwatch.StartNew();
                bool finished = false;
                while (sw.ElapsedMilliseconds < 20000)
                {
                    Thread.Sleep(150);
                    if (!speaker.IsSpeaking) { finished = true; break; }
                }
                Console.WriteLine("   朗读耗时约 " + sw.ElapsedMilliseconds + " ms");
                Assert(finished, "朗读 20 秒内未结束");
                Assert(speaker.SpeakAsync("这是一段用于验证停止功能的长语音，请同学们保持安静，不要讲话，认真听老师通知。"), "第二次朗读启动失败");
                Thread.Sleep(500);
                speaker.Stop();
                Thread.Sleep(500);
                Assert(!speaker.IsSpeaking, "停止指令后仍在朗读");
            }
        }

        private static void TestEngine()
        {
            var engine = new ShoutEngine(null); // 无语音：走模拟时长路径，便于无音箱环境验证
            var acks = new List<long>();
            engine.Enqueue(new[]
            {
                new ShoutMessage { Id = 1, Text = "短", Repeat = 1 },
                new ShoutMessage { Id = 1, Text = "短", Repeat = 1 }, // 重复 id 应被去重
                new ShoutMessage { Id = 2, Text = "第二条", Repeat = 1 }
            });
            Assert(engine.QueuedCount == 2, "消息去重失败，队列=" + engine.QueuedCount);

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 15000)
            {
                engine.Tick();
                acks.AddRange(engine.DrainAcks());
                if (acks.Count == 2 && !engine.IsPlaying) break;
                Thread.Sleep(100);
            }
            Assert(acks.Count == 2 && acks[0] == 1 && acks[1] == 2,
                "顺序播报与回执失败，回执数=" + acks.Count);

            // 停止指令：应清空队列且不产生回执
            engine.Enqueue(new[] { new ShoutMessage { Id = 3, Text = "会被停止", Repeat = 1 } });
            engine.Tick();
            Assert(engine.IsPlaying, "第三条未开始播报");
            engine.RequestStop();
            engine.Tick();
            Assert(!engine.IsPlaying && engine.QueuedCount == 0, "停止后仍有播报或队列");
            Assert(engine.DrainAcks().Count == 0, "被停止的消息不应回执为已播");
            var stopped = engine.DrainStopped();
            Assert(stopped.Count == 1 && stopped[0] == 3, "被停止的消息应上报已停止，实际=" + stopped.Count);
        }

        private static void TestLive(string baseUrl)
        {
            var cfg = new AppConfig { BaseUrl = baseUrl.TrimEnd('/'), ClassCode = "" };
            var api = new ApiClient(cfg);
            string classesBody = api.CheckClasses();
            Console.WriteLine("   班级列表：" + classesBody);

            // 建一个专用测试班级，避免向正式班级发送会被朗读的消息
            string created = PostRaw(baseUrl + "/api/shout/classes", "{\"name\":\"客户端联调测试\"}");
            var createdObj = Json.ParseObject(created);
            string code = Json.GetString(createdObj, "code");
            Assert(!string.IsNullOrEmpty(code), "创建测试班级失败：" + created);
            cfg.ClassCode = code;
            Console.WriteLine("   测试班级码：" + code);

            cfg.ClientId = "test-client-" + Guid.NewGuid().ToString("N").Substring(0, 8);

            string sendBody = PostRaw(baseUrl + "/api/shout/send",
                "{\"classCode\":\"" + code + "\",\"text\":\"联调测试消息\",\"sender\":\"自动化测试\",\"repeat\":1}");
            long id = Json.GetLong(Json.ParseObject(sendBody), "id", 0);
            Assert(id > 0, "发送失败：" + sendBody);

            PollResult result = api.Poll("test-voice", "test");
            Assert(result.Messages.Count == 1 && result.Messages[0].Id == id, "轮询未取到刚发送的消息");
            api.Ack(new List<long> { id }, new List<long>());

            PollResult again = api.Poll("test-voice", "test");
            Assert(again.Messages.Count == 0, "回执后消息仍被重复下发");

            // 停止播报：消息应进入 stopped，且不再下发、不计入待播数量
            string stopSend = PostRaw(baseUrl + "/api/shout/send",
                "{\"classCode\":\"" + code + "\",\"text\":\"会被停止的消息\"}");
            long stopId = Json.GetLong(Json.ParseObject(stopSend), "id", 0);
            Assert(api.Poll("test-voice", "test").Messages.Count == 1, "停止测试消息未下发");
            api.Ack(new List<long>(), new List<long>(), new List<long> { stopId });
            Assert(api.Poll("test-voice", "test").Messages.Count == 0, "已停止的消息仍被重复下发");
            string statusBody = GetRaw(baseUrl + "/api/shout/status?classCode=" + code);
            Assert(statusBody.IndexOf("\"pendingCount\":0", StringComparison.Ordinal) >= 0, "已停止消息仍计入待播：" + statusBody);
            string historyBody = GetRaw(baseUrl + "/api/shout/history?classCode=" + code + "&limit=5");
            Assert(historyBody.IndexOf("\"stopped\"", StringComparison.Ordinal) >= 0, "历史记录未出现已停止状态：" + historyBody);
            Console.WriteLine("   停止播报状态验证完成");

            string cmdBody = PostRaw(baseUrl + "/api/shout/command",
                "{\"classCode\":\"" + code + "\",\"type\":\"volume\",\"value\":70}");
            long cmdId = Json.GetLong(Json.ParseObject(cmdBody), "id", 0);
            PollResult withCmd = api.Poll("test-voice", "test");
            Assert(withCmd.Commands.Count == 1 && withCmd.Commands[0].Id == cmdId &&
                   withCmd.Commands[0].Value.HasValue && withCmd.Commands[0].Value.Value == 70, "指令未正确下发");
            api.Ack(new List<long>(), new List<long> { cmdId });
            Assert(api.Poll("test-voice", "test").Commands.Count == 0, "指令回执后仍被重复下发");

            // MAC 自动认班：绑定到测试班级，验证后解绑，不影响正式班级
            string mac = DeviceIdentity.GetPrimaryMac();
            if (mac.Length > 0)
            {
                var bound = api.DeviceBind(mac, "test-host", code);
                object boundFlag;
                Assert(bound.TryGetValue("bound", out boundFlag) && (bool)boundFlag, "设备绑定失败");
                var check = api.DeviceCheck(mac, "test-host");
                Assert(Json.GetString(check, "classCode") == code, "MAC 认班返回的班级不正确");
                PostRaw(baseUrl + "/api/shout/device/unbind", "{\"mac\":\"" + mac + "\"}");
                var after = api.DeviceCheck(mac, "test-host");
                object stillBound;
                Assert(after.TryGetValue("bound", out stillBound) && !(bool)stillBound, "解绑后仍显示已绑定");
                Console.WriteLine("   MAC 绑定→认班→解绑 验证完成");
            }
            Console.WriteLine("   消息与指令链路验证完成，测试班级码 " + code);
            api.DeleteClass(code);
            Console.WriteLine("   测试班级已删除（含消息、指令、设备绑定）");
        }

        private static string GetRaw(string url)
        {
            var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            request.Method = "GET";
            ApiClient.ApplyWebRequestDefaults(request);
            using (var response = (System.Net.HttpWebResponse)request.GetResponse())
            using (var reader = new System.IO.StreamReader(response.GetResponseStream(), System.Text.Encoding.UTF8))
                return reader.ReadToEnd();
        }

        private static void TryProbe(string baseUrl, string code, string json, string label)
        {
            try
            {
                string body = PostRaw(baseUrl + "/api/shout/send", json);
                Console.WriteLine("   探测[" + label + "] 成功：" + body);
            }
            catch (Exception ex)
            {
                var web = ex as System.Net.WebException;
                if (web != null && web.Response != null)
                {
                    using (var reader = new System.IO.StreamReader(web.Response.GetResponseStream()))
                        Console.WriteLine("   探测[" + label + "] 失败：" + reader.ReadToEnd());
                }
                else Console.WriteLine("   探测[" + label + "] 失败：" + ex.Message);
            }
        }

        private static string PostRaw(string url, string json)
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
    }
}
