using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Speech.Synthesis;

namespace ClassShout
{
    // 语音朗读，完全离线，不调用任何在线语音服务。
    // 主路径：System.Speech（.NET 4 自带，Win7 中文版带 Microsoft Huihui 中文语音），
    //         用 SpeakCompleted 事件判断一遍是否读完，Stop 用 SpeakAsyncCancelAll。
    // 兜底路径：SAPI.SpVoice COM（System.Speech 不可用时），异步朗读 + 按字数估算结束时间。
    // 参考开源项目 zhouqingge0909/class-assistant：没有中文语音时不朗读，避免英文语音乱读中文。
    public sealed class Speaker : IDisposable
    {
        private const int AsyncFlag = 1;
        private const int PurgeFlag = 2;

        private SpeechSynthesizer _synth;
        private object _comVoice;
        private Type _comType;
        private volatile bool _speaking;
        private DateTime _comEstimateEnd = DateTime.MinValue;
        private string _voiceName;
        private readonly string _backend;
        private bool _broken;

        private Speaker(string voiceName, string backend)
        {
            _voiceName = voiceName;
            _backend = backend;
        }

        // 没有可用中文语音时返回 "none"，此时不调用 SpeakAsync，由上层只显示大字。
        public string VoiceName { get { return _voiceName; } }
        public string Backend { get { return _backend; } }

        public static Speaker Create()
        {
            try
            {
                var speaker = new Speaker("none", "System.Speech");
                speaker._synth = new SpeechSynthesizer();
                string selected = SelectManagedChineseVoice(speaker._synth);
                if (selected == null)
                {
                    Logger.Write("System.Speech 未找到中文语音，将只显示大字");
                    speaker._synth.SetOutputToNull();
                    speaker._voiceName = "none";
                }
                else
                {
                    speaker._synth.SelectVoice(selected);
                    speaker._synth.SetOutputToDefaultAudioDevice();
                    speaker._voiceName = selected;
                }
                speaker._synth.Volume = 100;
                speaker._synth.Rate = 0;
                speaker._synth.SpeakCompleted += (s, e) => speaker._speaking = false;
                Logger.Write("语音后端 System.Speech，语音=" + speaker._voiceName);
                return speaker;
            }
            catch (Exception ex)
            {
                Logger.Write("System.Speech 初始化失败，尝试 SAPI COM：" + ex.Message);
            }

            try
            {
                Type type = Type.GetTypeFromProgID("SAPI.SpVoice");
                if (type == null) throw new InvalidOperationException("系统没有注册 SAPI.SpVoice");
                object voice = Activator.CreateInstance(type);
                string selected = SelectComChineseVoice(voice, type);
                var speaker = new Speaker(selected, "SAPI-COM");
                speaker._comVoice = voice;
                speaker._comType = type;
                speaker.SetRate(0);
                speaker.SetVolume(100);
                Logger.Write("语音后端 SAPI-COM，语音=" + selected);
                return speaker;
            }
            catch (Exception ex)
            {
                Logger.Write("SAPI COM 初始化也失败：" + ex.Message);
                return null;
            }
        }

        public static List<string> ListVoices()
        {
            var names = new List<string>();
            try
            {
                using (var synth = new SpeechSynthesizer())
                {
                    foreach (var voice in synth.GetInstalledVoices())
                        names.Add(voice.VoiceInfo.Name + " | " + voice.VoiceInfo.Culture.Name);
                }
            }
            catch (Exception ex)
            {
                Logger.Write("枚举 System.Speech 语音失败：" + ex.Message);
            }
            return names;
        }

