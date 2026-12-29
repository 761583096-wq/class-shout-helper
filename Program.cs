using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ClassShout
{
    public static class Program
    {
        private static Mutex _mutex;

        [STAThread]
        public static void Main(string[] args)
        {
            ApiClient.TryEnableTls12();

            // --voice-test "文字"：只测试本机中文语音，不联网，方便排查 Win7 语音问题。
            if (args.Length >= 1 && args[0] == "--voice-test")
            {
                string text = args.Length >= 2 ? args[1] : "班级喊话助手语音测试成功";
                VoiceTest.Run(text);
                return;
            }

            // --demo：只演示大字界面（不联网、不朗读），25 秒后自动退出，便于验收与截图。
            if (args.Length >= 1 && args[0] == "--demo")
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var overlay = new OverlayForm();
                overlay.ShowMessage("请同学们保持安静，准备上课", "演示 · " + DateTime.Now.ToString("HH:mm:ss"), 100);
                var closer = new System.Windows.Forms.Timer { Interval = 25000 };
                closer.Tick += (s, e) => Application.Exit();
                closer.Start();
                Application.Run();
                return;
            }

            bool createdNew;
            _mutex = new Mutex(true, "ClassShoutClient_SingleInstance", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("班级喊话助手已经在运行，请查看右下角托盘图标。", "班级喊话助手",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Logger.Write("UI 线程异常：" + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                Logger.Write("未处理异常：" + e.ExceptionObject);
            Application.Run(new MainForm());
        }
    }

    public static class VoiceTest
    {
        public static void Run(string text)
        {
            var voices = Speaker.ListVoices();
            Logger.Write("语音列表：" + string.Join("；", voices.ToArray()));
            using (var speaker = Speaker.Create())
            {
                if (speaker == null || speaker.VoiceName == "none")
                {
                    Logger.Write("没有可用中文语音");
                    MessageBox.Show("没有找到中文语音。Win7 中文版一般自带 Microsoft Huihui；\n" +
                        "可在控制面板→语音→文字到语音转换里检查。", "语音测试");
                    return;
                }
                speaker.SetVolume(100);
                speaker.SetRate(0);
                speaker.SpeakAsync(text);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 30000 && speaker.IsSpeaking) Thread.Sleep(150);
                speaker.Stop();
                Logger.Write("语音测试完成：" + speaker.VoiceName);
            }
        }
    }

    public static class StartupHelper
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "ClassShoutClient";

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    object value = key == null ? null : key.GetValue(ValueName);
                    return value != null && !string.IsNullOrEmpty(Convert.ToString(value));
                }
            }
            catch { return false; }
        }

        public static void SetEnabled(bool enabled)
        {
            string exe = Assembly.GetEntryAssembly().Location;
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) key.SetValue(ValueName, "\"" + exe + "\"");
                else key.DeleteValue(ValueName, false);
            }
            Logger.Write("开机自启：" + enabled);
        }
    }
}
