using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace ParrotVoice
{
    public class ClientDetector : IDisposable
    {
        private const int WH_MOUSE_LL = 14;
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int VK_ESCAPE = 0x1B;
        private const int VK_P = 0x50;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;

        private delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);
        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT pt);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder sb, int cap);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hwnd, StringBuilder sb, int cap);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder sb, ref uint size);

        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _kbdHook = IntPtr.Zero;
        private LowLevelHookProc _mouseProc;
        private LowLevelHookProc _kbdProc;

        private readonly AppConfig _config;
        private volatile bool _suppressed;
        private long _detectSeq;

        // Synchronized pre-right-click snapshot (eliminates RBUTTONDOWN vs RBUTTONUP race condition!)
        private readonly object _snapLock = new object();
        private ManualResetEventSlim _preClickReady = new ManualResetEventSlim(true);
        private Bitmap _beforePatch;
        private Rectangle _beforePatchRect;
        private IntPtr _pendingTargetHwnd;
        private uint _pendingTargetPid;
        private string _pendingProcName;
        private ClientKind _pendingClient;
        private bool _preClickIsVoice;
        private int _preClickDurationHint;
        private string _preClickReason;

        public Func<Point, bool> IsPointInsideOurUi;
        public event Action<CapturedContext> VoiceMenuDetected;
        public event Action DismissRequested;
        public event Action<CapturedContext> HotkeyTriggered;

        private static readonly string[] VoiceMenuKeywords = new string[]
        {
            "语音转文字", "转文字", "转成文字", "收起文字",
            "静音播放", "听筒播放", "扬声器播放", "倍速播放",
            "倍速", "重新播放", "播放语音"
        };

        private static readonly string[] NonVoiceMenuKeywords = new string[]
        {
            "复制", "另存为", "添加到表情", "提取图中", "翻译", "搜一搜"
        };

        public ClientDetector(AppConfig config)
        {
            _config = config;
        }

        public bool Suppressed
        {
            get { return _suppressed; }
            set { _suppressed = value; }
        }

        public void Start()
        {
            if (_mouseHook != IntPtr.Zero) return;
            _mouseProc = MouseHookCallback;
            _kbdProc = KeyboardHookCallback;
            using (Process cur = Process.GetCurrentProcess())
            using (ProcessModule mod = cur.MainModule)
            {
                IntPtr hMod = GetModuleHandle(mod != null ? mod.ModuleName : null);
                _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
                _kbdHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbdProc, hMod, 0);
            }
        }

        public void Stop()
        {
            if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
            if (_kbdHook != IntPtr.Zero) { UnhookWindowsHookEx(_kbdHook); _kbdHook = IntPtr.Zero; }
            DisposeBeforePatch();
        }

        public void Dispose() { Stop(); }

        private void DisposeBeforePatch()
        {
            lock (_snapLock)
            {
                if (_beforePatch != null) { _beforePatch.Dispose(); _beforePatch = null; }
            }
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _config.Enabled && !_suppressed)
            {
                int msg = wParam.ToInt32();
                MSLLHOOKSTRUCT info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                Point pt = new Point(info.pt.x, info.pt.y);

                if (msg == WM_LBUTTONDOWN || msg == WM_MBUTTONDOWN || msg == WM_MOUSEWHEEL)
                {
                    if (IsPointInsideOurUi == null || !IsPointInsideOurUi(pt))
                    {
                        Action d = DismissRequested;
                        if (d != null) ThreadPool.QueueUserWorkItem(delegate { d(); });
                    }
                }
                else if (msg == WM_RBUTTONDOWN)
                {
                    if (IsPointInsideOurUi == null || !IsPointInsideOurUi(pt))
                    {
                        Action d = DismissRequested;
                        if (d != null) ThreadPool.QueueUserWorkItem(delegate { d(); });

                        // Synchronously capture fast screen patch (<3ms) right on RBUTTONDOWN BEFORE native menu renders!
                        // Do UIA pre-check asynchronously with a ready signal so mouse hook never lags.
                        ManualResetEventSlim gate = new ManualResetEventSlim(false);
                        IntPtr root; uint pid; string proc;
                        ClientKind kind = IdentifyClientAtPoint(pt, out root, out pid, out proc);

                        Bitmap fastPatch = null;
                        Rectangle patchRect = Rectangle.Empty;
                        if (kind != ClientKind.Unknown)
                        {
                            patchRect = BuildPatchRect(pt);
                            try { fastPatch = CaptureScreenRect(patchRect); } catch { }
                        }

                        lock (_snapLock)
                        {
                            if (_beforePatch != null) _beforePatch.Dispose();
                            _beforePatch = fastPatch;
                            _beforePatchRect = patchRect;
                            _pendingTargetHwnd = root;
                            _pendingTargetPid = pid;
                            _pendingProcName = proc;
                            _pendingClient = kind;
                            _preClickIsVoice = false;
                            _preClickDurationHint = 0;
                            _preClickReason = "";
                            _preClickReady = gate;
                        }

                        if (kind == ClientKind.WeChat)
                        {
                            ThreadPool.QueueUserWorkItem(delegate
                            {
                                try
                                {
                                    int durHint; string reason;
                                    bool isV = InspectPointUiaForVoice(pt, out durHint, out reason);
                                    lock (_snapLock)
                                    {
                                        if (_preClickReady == gate)
                                        {
                                            _preClickIsVoice = isV;
                                            _preClickDurationHint = durHint;
                                            _preClickReason = reason ?? "";
                                        }
                                    }
                                }
                                finally { gate.Set(); }
                            });
                        }
                        else
                        {
                            gate.Set();
                        }
                    }
                }
                else if (msg == WM_RBUTTONUP)
                {
                    if (IsPointInsideOurUi == null || !IsPointInsideOurUi(pt))
                    {
                        long seq = Interlocked.Increment(ref _detectSeq);
                        ThreadPool.QueueUserWorkItem(delegate { AnalyzeAfterRightClick(pt, seq); });
                    }
                }
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _config.Enabled && !_suppressed)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    KBDLLHOOKSTRUCT kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    if (kb.vkCode == VK_ESCAPE)
                    {
                        Action d = DismissRequested;
                        if (d != null) ThreadPool.QueueUserWorkItem(delegate { d(); });
                    }
                    else if (kb.vkCode == VK_P)
                    {
                        bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                        bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                        if (ctrl && alt)
                        {
                            ThreadPool.QueueUserWorkItem(delegate { TriggerHotkeyAtCursor(); });
                        }
                    }
                }
            }
            return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
        }

        private void TriggerHotkeyAtCursor()
        {
            POINT p;
            if (!GetCursorPos(out p)) return;
            Point pt = new Point(p.x, p.y);
            IntPtr root; uint pid; string proc;
            ClientKind kind = IdentifyClientAtPoint(pt, out root, out pid, out proc);
            if (kind == ClientKind.Unknown) return;

            int durHint = 0; string reason = "";
            if (kind == ClientKind.WeChat) InspectPointUiaForVoice(pt, out durHint, out reason);

            CapturedContext ctx = new CapturedContext
            {
                Client = kind,
                TargetHwnd = root,
                TargetPid = pid,
                ProcessName = proc,
                WindowTitle = GetWindowTitle(root),
                ClickPoint = pt,
                DurationHintSeconds = durHint,
                DetectionReason = "快捷键手动触发 (Ctrl+Alt+P)"
            };
            Action<CapturedContext> h = HotkeyTriggered;
            if (h != null) h(ctx);
        }

        private void AnalyzeAfterRightClick(Point pt, long seq)
        {
            try
            {
                ManualResetEventSlim gate;
                lock (_snapLock) { gate = _preClickReady; }
                if (gate != null) gate.Wait(180);

                // Let native right-click menu finish its fade-in animation cleanly
                Thread.Sleep(180);
                if (Interlocked.Read(ref _detectSeq) != seq) return;

                ClientKind kind;
                IntPtr rootHwnd;
                uint pid;
                string procName;
                Bitmap beforeBmp = null;
                Rectangle patchRect;
                bool preVoice;
                int preDur;
                string preReason;

                lock (_snapLock)
                {
                    kind = _pendingClient;
                    rootHwnd = _pendingTargetHwnd;
                    pid = _pendingTargetPid;
                    procName = _pendingProcName;
                    patchRect = _beforePatchRect;
                    preVoice = _preClickIsVoice;
                    preDur = _preClickDurationHint;
                    preReason = _preClickReason;
                    if (_beforePatch != null) beforeBmp = (Bitmap)_beforePatch.Clone();
                }

                try
                {
                    if (kind == ClientKind.Unknown)
                    {
                        kind = IdentifyClientAtPoint(pt, out rootHwnd, out pid, out procName);
                        if (kind == ClientKind.Unknown) return;
                    }

                    RECT winRect;
                    if (!GetWindowRect(rootHwnd, out winRect)) return;
                    Rectangle targetWinRect = Rectangle.FromLTRB(winRect.Left, winRect.Top, winRect.Right, winRect.Bottom);
                    if (!IsInChatMessageRegion(kind, targetWinRect, pt)) return;

                    CapturedContext ctx = new CapturedContext
                    {
                        Client = kind,
                        TargetHwnd = rootHwnd,
                        TargetPid = pid,
                        ProcessName = procName,
                        WindowTitle = GetWindowTitle(rootHwnd),
                        ClickPoint = pt,
                        DurationHintSeconds = preDur
                    };

                    bool voiceConfirmed = preVoice;
                    string reason = preReason;

                    // 1. Directly locate visible popup menu window owned by this exact PID (no slow EnumWindows+OpenProcess!)
                    IntPtr popupHwnd = FindVisiblePopupWindowForPid(pid, rootHwnd, pt);
                    if (popupHwnd == IntPtr.Zero)
                    {
                        Thread.Sleep(90);
                        if (Interlocked.Read(ref _detectSeq) != seq) return;
                        popupHwnd = FindVisiblePopupWindowForPid(pid, rootHwnd, pt);
                    }

                    if (popupHwnd != IntPtr.Zero)
                    {
                        RECT pr;
                        if (GetWindowRect(popupHwnd, out pr))
                        {
                            int pw = pr.Right - pr.Left;
                            int ph = pr.Bottom - pr.Top;
                            if (pw >= 80 && pw <= 480 && ph >= 45 && ph <= 780)
                            {
                                ctx.MenuRect = Rectangle.FromLTRB(pr.Left, pr.Top, pr.Right, pr.Bottom);
                                ctx.HasMenuRect = true;
                            }
                        }

                        string matchedKw;
                        if (InspectPopupUiaForVoice(popupHwnd, out matchedKw))
                        {
                            voiceConfirmed = true;
                            reason = "原生右键菜单识别到「" + matchedKw + "」";
                        }
                    }

                    // 2. Pixel-diff menu rectangle detection (essential for NTQQ Electron in-window DOM menus!)
                    if (!ctx.HasMenuRect && beforeBmp != null)
                    {
                        Rectangle diffMenu;
                        if (DetectMenuRectByPixelDiff(beforeBmp, patchRect, pt, out diffMenu))
                        {
                            ctx.MenuRect = diffMenu;
                            ctx.HasMenuRect = true;
                            if (string.IsNullOrEmpty(reason)) reason = "像素差分精准锁定右键菜单";
                        }
                        else
                        {
                            // Retry once more for slow menu fade-in animation
                            Thread.Sleep(90);
                            if (Interlocked.Read(ref _detectSeq) != seq) return;
                            if (DetectMenuRectByPixelDiff(beforeBmp, patchRect, pt, out diffMenu))
                            {
                                ctx.MenuRect = diffMenu;
                                ctx.HasMenuRect = true;
                                if (string.IsNullOrEmpty(reason)) reason = "像素差分精准锁定右键菜单";
                            }
                        }
                    }

                    if (kind == ClientKind.WeChat)
                    {
                        // Must actually have a popped-up context menu (never trigger on empty chat background!)
                        if (!ctx.HasMenuRect) return;
                        if (_config.WeChatStrictVoiceDetect && !voiceConfirmed) return;
                    }
                    else if (kind == ClientKind.QQ)
                    {
                        if (!ctx.HasMenuRect) return;
                        if (!voiceConfirmed)
                        {
                            // Strictly verify QQ popped-up context menu via built-in local Windows OCR!
                            if (MenuOcr.IsAvailable)
                            {
                                bool ocrPassed = false;
                                string ocrKw = null, ocrFull = "";
                                for (int attempt = 0; attempt < 2; attempt++)
                                {
                                    if (attempt > 0)
                                    {
                                        Thread.Sleep(120);
                                        if (Interlocked.Read(ref _detectSeq) != seq) return;
                                        Rectangle retryMenu;
                                        if (beforeBmp != null && DetectMenuRectByPixelDiff(beforeBmp, patchRect, pt, out retryMenu))
                                            ctx.MenuRect = retryMenu;
                                    }
                                    using (Bitmap menuCrop = CaptureScreenRect(ctx.MenuRect))
                                    {
                                        if (MenuOcr.IsVoiceContextMenuBitmap(menuCrop, out ocrKw, out ocrFull))
                                        {
                                            ocrPassed = true;
                                            break;
                                        }
                                        // If OCR already read clear non-voice menu text (e.g. 复制/翻译), no need to retry
                                        if (!string.IsNullOrEmpty(ocrFull)) break;
                                    }
                                }

                                if (ocrPassed)
                                {
                                    voiceConfirmed = true;
                                    reason = "QQ 语音菜单 OCR 识别到「" + ocrKw + "」";
                                }
                                else
                                {
                                    return;
                                }
                            }
                            else
                            {
                                if (!_config.QQSmartChatAreaHook) return;
                                reason = "QQ 聊天区右键菜单吸附（无 OCR 语言包兜底）";
                            }
                        }
                    }

                    if (!ctx.HasMenuRect)
                    {
                        ctx.MenuRect = new Rectangle(pt.X + 8, pt.Y + 8, 176, 36);
                    }

                    SampleMenuThemeColors(ctx);
                    ctx.DetectionReason = reason;

                    if (Interlocked.Read(ref _detectSeq) != seq) return;
                    Action<CapturedContext> ev = VoiceMenuDetected;
                    if (ev != null) ev(ctx);
                }
                finally
                {
                    if (beforeBmp != null) beforeBmp.Dispose();
                }
            }
            catch { }
        }

        private static bool IsInChatMessageRegion(ClientKind kind, Rectangle win, Point pt)
        {
            if (!win.Contains(pt)) return false;
            int relX = pt.X - win.Left;
            int relY = pt.Y - win.Top;
            if (relY < 45) return false;
            if (win.Height > 400 && relY > win.Height - 135) return false;
            if (win.Width >= 800 && relX < (int)(win.Width * 0.22)) return false;
            return true;
        }

        private static IntPtr FindVisiblePopupWindowForPid(uint targetPid, IntPtr mainHwnd, Point clickPt)
        {
            IntPtr best = IntPtr.Zero;
            int bestDist = int.MaxValue;

            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (h == mainHwnd || !IsWindowVisible(h)) return true;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid != targetPid) return true;

                RECT r;
                if (!GetWindowRect(h, out r)) return true;
                int w = r.Right - r.Left;
                int hgt = r.Bottom - r.Top;
                if (w < 75 || w > 480 || hgt < 45 || hgt > 780) return true;

                StringBuilder csb = new StringBuilder(128);
                GetClassNameW(h, csb, 128);
                string cls = csb.ToString();
                bool looksPopup = cls.IndexOf("Popup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  cls.IndexOf("Tool", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  cls.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  cls.IndexOf("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!looksPopup) return true;

                int dx = (clickPt.X >= r.Left && clickPt.X <= r.Right) ? 0 : Math.Min(Math.Abs(r.Left - clickPt.X), Math.Abs(r.Right - clickPt.X));
                int dy = (clickPt.Y >= r.Top && clickPt.Y <= r.Bottom) ? 0 : Math.Min(Math.Abs(r.Top - clickPt.Y), Math.Abs(r.Bottom - clickPt.Y));
                int dist = dx + dy;
                if (dist <= 220 && dist < bestDist)
                {
                    bestDist = dist;
                    best = h;
                }
                return true;
            }, IntPtr.Zero);

            return best;
        }

        private static bool InspectPopupUiaForVoice(IntPtr popupHwnd, out string matchedKeyword)
        {
            matchedKeyword = null;
            try
            {
                AutomationElement root = AutomationElement.FromHandle(popupHwnd);
                if (root == null) return false;
                AutomationElementCollection all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                int limit = Math.Min(all.Count, 80);
                bool hasNegative = false;
                for (int i = 0; i < limit; i++)
                {
                    string name = "";
                    try { name = all[i].Current.Name ?? ""; } catch { continue; }
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    for (int k = 0; k < VoiceMenuKeywords.Length; k++)
                    {
                        if (name.IndexOf(VoiceMenuKeywords[k], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            matchedKeyword = name.Trim();
                            return true;
                        }
                    }
                    for (int n = 0; n < NonVoiceMenuKeywords.Length; n++)
                    {
                        if (name.IndexOf(NonVoiceMenuKeywords[n], StringComparison.OrdinalIgnoreCase) >= 0)
                            hasNegative = true;
                    }
                }
                if (hasNegative) return false;
            }
            catch { }
            return false;
        }

        private static bool InspectPointUiaForVoice(Point pt, out int durationHint, out string reason)
        {
            durationHint = 0;
            reason = null;
            try
            {
                AutomationElement el = AutomationElement.FromPoint(new System.Windows.Point(pt.X, pt.Y));
                TreeWalker walker = TreeWalker.ControlViewWalker;
                for (int depth = 0; depth < 4 && el != null; depth++)
                {
                    string name = "";
                    string cls = "";
                    try
                    {
                        name = el.Current.Name ?? "";
                        cls = el.Current.ClassName ?? "";
                    }
                    catch { break; }

                    // Explicitly reject non-voice WeChat message bubble types (text/image/video/file/emoji/session/input)
                    if (cls.IndexOf("ChatTextItemView", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cls.IndexOf("ChatImageItemView", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cls.IndexOf("ChatVideoItemView", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cls.IndexOf("ChatFileItemView", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cls.IndexOf("ChatEmojiItemView", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cls.IndexOf("ChatSessionCell", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cls.IndexOf("ChatInputField", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return false;
                    }

                    if (cls.IndexOf("ChatVoiceItemView", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cls.IndexOf("VoiceItem", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cls.IndexOf("ptt", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        durationHint = ExtractSecondsHint(name);
                        reason = durationHint > 0
                            ? string.Format("UIA 识别到 {0} 秒语音条", durationHint)
                            : "UIA 识别到语音消息气泡";
                        return true;
                    }

                    try { el = walker.GetParent(el); } catch { break; }
                }
            }
            catch { }
            return false;
        }

        private static int ExtractSecondsHint(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsDigit(s[i]))
                {
                    int j = i;
                    while (j < s.Length && char.IsDigit(s[j])) j++;
                    if (j < s.Length && (s[j] == '"' || s[j] == '\'' || s[j] == '″' || s[j] == '秒'))
                    {
                        int v;
                        if (int.TryParse(s.Substring(i, j - i), out v) && v >= 1 && v <= 60)
                            return v;
                    }
                    i = j;
                }
            }
            return 0;
        }

        private static Rectangle BuildPatchRect(Point pt)
        {
            Rectangle bounds = System.Windows.Forms.Screen.FromPoint(pt).Bounds;
            int w = Math.Min(600, bounds.Width);
            int h = Math.Min(740, bounds.Height);
            int x = Math.Max(bounds.Left, Math.Min(bounds.Right - w, pt.X - 280));
            int y = Math.Max(bounds.Top, Math.Min(bounds.Bottom - h, pt.Y - 260));
            return new Rectangle(x, y, w, h);
        }

        private static Bitmap CaptureScreenRect(Rectangle r)
        {
            Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        private static bool DetectMenuRectByPixelDiff(Bitmap before, Rectangle patchRect, Point clickPt, out Rectangle menuRect)
        {
            menuRect = Rectangle.Empty;
            Bitmap after = null;
            try
            {
                after = CaptureScreenRect(patchRect);
                int w = Math.Min(before.Width, after.Width);
                int h = Math.Min(before.Height, after.Height);

                BitmapData bd1 = before.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                BitmapData bd2 = after.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    int stride1 = bd1.Stride;
                    int stride2 = bd2.Stride;
                    byte[] p1 = new byte[stride1 * h];
                    byte[] p2 = new byte[stride2 * h];
                    Marshal.Copy(bd1.Scan0, p1, 0, p1.Length);
                    Marshal.Copy(bd2.Scan0, p2, 0, p2.Length);

                    int[] rowCount = new int[h];
                    int[] colCount = new int[w];

                    for (int y = 0; y < h; y += 2)
                    {
                        int r1 = y * stride1;
                        int r2 = y * stride2;
                        for (int x = 0; x < w; x += 2)
                        {
                            int o1 = r1 + x * 3;
                            int o2 = r2 + x * 3;
                            int diff = Math.Abs(p1[o1] - p2[o2]) + Math.Abs(p1[o1 + 1] - p2[o2 + 1]) + Math.Abs(p1[o1 + 2] - p2[o2 + 2]);
                            if (diff >= 18)
                            {
                                rowCount[y]++;
                                colCount[x]++;
                            }
                        }
                    }

                    int minX = -1, maxX = -1, minY = -1, maxY = -1;
                    for (int x = 0; x < w; x += 2)
                    {
                        if (colCount[x] >= 20)
                        {
                            if (minX < 0) minX = x;
                            maxX = x;
                        }
                    }
                    for (int y = 0; y < h; y += 2)
                    {
                        if (rowCount[y] >= 24)
                        {
                            if (minY < 0) minY = y;
                            maxY = y;
                        }
                    }

                    if (minX < 0 || minY < 0) return false;
                    int mw = maxX - minX + 2;
                    int mh = maxY - minY + 2;
                    if (mw < 80 || mw > 520 || mh < 55 || mh > 820) return false;

                    Rectangle candidate = new Rectangle(patchRect.Left + minX, patchRect.Top + minY, mw, mh);
                    int distX = (clickPt.X >= candidate.Left && clickPt.X <= candidate.Right) ? 0 : Math.Min(Math.Abs(candidate.Left - clickPt.X), Math.Abs(candidate.Right - clickPt.X));
                    int distY = (clickPt.Y >= candidate.Top && clickPt.Y <= candidate.Bottom) ? 0 : Math.Min(Math.Abs(candidate.Top - clickPt.Y), Math.Abs(candidate.Bottom - clickPt.Y));
                    if (distX > 110 || distY > 110) return false;

                    menuRect = candidate;
                    return true;
                }
                finally
                {
                    before.UnlockBits(bd1);
                    after.UnlockBits(bd2);
                }
            }
            catch { return false; }
            finally { if (after != null) after.Dispose(); }
        }

        private static void SampleMenuThemeColors(CapturedContext ctx)
        {
            try
            {
                Rectangle r = ctx.MenuRect;
                if (r.Width < 40 || r.Height < 24) return;
                int sx = r.Left + Math.Min(14, r.Width / 6);
                int sy = r.Top + Math.Min(14, r.Height / 4);
                using (Bitmap probe = new Bitmap(8, 8, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(probe))
                        g.CopyFromScreen(sx, sy, 0, 0, new Size(8, 8), CopyPixelOperation.SourceCopy);

                    int sumR = 0, sumG = 0, sumB = 0, cnt = 0;
                    for (int y = 0; y < 8; y++)
                        for (int x = 0; x < 8; x++)
                        {
                            Color c = probe.GetPixel(x, y);
                            sumR += c.R; sumG += c.G; sumB += c.B; cnt++;
                        }

                    if (cnt > 0)
                    {
                        int avgR = sumR / cnt, avgG = sumG / cnt, avgB = sumB / cnt;
                        double lum = 0.299 * avgR + 0.587 * avgG + 0.114 * avgB;
                        ctx.IsDarkTheme = (lum < 128.0);
                        if (ctx.IsDarkTheme)
                        {
                            ctx.MenuBackColor = Color.FromArgb(ClampByte(avgR, 28, 56), ClampByte(avgG, 28, 56), ClampByte(avgB, 28, 56));
                            ctx.MenuBorderColor = Color.FromArgb(72, 75, 82);
                            ctx.MenuTextColor = Color.FromArgb(240, 242, 246);
                            ctx.MenuHoverColor = Color.FromArgb(62, 66, 74);
                        }
                        else
                        {
                            ctx.MenuBackColor = Color.FromArgb(ClampByte(avgR, 246, 255), ClampByte(avgG, 246, 255), ClampByte(avgB, 246, 255));
                            ctx.MenuBorderColor = Color.FromArgb(220, 224, 230);
                            ctx.MenuTextColor = Color.FromArgb(26, 28, 32);
                            ctx.MenuHoverColor = Color.FromArgb(236, 240, 245);
                        }
                    }
                }
            }
            catch { }
        }

        private static int ClampByte(int v, int lo, int hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        public static ClientKind IdentifyClientAtPoint(Point pt, out IntPtr rootHwnd, out uint pid, out string procName)
        {
            rootHwnd = IntPtr.Zero;
            pid = 0;
            procName = "";

            POINT p = new POINT { x = pt.X, y = pt.Y };
            IntPtr hwnd = WindowFromPoint(p);
            if (hwnd == IntPtr.Zero) return ClientKind.Unknown;

            IntPtr root = GetAncestor(hwnd, 2);
            if (root == IntPtr.Zero) root = hwnd;

            GetWindowThreadProcessId(root, out pid);
            procName = GetProcBaseName(pid);
            rootHwnd = root;

            if (string.Equals(procName, "Weixin.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(procName, "WeChat.exe", StringComparison.OrdinalIgnoreCase))
                return ClientKind.WeChat;

            if (string.Equals(procName, "QQ.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(procName, "TIM.exe", StringComparison.OrdinalIgnoreCase))
                return ClientKind.QQ;

            return ClientKind.Unknown;
        }

        private static string GetProcBaseName(uint pid)
        {
            if (pid == 0) return "";
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                uint sz = 520;
                StringBuilder sb = new StringBuilder(520);
                if (QueryFullProcessImageNameW(h, 0, sb, ref sz))
                    return Path.GetFileName(sb.ToString());
                return "";
            }
            finally { CloseHandle(h); }
        }

        private static string GetWindowTitle(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(256);
            GetWindowTextW(hwnd, sb, 256);
            return sb.ToString().Trim();
        }
    }
}
