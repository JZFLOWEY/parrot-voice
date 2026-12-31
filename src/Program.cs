using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ParrotVoice
{
    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static Mutex _singleInstanceMutex;

        [STAThread]
        static int Main(string[] args)
        {
            EnableDpiAwareness();

            // Built-in self-test mode for automated verification
            if (args != null && args.Length > 0 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                return RunSelfTest();
            }

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "ParrotVoice_QQWeChat_SingleInstance", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("鹦鹉语音助手已经在右下角系统托盘运行中！\n在 QQ 或微信里右键语音条即可看到「鹦鹉学舌」选项。",
                    "鹦鹉语音助手", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            using (ParrotAppContext ctx = new ParrotAppContext())
            {
                Application.Run(ctx);
            }
            return 0;
        }

        private static void EnableDpiAwareness()
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
            catch { try { SetProcessDPIAware(); } catch { } }
        }

        private static int RunSelfTest()
        {
            try
            {
                int sr = 48000;
                int len = sr; // 1.0s synthetic vocal tone (300Hz + 600Hz harmonics)
                float[] raw = new float[len];
                for (int i = 0; i < len; i++)
                {
                    double t = (double)i / sr;
                    double env = Math.Sin(Math.PI * t);
                    raw[i] = (float)(env * (0.45 * Math.Sin(2 * Math.PI * 260 * t) + 0.25 * Math.Sin(2 * Math.PI * 520 * t)));
                }

                VoicePreset[] all = new VoicePreset[]
                {
                    VoicePreset.Original, VoicePreset.Parrot, VoicePreset.Loli,
                    VoicePreset.Uncle, VoicePreset.Chipmunk, VoicePreset.Robot, VoicePreset.Ghost
                };
                foreach (VoicePreset vp in all)
                {
                    float[] processed = VoiceDsp.Process(raw, sr, VoiceEffectParams.FromPreset(vp));
                    if (processed == null || processed.Length < 1000)
                    {
                        Console.WriteLine("FAIL DSP preset: " + vp);
                        return 2;
                    }
                    float maxAbs = 0f;
                    for (int i = 0; i < processed.Length; i++)
                    {
                        if (float.IsNaN(processed[i]) || float.IsInfinity(processed[i]))
                        {
                            Console.WriteLine("FAIL NaN/Inf in preset: " + vp);
                            return 3;
                        }
                        float a = Math.Abs(processed[i]);
                        if (a > maxAbs) maxAbs = a;
                    }
                    Console.WriteLine(string.Format("OK DSP {0,-10} samples={1} peak={2:F3}", vp, processed.Length, maxAbs));
                }

                string tmpBase = Path.Combine(AppConfig.CacheDir, "_selftest_audio");
                string saved = AudioEngine.SaveAudioFile(VoiceDsp.Process(raw, sr, VoiceEffectParams.FromPreset(VoicePreset.Parrot)), sr, tmpBase, true);
                if (!File.Exists(saved) || new FileInfo(saved).Length < 1024)
                {
                    Console.WriteLine("FAIL Audio export: " + saved);
                    return 4;
                }
                Console.WriteLine("OK Export: " + saved + " (" + new FileInfo(saved).Length + " bytes)");
                try { File.Delete(saved); } catch { }

                List<AudioDeviceInfo> renders = AudioEngine.ListDevices(false);
                List<AudioDeviceInfo> captures = AudioEngine.ListDevices(true);
                Console.WriteLine(string.Format("OK WASAPI devices: render={0}, capture={1}", renders.Count, captures.Count));
                foreach (AudioDeviceInfo d in renders) Console.WriteLine("  [Render ] " + d);
                foreach (AudioDeviceInfo d in captures) Console.WriteLine("  [Capture] " + d);

                Console.WriteLine("OK MenuOcr available=" + MenuOcr.IsAvailable);
                using (Bitmap testBmp = new Bitmap(220, 120))
                using (Graphics tg = Graphics.FromImage(testBmp))
                using (Font tf = new Font("Microsoft YaHei UI", 14f))
                {
                    tg.Clear(Color.White);
                    tg.DrawString("转文字\n收藏\n转发", tf, Brushes.Black, 12, 12);
                    string kw, txt;
                    bool voiceHit = MenuOcr.IsVoiceContextMenuBitmap(testBmp, out kw, out txt);
                    Console.WriteLine(string.Format("OK MenuOcr VoiceMenuTest: hit={0} kw='{1}' text='{2}'", voiceHit, kw ?? "", txt));

                    tg.Clear(Color.White);
                    tg.DrawString("复制\n翻译\n转发", tf, Brushes.Black, 12, 12);
                    bool textHit = MenuOcr.IsVoiceContextMenuBitmap(testBmp, out kw, out txt);
                    Console.WriteLine(string.Format("OK MenuOcr TextMenuTest:  hit={0} kw='{1}' text='{2}'", textHit, kw ?? "", txt));
                    if (MenuOcr.IsAvailable && (!voiceHit || textHit))
                    {
                        Console.WriteLine("FAIL MenuOcr classification check!");
                        return 5;
                    }
                }

                Console.WriteLine("SELFTEST_PASSED");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("SELFTEST_EXCEPTION: " + ex);
                return 9;
            }
        }
    }

    public class ParrotAppContext : ApplicationContext
    {
        private readonly AppConfig _cfg;
        private readonly Control _uiMarshal;
        private readonly NotifyIcon _tray;
        private readonly ToolStripMenuItem _miToggle;
        private readonly ClientDetector _detector;
        private readonly GluedMenuForm _gluedMenu;

        private CaptureHudForm _hud;
        private ParrotPanelForm _panel;
        private volatile bool _capturing;

        public ParrotAppContext()
        {
            _cfg = AppConfig.Load();
            MenuOcr.WarmUpAsync();
            _uiMarshal = new Control();
            IntPtr h = _uiMarshal.Handle; // force UI thread handle creation

            _gluedMenu = new GluedMenuForm();
            _gluedMenu.ParrotClicked += OnParrotMenuClicked;

            _detector = new ClientDetector(_cfg);
            _detector.IsPointInsideOurUi = IsPointInsideAnyOurWindow;
            _detector.VoiceMenuDetected += OnVoiceMenuDetected;
            _detector.DismissRequested += OnDismissRequested;
            _detector.HotkeyTriggered += OnHotkeyTriggered;
            _detector.Start();

            // Tray Menu
            ContextMenuStrip cms = new ContextMenuStrip();
            ToolStripMenuItem miTitle = new ToolStripMenuItem("🦜 鹦鹉语音助手 (QQ/微信通用)") { Enabled = false };
            _miToggle = new ToolStripMenuItem(_cfg.Enabled ? "✓ 右键吸附已开启（点击暂停）" : "✕ 右键吸附已暂停（点击开启）");
            _miToggle.Click += delegate
            {
                _cfg.Enabled = !_cfg.Enabled;
                _cfg.Save();
                _miToggle.Text = _cfg.Enabled ? "✓ 右键吸附已开启（点击暂停）" : "✕ 右键吸附已暂停（点击开启）";
                if (!_cfg.Enabled) _gluedMenu.Dismiss();
            };

            ToolStripMenuItem miSettings = new ToolStripMenuItem("⚙ 设置与虚拟声卡 / OneBot 向导...");
            miSettings.Click += delegate { OpenSettingsDialog(); };

            ToolStripMenuItem miCache = new ToolStripMenuItem("📁 打开语音缓存目录");
            miCache.Click += delegate
            {
                try { Directory.CreateDirectory(AppConfig.CacheDir); Process.Start("explorer.exe", AppConfig.CacheDir); } catch { }
            };

            ToolStripMenuItem miHelp = new ToolStripMenuItem("❓ 使用说明");
            miHelp.Click += delegate
            {
                MessageBox.Show(
                    "【使用方法】\n" +
                    "1. 在微信或 QQ 中，右键任意一条语音消息，原生右键菜单正下方会自动黏附「鹦鹉学舌」选项。\n" +
                    "2. 点击「鹦鹉学舌」后，程序会自动点击播放该语音并无损内录，播完后自动停止。\n" +
                    "3. 在弹出的面板中选择「原声」或任意「变声」并试听，然后一键「发回当前聊天/群」或输入备注「搜索转发」。\n\n" +
                    "【兜底快捷键】\n" +
                    "鼠标悬停在任意语音条上按 Ctrl + Alt + P，也可直接启动采集！\n\n" +
                    "【真语音条提示】\n" +
                    "• 微信 4.1.9+ 与 QQ 9.9+ 均支持原生发真语音条：在「设置」点一键安装免费虚拟声卡 VB-Cable 后，两边都可纯数字无回声注入，且安装与发完都会自动恢复你原本的耳机和麦克风。\n" +
                    "• 若不同 QQ 版本工具栏 [🎤] 位置有差异，可在「设置」里 3 秒一键校准；未装虚拟声卡时也可直接选「发音频文件」免驱使用。",
                    "鹦鹉语音助手 · 使用说明",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            ToolStripMenuItem miExit = new ToolStripMenuItem("退出程序");
            miExit.Click += delegate { ExitApp(); };

            cms.Items.AddRange(new ToolStripItem[]
            {
                miTitle,
                new ToolStripSeparator(),
                _miToggle,
                miSettings,
                miCache,
                miHelp,
                new ToolStripSeparator(),
                miExit
            });

            _tray = new NotifyIcon
            {
                Icon = CreateTrayIcon(),
                Text = "鹦鹉语音助手 (QQ/微信右键语音条)",
                ContextMenuStrip = cms,
                Visible = true
            };
            _tray.DoubleClick += delegate { OpenSettingsDialog(); };

            _tray.ShowBalloonTip(4000, "鹦鹉语音助手已就绪",
                "在微信或 QQ 中右键语音条，菜单下方将自动出现「鹦鹉学舌」选项（也可悬停语音条按 Ctrl+Alt+P）。",
                ToolTipIcon.Info);
        }

        private bool IsPointInsideAnyOurWindow(Point pt)
        {
            if (_gluedMenu != null && _gluedMenu.ContainsScreenPoint(pt)) return true;
            if (_hud != null && !_hud.IsDisposed && _hud.Visible && _hud.Bounds.Contains(pt)) return true;
            if (_panel != null && !_panel.IsDisposed && _panel.Visible && _panel.Bounds.Contains(pt)) return true;
            return false;
        }

        private void RunOnUi(Action act)
        {
            if (_uiMarshal == null || _uiMarshal.IsDisposed) return;
            try
            {
                if (_uiMarshal.InvokeRequired) _uiMarshal.BeginInvoke((MethodInvoker)delegate { act(); });
                else act();
            }
            catch { }
        }

        private void OnVoiceMenuDetected(CapturedContext ctx)
        {
            RunOnUi(delegate
            {
                if (_capturing) return;
                if (_panel != null && !_panel.IsDisposed && _panel.Visible) return;
                _gluedMenu.ShowGluedTo(ctx);
            });
        }

        private void OnDismissRequested()
        {
            RunOnUi(delegate
            {
                _gluedMenu.Dismiss();
            });
        }

        private void OnHotkeyTriggered(CapturedContext ctx)
        {
            RunOnUi(delegate
            {
                _gluedMenu.Dismiss();
                if (_capturing) return;
                StartCaptureFlow(ctx, false);
            });
        }

        private void OnParrotMenuClicked(CapturedContext ctx)
        {
            RunOnUi(delegate
            {
                if (_capturing) return;
                StartCaptureFlow(ctx, true);
            });
        }

        private void StartCaptureFlow(CapturedContext ctx, bool dismissNativeMenuFirst)
        {
            _capturing = true;
            _detector.Suppressed = true;

            if (_panel != null && !_panel.IsDisposed)
            {
                _panel.Close();
                _panel = null;
            }

            _hud = new CaptureHudForm(ctx);
            _hud.Show();

            CaptureHudForm localHud = _hud;
            double maxSec = ctx.DurationHintSeconds > 0
                ? Math.Min(_cfg.MaxCaptureSeconds, Math.Max(4.0, ctx.DurationHintSeconds + 3.0))
                : _cfg.MaxCaptureSeconds;

            Thread worker = new Thread(delegate()
            {
                CaptureResult res = AudioEngine.CaptureLoopbackVoice(
                    ctx.TargetPid,
                    _cfg.UseProcessLoopback,
                    _cfg.SilenceStopSeconds,
                    maxSec,
                    4.5,
                    ctx.DurationHintSeconds,
                    delegate
                    {
                        if (dismissNativeMenuFirst) ClientSender.TriggerVoiceBubblePlay(ctx);
                        else
                        {
                            ClientSender.BringToFront(ctx.TargetHwnd);
                            Thread.Sleep(60);
                            ClientSender.ClickScreen(ctx.ClickPoint.X, ctx.ClickPoint.Y);
                        }
                    },
                    delegate { return localHud.StopEarlyRequested; },
                    delegate { return localHud.CancelRequested; },
                    delegate(float peak, double elapsed, bool started) { localHud.UpdateProgress(peak, elapsed, started); });

                RunOnUi(delegate
                {
                    if (localHud != null && !localHud.IsDisposed) localHud.Close();
                    _hud = null;
                    _capturing = false;
                    _detector.Suppressed = false;

                    if (res.Cancelled) return;
                    if (!res.Ok)
                    {
                        _tray.ShowBalloonTip(3500, "语音采集未成功", res.Message, ToolTipIcon.Warning);
                        return;
                    }

                    OpenParrotPanel(ctx, res);
                });
            });
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        private void OpenParrotPanel(CapturedContext ctx, CaptureResult res)
        {
            _panel = new ParrotPanelForm(ctx, _cfg, res);
            _panel.RecaptureRequested += delegate(CapturedContext c)
            {
                StartCaptureFlow(c, false);
            };
            _panel.OpenSettingsRequested += delegate
            {
                OpenSettingsDialog();
            };
            _panel.Show();
            _panel.Activate();
        }

        private void OpenSettingsDialog()
        {
            _detector.Suppressed = true;
            try
            {
                using (SettingsForm dlg = new SettingsForm(_cfg))
                {
                    dlg.ShowDialog();
                }
            }
            finally
            {
                _detector.Suppressed = false;
            }
        }

        private void ExitApp()
        {
            AudioEngine.StopPreview();
            _detector.Dispose();
            _gluedMenu.Dispose();
            if (_hud != null && !_hud.IsDisposed) _hud.Close();
            if (_panel != null && !_panel.IsDisposed) _panel.Close();
            _tray.Visible = false;
            _tray.Dispose();
            ExitThread();
        }

        private static Icon CreateTrayIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                GluedMenuForm.DrawParrotIcon(g, new Rectangle(2, 2, 28, 28), Color.FromArgb(7, 193, 96));
                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }
    }
}