        private static string SelectManagedChineseVoice(SpeechSynthesizer synth)
        {
            foreach (var installed in synth.GetInstalledVoices())
            {
                var info = installed.VoiceInfo;
                if (info == null || !installed.Enabled) continue;
                string culture = info.Culture == null ? "" : info.Culture.Name;
                if (culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return info.Name;
            }
            return null;
        }

        private static string SelectComChineseVoice(object voice, Type type)
        {
            try
            {
                object tokens = type.InvokeMember("GetVoices", BindingFlags.InvokeMethod, null, voice, null);
                Type tokenType = tokens.GetType();
                int count = Convert.ToInt32(tokenType.InvokeMember("Count", BindingFlags.GetProperty, null, tokens, null));
                object best = null;
                string bestName = "none";
                for (int i = 0; i < count; i++)
                {
                    object token = tokenType.InvokeMember("Item", BindingFlags.InvokeMethod, null, tokens, new object[] { i });
                    string language = Convert.ToString(token.GetType().InvokeMember("GetAttribute", BindingFlags.InvokeMethod, null, token, new object[] { "Language" }));
                    string name = Convert.ToString(token.GetType().InvokeMember("GetAttribute", BindingFlags.InvokeMethod, null, token, new object[] { "Name" }));
                    bool chinese = language.StartsWith("804", StringComparison.OrdinalIgnoreCase) ||
                                   (name != null && (name.IndexOf("chinese", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                     name.IndexOf("huihui", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                     name.IndexOf("kangkang", StringComparison.OrdinalIgnoreCase) >= 0));
                    if (chinese && best == null) { best = token; bestName = name; }
                    else Marshal.FinalReleaseComObject(token);
                }
                if (best != null)
                {
                    type.InvokeMember("Voice", BindingFlags.SetProperty, null, voice, new object[] { best });
                    Marshal.FinalReleaseComObject(best);
                }
                Marshal.FinalReleaseComObject(tokens);
                return bestName;
            }
            catch (Exception ex)
            {
                Logger.Write("选择 COM 中文语音失败：" + ex.Message);
                return "none";
            }
        }

        public void SetVolume(int volume)
        {
            if (_broken) return;
            try
            {
                if (_synth != null) _synth.Volume = AppConfig.Clamp(volume, 0, 100);
                else if (_comVoice != null)
                    _comType.InvokeMember("Volume", BindingFlags.SetProperty, null, _comVoice,
                        new object[] { AppConfig.Clamp(volume, 0, 100) });
            }
            catch (Exception ex) { Logger.Write("设置音量失败：" + ex.Message); }
        }

        public void SetRate(int rate)
        {
            if (_broken) return;
            try
            {
                if (_synth != null) _synth.Rate = AppConfig.Clamp(rate, -10, 10);
                else if (_comVoice != null)
                    _comType.InvokeMember("Rate", BindingFlags.SetProperty, null, _comVoice,
                        new object[] { AppConfig.Clamp(rate, -10, 10) });
            }
            catch (Exception ex) { Logger.Write("设置语速失败：" + ex.Message); }
        }

        public bool SpeakAsync(string text)
        {
            if (_broken || string.IsNullOrEmpty(text) || _voiceName == "none") return false;
            try
            {
                if (_synth != null)
                {
                    _speaking = true;
                    _synth.SpeakAsync(text);
                    return true;
                }
                if (_comVoice != null)
                {
                    _comType.InvokeMember("Speak", BindingFlags.InvokeMethod, null, _comVoice, new object[] { text, AsyncFlag });
                    // COM 路径不可靠地暴露朗读状态，用字数估算，保证状态机不会卡死。
                    _comEstimateEnd = DateTime.Now.AddMilliseconds(AppConfig.Clamp(text.Length * 260, 2500, 60000));
                    _speaking = true;
                    return true;
                }
            }
            catch (Exception ex)
            {
                _speaking = false;
                Logger.Write("朗读失败：" + ex.Message);
            }
            return false;
        }

        public bool IsSpeaking
        {
            get
            {
                if (!_speaking) return false;
                if (_comVoice != null && _synth == null && DateTime.Now >= _comEstimateEnd)
                {
                    _speaking = false;
                    return false;
                }
                return _speaking;
            }
        }

        public void Stop()
        {
            _speaking = false;
            _comEstimateEnd = DateTime.MinValue;
            try
            {
                if (_synth != null) _synth.SpeakAsyncCancelAll();
                else if (_comVoice != null)
                    _comType.InvokeMember("Speak", BindingFlags.InvokeMethod, null, _comVoice,
                        new object[] { "", AsyncFlag | PurgeFlag });
            }
            catch (Exception ex) { Logger.Write("停止朗读失败：" + ex.Message); }
        }

        public void Dispose()
        {
            try { Stop(); } catch { }
            try { if (_synth != null) _synth.Dispose(); } catch { }
            try { if (_comVoice != null) Marshal.FinalReleaseComObject(_comVoice); } catch { }
        }
    }
}
