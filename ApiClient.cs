using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security;
using System.Text;

namespace ClassShout
{
    public sealed class ApiException : Exception
    {
        public readonly int StatusCode;
        public ApiException(string message) : base(message) { StatusCode = 0; }
        public ApiException(string message, int statusCode) : base(message) { StatusCode = statusCode; }
    }

    public sealed class ApiClient
    {
        private readonly AppConfig _config;
        private static bool _tls12Attempted;

        public ApiClient(AppConfig config)
        {
            _config = config;
        }

        // Win7 上 .NET 4 默认不启用 TLS 1.2；若系统已安装 TLS 1.2 支持则显式打开。
        // 返回 false 表示系统没有 TLS 1.2 枚举值（此时访问 HTTPS 站点可能失败，日志会提示处理办法）。
        public static bool TryEnableTls12()
        {
            try
            {
                var type = typeof(SecurityProtocolType);
                if (!Enum.IsDefined(type, 3072)) return false;
                SecurityProtocolManager.Enable(type);
                _tls12Attempted = true;
                return true;
            }
            catch (Exception ex)
            {
                Logger.Write("启用 TLS 1.2 失败：" + ex.Message);
                return false;
            }
        }

        public static bool Tls12Available
        {
            get { return _tls12Attempted; }
        }

        public static void ApplyWebRequestDefaults(HttpWebRequest request)
        {
            // .NET 4 默认带 "Expect: 100-continue"，部分服务端会因此解析不到请求体。
            ServicePointManager.Expect100Continue = false;
            request.UserAgent = "ClassShoutClient/1.0";
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            request.KeepAlive = false;
            request.Proxy = WebRequest.DefaultWebProxy;
            request.Accept = "application/json";
            // 避免 Win7 上自动代理探测拖慢首次请求；保留系统显式代理设置。
            request.AutomaticDecompression = DecompressionMethods.None;
        }

        public PollResult Poll(string voiceName, string version)
        {
            string url = _config.PollUrl(voiceName, version);
            string body = Get(url);
            var root = Json.ParseObject(body);
            EnsureOk(root, body);
            var result = new PollResult();
            result.ClassName = Json.GetString(root, "className") ?? "";
            result.ServerTime = Json.GetString(root, "serverTime") ?? "";
            foreach (object item in Json.GetArray(root, "messages"))
            {
                var obj = item as Dictionary<string, object>;
                if (obj == null) continue;
                string text = Json.GetString(obj, "text") ?? "";
                if (text.Trim().Length == 0) continue;
                var msg = new ShoutMessage();
                msg.Id = Json.GetLong(obj, "id", 0);
                msg.Text = text;
                msg.Sender = Json.GetString(obj, "sender") ?? "";
                msg.Repeat = AppConfig.Clamp(Json.GetInt(obj, "repeat", 1), 1, 3);
                msg.CreatedAt = Json.GetString(obj, "createdAt") ?? "";
                result.Messages.Add(msg);
            }
            foreach (object item in Json.GetArray(root, "commands"))
            {
                var obj = item as Dictionary<string, object>;
                if (obj == null) continue;
                var cmd = new ShoutCommand();
                cmd.Id = Json.GetLong(obj, "id", 0);
                cmd.Type = (Json.GetString(obj, "type") ?? "").ToLowerInvariant();
                object raw;
                if (obj.TryGetValue("value", out raw) && raw != null)
                {
                    int parsed;
                    if (int.TryParse(Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture), out parsed))
                        cmd.Value = parsed;
                }
                result.Commands.Add(cmd);
            }
            return result;
        }

        public void Ack(IList<long> messageIds, IList<long> commandIds, IList<long> stoppedIds = null)
        {
            if ((messageIds == null || messageIds.Count == 0) &&
                (commandIds == null || commandIds.Count == 0) &&
                (stoppedIds == null || stoppedIds.Count == 0)) return;
            var sb = new StringBuilder();
            sb.Append("{\"classCode\":").Append(Json.Escape(_config.ClassCode));
            sb.Append(",\"clientId\":").Append(Json.Escape(_config.ClientId));
            sb.Append(",\"messageIds\":[");
            AppendIds(sb, messageIds);
            sb.Append("],\"commandIds\":[");
            AppendIds(sb, commandIds);
            sb.Append(']');
            if (stoppedIds != null && stoppedIds.Count > 0)
            {
                sb.Append(",\"stoppedIds\":[");
                AppendIds(sb, stoppedIds);
                sb.Append(']');
            }
            sb.Append('}');
            string body = Post(_config.BaseUrl + "/api/shout/ack", sb.ToString());
            EnsureOk(Json.ParseObject(body), body);
        }

        // 删除班级（含消息、指令、设备绑定）。自动化测试用它清理测试班级，避免留下脏数据。
        public void DeleteClass(string classCode)
        {
            string body = Send("DELETE", _config.BaseUrl + "/api/shout/classes?code=" + Uri.EscapeDataString(classCode), null);
            EnsureOk(Json.ParseObject(body), body);
        }

        public string CheckClasses()
        {
            string body = Get(_config.BaseUrl + "/api/shout/classes");
            var root = Json.ParseObject(body);
            EnsureOk(root, body);
            return body;
        }

        // 设备认班：开机还原后配置文件丢失，用 MAC 向云端查询本机属于哪个班。
        public Dictionary<string, object> DeviceCheck(string mac, string hostName)
        {
            string body = Post(_config.BaseUrl + "/api/shout/device/check",
                "{\"mac\":" + Json.Escape(mac) + ",\"hostName\":" + Json.Escape(hostName) + "}");
            var root = Json.ParseObject(body);
            EnsureOk(root, body);
            return root;
        }

