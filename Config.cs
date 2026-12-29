using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace ClassShout
{
    public sealed class AppConfig
    {
        public string BaseUrl = "https://4muj8s7by1hbc.doubaoapps.com/app/app_17mxae36f77";
        public string ClassCode = "8888";
        public int Volume = 100;
        public int Rate = 0;
        public bool AutoStart = true;
        public bool FullScreen = false;
        public int PollIntervalMs = 1500;
        public string ClientId = "";
        // Mode=auto：按本机网卡 MAC 向云端认班（适合开机还原）；
        // Mode=manual：固定使用 ClassCode，不依赖云端设备绑定功能。
        public string Mode = "auto";
        public string LastError = "";

        public static string ExeDirectory
        {
            get
            {
                try { return Path.GetDirectoryName(Assembly.GetEntryAssembly().Location); }
                catch { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); }
            }
        }

        // 配置和日志放在当前用户目录下，不要求管理员权限；
        // 开机还原后此目录可能被还原，客户端会按 MAC 自动认班恢复。
        public static string DataDirectory
        {
            get
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClassShout");
                try { if (!System.IO.Directory.Exists(path)) System.IO.Directory.CreateDirectory(path); }
                catch { return ExeDirectory; }
                return path;
            }
        }

        public static string FilePath
        {
            get { return Path.Combine(DataDirectory, "config.ini"); }
        }

        public static string LogPath
        {
            get { return Path.Combine(DataDirectory, "client.log"); }
        }

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string rawLine in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        string line = rawLine.Trim();
                        if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                        int idx = line.IndexOf('=');
                        if (idx <= 0) continue;
                        string key = line.Substring(0, idx).Trim().ToLowerInvariant();
                        string value = line.Substring(idx + 1).Trim();
                        switch (key)
                        {
                            case "baseurl":
                            case "base_url":
                                if (value.Length > 0) cfg.BaseUrl = value.TrimEnd('/');
                                break;
                            case "classcode":
                            case "class_code":
                                if (value.Length > 0) cfg.ClassCode = value;
                                break;
                            case "volume": cfg.Volume = Clamp(ToInt(value, cfg.Volume), 0, 100); break;
                            case "rate": cfg.Rate = Clamp(ToInt(value, cfg.Rate), -10, 10); break;
                            case "autostart": cfg.AutoStart = ToBool(value, cfg.AutoStart); break;
                            case "fullscreen": cfg.FullScreen = ToBool(value, cfg.FullScreen); break;
                            case "pollinterval": cfg.PollIntervalMs = Clamp(ToInt(value, cfg.PollIntervalMs), 800, 10000); break;
                            case "clientid": cfg.ClientId = value; break;
                            case "mode":
                                cfg.Mode = string.Equals(value, "manual", StringComparison.OrdinalIgnoreCase) ? "manual" : "auto";
                                break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Write("读取配置失败，使用默认配置：" + ex.Message);
            }
            cfg.BaseUrl = cfg.BaseUrl.TrimEnd('/');
            if (string.IsNullOrEmpty(cfg.ClientId)) cfg.ClientId = CreateClientId();
            return cfg;
        }

        public void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 班级喊话助手 客户端配置（关机还原后此文件也会被还原，请保留本份作备份）");
            sb.AppendLine("BaseUrl=" + BaseUrl);
            sb.AppendLine("ClassCode=" + ClassCode);
            sb.AppendLine("Volume=" + Volume.ToString());
            sb.AppendLine("Rate=" + Rate.ToString());
            sb.AppendLine("AutoStart=" + AutoStart.ToString());
            sb.AppendLine("FullScreen=" + FullScreen.ToString());
            sb.AppendLine("PollIntervalMs=" + PollIntervalMs.ToString());
            sb.AppendLine("ClientId=" + ClientId);
            sb.AppendLine("Mode=" + Mode);
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        }

        public string PollUrl(string voiceName, string version)
        {
            return BaseUrl + "/api/shout/poll?classCode=" + Uri.EscapeDataString(ClassCode)
                + "&clientId=" + Uri.EscapeDataString(ClientId)
                + "&clientType=win7-exe"
                + "&version=" + Uri.EscapeDataString(version)
                + "&voice=" + Uri.EscapeDataString(voiceName ?? "");
        }

        public static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static int ToInt(string value, int fallback)
        {
            int parsed;
            return int.TryParse(value, out parsed) ? parsed : fallback;
        }

        private static bool ToBool(string value, bool fallback)
        {
            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1") return true;
            if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) || value == "0") return false;
            return fallback;
        }

        private static string CreateClientId()
        {
            string host;
            try { host = Environment.MachineName; }
            catch { host = "pc"; }
            var chars = new StringBuilder();
            foreach (char c in host)
                if (char.IsLetterOrDigit(c)) chars.Append(char.ToLowerInvariant(c));
            string safe = chars.ToString();
            if (safe.Length == 0) safe = "pc";
            return "pc-" + safe + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
        }
    }

    public static class Logger
    {
        private static readonly object Sync = new object();

        public static void Write(string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message;
            System.Diagnostics.Debug.WriteLine(line);
            try
            {
                lock (Sync)
                {
                    var info = new FileInfo(AppConfig.LogPath);
                    if (info.Exists && info.Length > 1024 * 1024)
                    {
                        try { File.Copy(AppConfig.LogPath, AppConfig.LogPath + ".old", true); }
                        catch { }
                        File.WriteAllText(AppConfig.LogPath, "", new UTF8Encoding(false));
                    }
                    File.AppendAllText(AppConfig.LogPath, line + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }

    public sealed class ShoutMessage
    {
        public long Id;
        public string Text = "";
        public string Sender = "";
        public int Repeat = 1;
        public string CreatedAt = "";
    }

    public sealed class ShoutCommand
    {
        public long Id;
        public string Type = "";
        public int? Value;
    }

    public sealed class PollResult
    {
        public string ClassName = "";
        public string ServerTime = "";
        public readonly List<ShoutMessage> Messages = new List<ShoutMessage>();
        public readonly List<ShoutCommand> Commands = new List<ShoutCommand>();
    }
}
