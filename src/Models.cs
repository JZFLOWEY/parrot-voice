using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ParrotVoice
{
    public enum ClientKind
    {
        Unknown = 0,
        WeChat = 1,
        QQ = 2
    }

    public enum SendMode
    {
        VoiceBubble = 0,
        AudioFile = 1
    }

    public enum VoicePreset
    {
        Original = 0,
        Parrot = 1,
        Loli = 2,
        Uncle = 3,
        Chipmunk = 4,
        Robot = 5,
        Ghost = 6,
        Custom = 7
    }

    public class VoiceEffectParams
    {
        public VoicePreset Preset;
        public double PitchSemitones; // -12 .. +12
        public double SpeedRatio;     // 0.60 .. 1.80
        public double ReverbMix;      // 0.0 .. 1.0
        public bool EnableRobot;
        public bool EnableParrotTone;
        public double WarmthDb;
        public double BrightnessDb;

        public VoiceEffectParams()
        {
            Preset = VoicePreset.Original;
            PitchSemitones = 0.0;
            SpeedRatio = 1.0;
            ReverbMix = 0.0;
        }

        public static VoiceEffectParams FromPreset(VoicePreset preset)
        {
            VoiceEffectParams p = new VoiceEffectParams();
            p.Preset = preset;
            switch (preset)
            {
                case VoicePreset.Original:
                    break;
                case VoicePreset.Parrot:
                    p.PitchSemitones = 5.2;
                    p.SpeedRatio = 1.14;
                    p.BrightnessDb = 5.0;
                    p.WarmthDb = -3.0;
                    p.EnableParrotTone = true;
                    break;
                case VoicePreset.Loli:
                    p.PitchSemitones = 4.6;
                    p.SpeedRatio = 1.03;
                    p.BrightnessDb = 4.0;
                    p.WarmthDb = -2.0;
                    break;
                case VoicePreset.Uncle:
                    p.PitchSemitones = -4.5;
                    p.SpeedRatio = 0.94;
                    p.WarmthDb = 5.5;
                    p.BrightnessDb = -2.5;
                    break;
                case VoicePreset.Chipmunk:
                    p.PitchSemitones = 8.5;
                    p.SpeedRatio = 1.30;
                    p.BrightnessDb = 3.0;
                    p.WarmthDb = -4.0;
                    break;
                case VoicePreset.Robot:
                    p.PitchSemitones = -1.0;
                    p.SpeedRatio = 1.00;
                    p.EnableRobot = true;
                    p.ReverbMix = 0.22;
                    break;
                case VoicePreset.Ghost:
                    p.PitchSemitones = -2.8;
                    p.SpeedRatio = 0.88;
                    p.ReverbMix = 0.58;
                    p.WarmthDb = 2.5;
                    p.BrightnessDb = -2.0;
                    break;
                default:
                    break;
            }
            return p;
        }

        public static string GetPresetLabel(VoicePreset preset)
        {
            switch (preset)
            {
                case VoicePreset.Original: return "原声 (不变)";
                case VoicePreset.Parrot: return "鹦鹉学舌";
                case VoicePreset.Loli: return "萌娃/萝莉";
                case VoicePreset.Uncle: return "低沉大叔";
                case VoicePreset.Chipmunk: return "花栗鼠";
                case VoicePreset.Robot: return "机械电子";
                case VoicePreset.Ghost: return "空灵回声";
                case VoicePreset.Custom: return "自定义";
                default: return "原声";
            }
        }
    }

    public class CapturedContext
    {
        public ClientKind Client;
        public IntPtr TargetHwnd;
        public uint TargetPid;
        public string ProcessName;
        public string WindowTitle;
        public Point ClickPoint;
        public Rectangle MenuRect;
        public bool HasMenuRect;
        public bool IsDarkTheme;
        public Color MenuBackColor;
        public Color MenuBorderColor;
        public Color MenuTextColor;
        public Color MenuHoverColor;
        public int DurationHintSeconds;
        public string DetectionReason;

        public CapturedContext()
        {
            MenuBackColor = Color.FromArgb(255, 255, 255);
            MenuBorderColor = Color.FromArgb(225, 228, 232);
            MenuTextColor = Color.FromArgb(28, 30, 33);
            MenuHoverColor = Color.FromArgb(240, 242, 245);
        }

        public string ClientDisplayName
        {
            get
            {
                if (Client == ClientKind.WeChat) return "微信";
                if (Client == ClientKind.QQ) return "QQ";
                return "聊天窗口";
            }
        }
    }

    public class AudioDeviceInfo
    {
        public string Id;
        public string Name;
        public bool IsCapture;
        public bool IsDefault;
        public bool IsVirtualCable;

        public override string ToString()
        {
            return Name + (IsDefault ? " [默认]" : "");
        }
    }

    public class AppConfig
    {
        public bool Enabled { get; set; }
        public string WeChatSendMode { get; set; } // "voice" or "file"
        public string QQSendMode { get; set; }     // "voice" or "file"
        public string QQVoiceEngine { get; set; }  // "native" or "onebot"
        public int QQMicOffsetX { get; set; }      // logical px from chat pane left divider
        public int QQMicOffsetY { get; set; }      // logical px below input toolbar divider
        public int PanelWidth { get; set; }        // persisted user window width
        public int PanelHeight { get; set; }       // persisted user window height
        public string LastPreset { get; set; }
        public bool PreferMp3ForFileSend { get; set; }
        public bool AllowAcousticFallback { get; set; }
        public bool WeChatStrictVoiceDetect { get; set; }
        public bool QQSmartChatAreaHook { get; set; }
        public bool UseProcessLoopback { get; set; }
        public double SilenceStopSeconds { get; set; }
        public double MaxCaptureSeconds { get; set; }
        public string VirtualRenderDeviceName { get; set; }
        public string VirtualCaptureDeviceName { get; set; }
        public string OneBotBaseUrl { get; set; }
        public string OneBotToken { get; set; }
        public List<string> RecentTargets { get; set; }

        public AppConfig()
        {
            Enabled = true;
            WeChatSendMode = "voice";
            QQSendMode = "voice";
            QQVoiceEngine = "native";
            QQMicOffsetX = 255;
            QQMicOffsetY = 23;
            PanelWidth = 486;
            PanelHeight = 610;
            LastPreset = "Parrot";
            PreferMp3ForFileSend = true;
            AllowAcousticFallback = false;
            WeChatStrictVoiceDetect = true;
            QQSmartChatAreaHook = true;
            UseProcessLoopback = true;
            SilenceStopSeconds = 1.45;
            MaxCaptureSeconds = 58.0;
            VirtualRenderDeviceName = "";
            VirtualCaptureDeviceName = "";
            OneBotBaseUrl = "";
            OneBotToken = "";
            RecentTargets = new List<string>();
        }

        public static string BaseDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory; }
        }

        public static string DataDir
        {
            get { return Path.Combine(BaseDir, "data"); }
        }

        public static string CacheDir
        {
            get { return Path.Combine(DataDir, "cache"); }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(DataDir, "config.json"); }
        }

        public static AppConfig Load()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(CacheDir);
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    AppConfig cfg = ser.Deserialize<AppConfig>(json);
                    if (cfg != null)
                    {
                        if (cfg.RecentTargets == null) cfg.RecentTargets = new List<string>();
                        if (string.IsNullOrEmpty(cfg.QQVoiceEngine)) cfg.QQVoiceEngine = "native";
                        if (cfg.QQMicOffsetX < 40 || cfg.QQMicOffsetX > 700) cfg.QQMicOffsetX = 255;
                        if (cfg.QQMicOffsetY < 4 || cfg.QQMicOffsetY > 100) cfg.QQMicOffsetY = 23;
                        if (cfg.PanelWidth < 430 || cfg.PanelWidth > 1400) cfg.PanelWidth = 486;
                        if (cfg.PanelHeight < 560 || cfg.PanelHeight > 1100) cfg.PanelHeight = 610;
                        if (cfg.SilenceStopSeconds < 0.6 || cfg.SilenceStopSeconds > 5.0) cfg.SilenceStopSeconds = 1.45;
                        if (cfg.MaxCaptureSeconds < 5.0 || cfg.MaxCaptureSeconds > 120.0) cfg.MaxCaptureSeconds = 58.0;
                        return cfg;
                    }
                }
            }
            catch { }
            return new AppConfig();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(CacheDir);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(this);
                File.WriteAllText(ConfigPath, json, Encoding.UTF8);
            }
            catch { }
        }

        public void AddRecentTarget(string target)
        {
            string t = (target ?? "").Trim();
            if (string.IsNullOrEmpty(t)) return;
            if (RecentTargets == null) RecentTargets = new List<string>();
            RecentTargets.RemoveAll(delegate(string s) { return string.Equals(s, t, StringComparison.OrdinalIgnoreCase); });
            RecentTargets.Insert(0, t);
            if (RecentTargets.Count > 12) RecentTargets.RemoveRange(12, RecentTargets.Count - 12);
            Save();
        }
    }
}