        public Dictionary<string, object> DeviceBind(string mac, string hostName, string classCode)
        {
            string body = Post(_config.BaseUrl + "/api/shout/device/bind",
                "{\"mac\":" + Json.Escape(mac) + ",\"hostName\":" + Json.Escape(hostName) +
                ",\"classCode\":" + Json.Escape(classCode) + "}");
            var root = Json.ParseObject(body);
            EnsureOk(root, body);
            return root;
        }

        // 服务器是否支持 MAC 自动认班（不支持时退回固定班级码模式）。
        public bool DeviceBindingSupported
        {
            get;
            private set;
        }

        public void ProbeDeviceBinding(string mac, string hostName)
        {
            DeviceBindingSupported = false;
            try
            {
                DeviceCheck(mac, hostName);
                DeviceBindingSupported = true;
            }
            catch (ApiException ex)
            {
                // 404 表示云端还没部署设备绑定接口；其余错误（登录拦截、网络问题）另行上报。
                if (ex.StatusCode != 404 && ex.Message.IndexOf("HTTP 404", StringComparison.Ordinal) < 0) throw;
            }
        }

        private static void AppendIds(StringBuilder sb, IList<long> ids)
        {
            if (ids == null) return;
            bool first = true;
            foreach (long id in ids)
            {
                if (!first) sb.Append(',');
                sb.Append(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                first = false;
            }
        }

        private static void EnsureOk(IDictionary<string, object> root, string rawBody)
        {
            object ok;
            if (root.TryGetValue("ok", out ok) && ok is bool && !(bool)ok)
            {
                string error = Json.GetString(root, "error") ?? "unknown_error";
                if (error == "class_not_found") throw new ApiException("class_not_found");
                throw new ApiException("接口返回失败：" + error);
            }
        }

        private static string Get(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            ApplyWebRequestDefaults(request);
            return Read(request);
        }

        private static string Post(string url, string json)
        {
            return Send("POST", url, json);
        }

        private static string Send(string method, string url, string json)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = method;
            request.ContentType = "application/json; charset=utf-8";
            ApplyWebRequestDefaults(request);
            if (json != null)
            {
                byte[] payload = new UTF8Encoding(false).GetBytes(json);
                request.ContentLength = payload.Length;
                using (Stream stream = request.GetRequestStream())
                {
                    stream.Write(payload, 0, payload.Length);
                }
            }
            return Read(request);
        }

        private static string Read(HttpWebRequest request)
        {
            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    // 即使状态码不是 200，也先读取响应体，便于识别"跳到了登录页"这类问题。
                    string body = ReadBody(response);
                    if ((int)response.StatusCode < 200 || (int)response.StatusCode >= 300)
                        throw new ApiException(DescribeHttpError((int)response.StatusCode, response.ContentType, body), (int)response.StatusCode);
                    if (LooksLikeHtml(response.ContentType, body))
                        throw new ApiException("服务端返回了网页而不是数据：应用很可能要求登录。请在妙搭把应用设为公开且无需登录后重试。");
                    return body;
                }
            }
            catch (WebException ex)
            {
                if (ex.Response != null)
                {
                    using (var response = (HttpWebResponse)ex.Response)
                    {
                        string body = ReadBody(response);
                        int status = (int)response.StatusCode;
                        if (status == 404 && body != null && body.IndexOf("class_not_found", StringComparison.OrdinalIgnoreCase) >= 0)
                            throw new ApiException("class_not_found");
                        throw new ApiException(DescribeHttpError(status, response.ContentType, body), status);
                    }
                }
                string message = ex.Message ?? "";
                if (message.IndexOf("SSL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    message.IndexOf("TLS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    message.IndexOf("安全通道", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    message.IndexOf("secure channel", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new ApiException("HTTPS 安全连接建立失败（Win7 常见原因：未安装 TLS 1.2 支持或系统补丁过旧）。"
                        + "请先安装 Win7 SP1 补丁并启用 TLS 1.2，或使用班级电脑大屏页作为兜底。原始错误：" + message);
                }
                throw new ApiException("网络请求失败：" + message);
            }
            catch (InvalidDataException ex)
            {
                throw new ApiException("服务端返回的数据无法解析：" + ex.Message);
            }
        }

        private static string ReadBody(HttpWebResponse response)
        {
            using (Stream stream = response.GetResponseStream())
            {
                if (stream == null) return "";
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string body = reader.ReadToEnd();
                    if (body.Length > 4000) body = body.Substring(0, 4000);
                    return body;
                }
            }
        }

        private static bool LooksLikeHtml(string contentType, string body)
        {
            if (contentType != null && contentType.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (string.IsNullOrEmpty(body)) return false;
            string trimmed = body.TrimStart();
            return trimmed.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
        }

        private static string DescribeHttpError(int status, string contentType, string body)
        {
            if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                return "服务端要求跳转（HTTP " + status + "），通常是应用要求登录。请在妙搭把应用设为公开且无需登录。";
            if (LooksLikeHtml(contentType, body))
                return "HTTP " + status + "，服务端返回网页：应用可能要求登录或未公开访问。";
            if (body != null && body.IndexOf("class_not_found", StringComparison.OrdinalIgnoreCase) >= 0)
                return "class_not_found";
            string detail = body == null ? "" : body.Replace("\r", " ").Replace("\n", " ");
            if (detail.Length > 300) detail = detail.Substring(0, 300);
            return "HTTP " + status + " " + detail;
        }
    }

    internal static class SecurityProtocolManager
    {
        public static void Enable(Type protocolType)
        {
            ServicePointManager.SecurityProtocol =
                (SecurityProtocolType)Enum.ToObject(protocolType, 3072) |
                ServicePointManager.SecurityProtocol;
        }
    }
}
