using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ParrotVoice
{
    public class SendOutcome
    {
        public bool Ok;
        public string Message;
    }

    public static class ClientSender
    {
        private const uint CF_UNICODETEXT = 13;
        private const uint CF_HDROP = 15;
        private const uint GMEM_MOVEABLE = 0x0002;
        private const uint GMEM_ZEROINIT = 0x0040;
        private const int SW_RESTORE = 9;
        private const int SW_SHOW = 5;

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;

        private const ushort VK_BACK = 0x08;
        private const ushort VK_RETURN = 0x0D;
        private const ushort VK_CONTROL = 0x11;
        private const ushort VK_MENU = 0x12;
        private const ushort VK_RMENU = 0xA5;
        private const ushort VK_ESCAPE = 0x1B;
        private const ushort VK_SPACE = 0x20;
        private const ushort VK_A = 0x41;
        private const ushort VK_F = 0x46;
        private const ushort VK_V = 0x56;

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct DROPFILES { public uint pFiles; public int ptX, ptY, fNC, fWide; }
        [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }
        [StructLayout(LayoutKind.Explicit)] private struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public HARDWAREINPUT hi; }
        [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public INPUTUNION u; }

        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
        [DllImport("user32.dll")] private static extern uint SendInput(uint nInputs, INPUT[] inputs, int cbSize);
        [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);
        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr hWndNewOwner);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern bool EmptyClipboard();
        [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr hMem);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr hMem);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr hMem);

        private static INPUT KeyInput(ushort vk, bool up, bool extended)
        {
            INPUT inp = new INPUT();
            inp.type = INPUT_KEYBOARD;
            inp.u.ki.wVk = vk;
            inp.u.ki.wScan = (ushort)MapVirtualKeyW(vk, 0);
            uint flags = up ? KEYEVENTF_KEYUP : 0;
            if (extended) flags |= KEYEVENTF_EXTENDEDKEY;
            inp.u.ki.dwFlags = flags;
            return inp;
        }

        public static void TapKey(ushort vk)
        {
            INPUT[] arr = new[] { KeyInput(vk, false, false), KeyInput(vk, true, false) };
            SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void PressCombo(ushort vk1, ushort vk2)
        {
            INPUT[] arr = new[]
            {
                KeyInput(vk1, false, false),
                KeyInput(vk2, false, false),
                KeyInput(vk2, true, false),
                KeyInput(vk1, true, false)
            };
            SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void ClickScreen(int x, int y)
        {
            SetCursorPos(x, y);
            Thread.Sleep(30);
            INPUT down = new INPUT { type = INPUT_MOUSE };
            down.u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
            INPUT up = new INPUT { type = INPUT_MOUSE };
            up.u.mi.dwFlags = MOUSEEVENTF_LEFTUP;
            SendInput(2, new[] { down, up }, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void MouseDownAt(int x, int y)
        {
            SetCursorPos(x, y);
            Thread.Sleep(35);
            INPUT down = new INPUT { type = INPUT_MOUSE };
            down.u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
            SendInput(1, new[] { down }, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void MouseUpCurrent()
        {
            INPUT up = new INPUT { type = INPUT_MOUSE };
            up.u.mi.dwFlags = MOUSEEVENTF_LEFTUP;
            SendInput(1, new[] { up }, Marshal.SizeOf(typeof(INPUT)));
        }

        public static bool BringToFront(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SW_RESTORE);
                Thread.Sleep(220);
            }
            else ShowWindow(hwnd, SW_SHOW);

            if (GetForegroundWindow() == hwnd) return true;

            uint curTid = GetCurrentThreadId();
            for (int attempt = 0; attempt < 4; attempt++)
            {
                IntPtr fg = GetForegroundWindow();
                uint p1, p2;
                uint fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out p1) : 0;
                uint tgtTid = GetWindowThreadProcessId(hwnd, out p2);
                bool a1 = false, a2 = false;
                try
                {
                    if (fgTid != 0 && fgTid != curTid) a1 = AttachThreadInput(curTid, fgTid, true);
                    if (tgtTid != 0 && tgtTid != curTid) a2 = AttachThreadInput(curTid, tgtTid, true);
                    if (attempt >= 1) { TapKey(VK_MENU); Thread.Sleep(20); }
                    BringWindowToTop(hwnd);
                    SetForegroundWindow(hwnd);
                }
                finally
                {
                    if (a2) AttachThreadInput(curTid, tgtTid, false);
                    if (a1) AttachThreadInput(curTid, fgTid, false);
                }
                Thread.Sleep(80);
                if (GetForegroundWindow() == hwnd) return true;
            }
            return GetForegroundWindow() == hwnd;
        }

        public static bool SetClipboardText(string text)
        {
            byte[] bytes = Encoding.Unicode.GetBytes((text ?? "") + "\0");
            for (int i = 0; i < 12; i++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        EmptyClipboard();
                        IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes.Length);
                        if (hMem == IntPtr.Zero) return false;
                        IntPtr p = GlobalLock(hMem);
                        if (p == IntPtr.Zero) { GlobalFree(hMem); return false; }
                        try { Marshal.Copy(bytes, 0, p, bytes.Length); }
                        finally { GlobalUnlock(hMem); }
                        if (SetClipboardData(CF_UNICODETEXT, hMem) == IntPtr.Zero) { GlobalFree(hMem); return false; }
                        return true;
                    }
                    finally { CloseClipboard(); }
                }
                Thread.Sleep(25);
            }
            return false;
        }

        public static bool SetClipboardFileDrop(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return false;
            byte[] pathBytes = Encoding.Unicode.GetBytes(filePath + "\0\0");
            int headerSize = Marshal.SizeOf(typeof(DROPFILES));
            int totalSize = headerSize + pathBytes.Length;

            for (int i = 0; i < 12; i++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        EmptyClipboard();
                        IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)totalSize);
                        if (hMem == IntPtr.Zero) return false;
                        IntPtr p = GlobalLock(hMem);
                        if (p == IntPtr.Zero) { GlobalFree(hMem); return false; }
                        try
                        {
                            DROPFILES df = new DROPFILES { pFiles = (uint)headerSize, fWide = 1 };
                            Marshal.StructureToPtr(df, p, false);
                            Marshal.Copy(pathBytes, 0, new IntPtr(p.ToInt64() + headerSize), pathBytes.Length);
                        }
                        finally { GlobalUnlock(hMem); }
                        if (SetClipboardData(CF_HDROP, hMem) == IntPtr.Zero) { GlobalFree(hMem); return false; }
                        return true;
                    }
                    finally { CloseClipboard(); }
                }
                Thread.Sleep(25);
            }
            return false;
        }

        public static void TriggerVoiceBubblePlay(CapturedContext ctx)
        {
            if (ctx == null) return;
            BringToFront(ctx.TargetHwnd);
            Thread.Sleep(60);
            TapKey(VK_ESCAPE);
            Thread.Sleep(110);
            ClickScreen(ctx.ClickPoint.X, ctx.ClickPoint.Y);
        }

        public static bool SwitchToChatTarget(CapturedContext ctx, string targetName)
        {
            string t = (targetName ?? "").Trim();
            if (string.IsNullOrEmpty(t)) return true;

            if (!BringToFront(ctx.TargetHwnd)) return false;
            Thread.Sleep(110);

            PressCombo(VK_CONTROL, VK_F);
            Thread.Sleep(220);
            PressCombo(VK_CONTROL, VK_A);
            Thread.Sleep(25);
            TapKey(VK_BACK);
            Thread.Sleep(35);

            if (!SetClipboardText(t)) return false;
            Thread.Sleep(40);
            PressCombo(VK_CONTROL, VK_V);
            Thread.Sleep(480);

            TapKey(VK_RETURN);
            Thread.Sleep(320);
            return true;
        }

        private static void FocusChatInputBox(CapturedContext ctx)
        {
            RECT r;
            if (!GetWindowRect(ctx.TargetHwnd, out r)) return;
            int w = Math.Max(0, r.Right - r.Left);
            int h = Math.Max(0, r.Bottom - r.Top);
            if (w < 260 || h < 240) return;

            int clickX = r.Left + (int)(w * 0.65);
            int clickY = r.Top + (int)(h * 0.88);
            ClickScreen(clickX, clickY);
            Thread.Sleep(90);
        }

        public static SendOutcome SendAsAudioFile(CapturedContext ctx, string audioFilePath, string forwardTarget, Action<string> onStatus)
        {
            if (!File.Exists(audioFilePath))
                return new SendOutcome { Ok = false, Message = "音频文件生成失败：" + audioFilePath };

            if (!BringToFront(ctx.TargetHwnd))
                return new SendOutcome { Ok = false, Message = "无法激活 " + ctx.ClientDisplayName + " 窗口，请确认窗口未关闭。" };

            if (!string.IsNullOrWhiteSpace(forwardTarget))
            {
                if (onStatus != null) onStatus("正在搜索并切换到「" + forwardTarget.Trim() + "」...");
                if (!SwitchToChatTarget(ctx, forwardTarget))
                    return new SendOutcome { Ok = false, Message = "切换到转发对象失败，请重试。" };
            }

            if (onStatus != null) onStatus("正在粘贴音频并发送...");
            FocusChatInputBox(ctx);

            if (!SetClipboardFileDrop(audioFilePath))
                return new SendOutcome { Ok = false, Message = "写入音频文件到剪贴板失败。" };

            Thread.Sleep(60);
            PressCombo(VK_CONTROL, VK_V);
            Thread.Sleep(420);
            TapKey(VK_RETURN);
            Thread.Sleep(120);

            string dst = string.IsNullOrWhiteSpace(forwardTarget) ? "当前聊天/群" : ("「" + forwardTarget.Trim() + "」");
            return new SendOutcome
            {
                Ok = true,
                Message = string.Format("已通过 {0} 发送音频文件给 {1}", ctx.ClientDisplayName, dst)
            };
        }

        // Shared virtual-mic injection helper for BOTH WeChat 4.2 and QQ 9.9.31 native voice bubbles!
        private static SendOutcome SendNativeVoiceBubbleCore(
            CapturedContext ctx,
            float[] monoSamples,
            int sampleRate,
            AppConfig cfg,
            string forwardTarget,
            bool isQQ,
            Action<string> onStatus)
        {
            if (monoSamples == null || monoSamples.Length < sampleRate / 5)
                return new SendOutcome { Ok = false, Message = "采集到的音频时长太短（不足 0.2 秒），无法发送语音条。" };

            if ((double)monoSamples.Length / sampleRate > 59.0)
            {
                int cut = sampleRate * 59;
                float[] trimmed = new float[cut];
                Array.Copy(monoSamples, trimmed, cut);
                monoSamples = trimmed;
            }

            AudioDeviceInfo virtRender, virtCapture;
            bool hasVirtCable = AudioEngine.FindVirtualCablePair(cfg, out virtRender, out virtCapture);

            if (!hasVirtCable && !cfg.AllowAcousticFallback)
            {
                return new SendOutcome
                {
                    Ok = false,
                    Message = "未检测到虚拟声卡 VB-Cable（戴耳机直接外放会录成空语音！）。请点击上方「一键安装 VB-Cable」（免费，装完两边都能纯数字发真语音条），或先切「发音频文件」立即发送。"
                };
            }

            if (!BringToFront(ctx.TargetHwnd))
                return new SendOutcome { Ok = false, Message = "无法激活 " + ctx.ClientDisplayName + " 窗口。" };

            if (!string.IsNullOrWhiteSpace(forwardTarget))
            {
                if (onStatus != null) onStatus("正在搜索并切换到「" + forwardTarget.Trim() + "」...");
                if (!SwitchToChatTarget(ctx, forwardTarget))
                    return new SendOutcome { Ok = false, Message = "切换到转发对象失败。" };
            }

            string origCaptureId = null;
            bool switchedMic = false;
            SavedEndpointVolume savedRenderVol = new SavedEndpointVolume();
            SavedEndpointVolume savedCapVol = new SavedEndpointVolume();
            bool holdingKey = false;
            bool holdingMouse = false;
            bool enteredQQVoiceMode = false;

            try
            {
                if (hasVirtCable)
                {
                    if (onStatus != null) onStatus("正在临时切至虚拟麦克风「" + virtCapture.Name + "」...");
                    savedRenderVol = AudioEngine.EnsureEndpointAudibleAndSave(virtRender.Id, 0.88f);
                    savedCapVol = AudioEngine.EnsureEndpointAudibleAndSave(virtCapture.Id, 0.92f);
                    origCaptureId = AudioEngine.GetDefaultDeviceId(true);
                    if (!string.Equals(origCaptureId, virtCapture.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        switchedMic = AudioEngine.SetDefaultEndpoint(virtCapture.Id);
                        Thread.Sleep(320);
                    }
                }
                else
                {
                    if (onStatus != null) onStatus("警告：未装虚拟声卡，正在使用外放直录（戴耳机时容易录成空语音）...");
                }

                BringToFront(ctx.TargetHwnd);
                Thread.Sleep(120);

                if (isQQ)
                {
                    int chatLeft;
                    List<Point> micCandidates = FindQQMicButtonCandidates(ctx.TargetHwnd, cfg, out chatLeft);
                    if (micCandidates.Count == 0)
                        return new SendOutcome { Ok = false, Message = "未能定位 QQ 工具栏的麦克风按钮，请确认 QQ 聊天窗口未遮挡。" };

                    if (onStatus != null) onStatus("正在打开 QQ 语音面板并按住蓝色麦克风录制真语音条...");
                    Point blueBtn = Point.Empty;
                    for (int ci = 0; ci < micCandidates.Count; ci++)
                    {
                        ClickScreen(micCandidates[ci].X, micCandidates[ci].Y);
                        enteredQQVoiceMode = true;
                        Thread.Sleep(420);

                        blueBtn = FindQQBlueRecordButtonCenter(ctx.TargetHwnd, chatLeft);
                        if (!blueBtn.IsEmpty) break;

                        // Dismiss any unintended popover (e.g. voice-to-text) before trying next candidate
                        TapKey(VK_ESCAPE);
                        Thread.Sleep(180);
                        enteredQQVoiceMode = false;
                    }

                    if (blueBtn.IsEmpty)
                        return new SendOutcome
                        {
                            Ok = false,
                            Message = "未检测到 QQ 蓝色录音圆钮（可能当前 QQ 版本无语音按钮或布局特殊）。可在「设置」点「校准 QQ 麦克风位置」，或切换「发音频文件」。"
                        };

                    MouseDownAt(blueBtn.X, blueBtn.Y);
                    holdingMouse = true;
                }
                else
                {
                    FocusChatInputBox(ctx);
                    Thread.Sleep(120);
                    if (onStatus != null) onStatus("正在按住右 Alt 录制并注入微信真语音条...");

                    INPUT down = KeyInput(VK_RMENU, false, true);
                    SendInput(1, new[] { down }, Marshal.SizeOf(typeof(INPUT)));
                    holdingKey = true;
                }

                // Give client audio recorder time to open stream cleanly
                Thread.Sleep(420);

                string renderTargetId = hasVirtCable ? virtRender.Id : null;
                bool played = AudioEngine.PlayMonoToDevice(monoSamples, sampleRate, renderTargetId, null);

                Thread.Sleep(280);

                // Release button/key -> sends real voice bubble!
                if (holdingMouse)
                {
                    MouseUpCurrent();
                    holdingMouse = false;
                }
                if (holdingKey)
                {
                    INPUT up = KeyInput(VK_RMENU, true, true);
                    SendInput(1, new[] { up }, Marshal.SizeOf(typeof(INPUT)));
                    holdingKey = false;
                }

                if (enteredQQVoiceMode)
                {
                    Thread.Sleep(300);
                    TapKey(VK_ESCAPE); // Cleanly exit QQ voice recording panel back to text input
                    enteredQQVoiceMode = false;
                }

                if (!played)
                    return new SendOutcome { Ok = false, Message = "向虚拟声卡输出语音流失败，请检查 VB-Cable 设备状态。" };

                string dst = string.IsNullOrWhiteSpace(forwardTarget)
                    ? ("当前" + ctx.ClientDisplayName + "聊天/群")
                    : ("「" + forwardTarget.Trim() + "」");
                string note = hasVirtCable ? "（VB-Cable 纯数字无损注入）" : "（外放直录）";
                return new SendOutcome
                {
                    Ok = true,
                    Message = string.Format("已向 {0} 发送{1}真语音条 {2}", dst, ctx.ClientDisplayName, note)
                };
            }
            catch (Exception ex)
            {
                return new SendOutcome { Ok = false, Message = ctx.ClientDisplayName + "语音条发送异常：" + ex.Message };
            }
            finally
            {
                if (holdingMouse) { try { MouseUpCurrent(); } catch { } }
                if (holdingKey)
                {
                    try
                    {
                        INPUT up = KeyInput(VK_RMENU, true, true);
                        SendInput(1, new[] { up }, Marshal.SizeOf(typeof(INPUT)));
                    }
                    catch { }
                }
                if (enteredQQVoiceMode)
                {
                    try { Thread.Sleep(120); TapKey(VK_ESCAPE); } catch { }
                }
                Thread.Sleep(180);
                AudioEngine.RestoreEndpointVolume(savedRenderVol);
                AudioEngine.RestoreEndpointVolume(savedCapVol);
                if (switchedMic && !string.IsNullOrEmpty(origCaptureId))
                {
                    AudioEngine.SetDefaultEndpoint(origCaptureId);
                }
            }
        }

        public static SendOutcome SendWeChatVoiceBubble(
            CapturedContext ctx, float[] monoSamples, int sampleRate, AppConfig cfg, string forwardTarget, Action<string> onStatus)
        {
            return SendNativeVoiceBubbleCore(ctx, monoSamples, sampleRate, cfg, forwardTarget, false, onStatus);
        }

        public static SendOutcome SendQQNativeVoiceBubble(
            CapturedContext ctx, float[] monoSamples, int sampleRate, AppConfig cfg, string forwardTarget, Action<string> onStatus)
        {
            return SendNativeVoiceBubbleCore(ctx, monoSamples, sampleRate, cfg, forwardTarget, true, onStatus);
        }

        public static Point FindQQMicButtonPos(IntPtr qqHwnd, AppConfig cfg)
        {
            int chatLeft;
            return FindQQMicButtonPos(qqHwnd, cfg, out chatLeft);
        }

        // Detects QQ chat pane left divider and input toolbar top divider dynamically
        private static void DetectQQDividers(IntPtr qqHwnd, out RECT r, out double scale, out int chatLeft, out int toolbarTop)
        {
            r = new RECT();
            scale = 1.0;
            chatLeft = 0;
            toolbarTop = 0;
            if (!GetWindowRect(qqHwnd, out r)) return;
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (w < 400 || h < 300) return;

            try
            {
                uint dpi = GetDpiForWindow(qqHwnd);
                if (dpi > 0) scale = dpi / 96.0;
            }
            catch { }

            chatLeft = (int)Math.Round(306.0 * scale);
            toolbarTop = h - (int)Math.Round(210.0 * scale);

            try
            {
                using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);

                    int xStart = Math.Max(40, (int)(w * 0.14));
                    int xEnd = Math.Min(w - 200, (int)(w * 0.48));
                    int yScanStart = (int)(h * 0.22);
                    int yScanEnd = (int)(h * 0.62);
                    int bestX = -1, bestXScore = 0;

                    for (int x = xStart; x < xEnd; x++)
                    {
                        int score = 0;
                        for (int y = yScanStart; y < yScanEnd; y += 6)
                        {
                            Color c1 = bmp.GetPixel(x, y);
                            Color c2 = bmp.GetPixel(x + 2, y);
                            int d = Math.Abs(c1.R - c2.R) + Math.Abs(c1.G - c2.G) + Math.Abs(c1.B - c2.B);
                            if (d >= 12 && d <= 90) score++;
                        }
                        if (score > bestXScore) { bestXScore = score; bestX = x; }
                    }
                    if (bestX > 0 && bestXScore >= (yScanEnd - yScanStart) / 10) chatLeft = bestX;

                    int hxStart = Math.Min(w - 60, chatLeft + (int)(50 * scale));
                    int hxEnd = w - (int)(50 * scale);
                    int yTop = (int)(h * 0.54);
                    int yBot = (int)(h * 0.89);
                    int bestY = -1, bestYScore = 0;

                    for (int y = yTop; y < yBot; y++)
                    {
                        int score = 0;
                        for (int x = hxStart; x < hxEnd; x += 12)
                        {
                            Color ca = bmp.GetPixel(x, y - 2);
                            Color cb = bmp.GetPixel(x, y);
                            Color cc = bmp.GetPixel(x, y + 2);
                            int d1 = Math.Abs(ca.R - cb.R) + Math.Abs(ca.G - cb.G) + Math.Abs(ca.B - cb.B);
                            int d2 = Math.Abs(cc.R - cb.R) + Math.Abs(cc.G - cb.G) + Math.Abs(cc.B - cb.B);
                            if ((d1 >= 10 && d1 <= 85) || (d2 >= 10 && d2 <= 85)) score++;
                        }
                        if (score > bestYScore) { bestYScore = score; bestY = y; }
                    }
                    if (bestY > 0 && bestYScore >= (hxEnd - hxStart) / 20) toolbarTop = bestY;
                }
            }
            catch { }
        }

        // Automatically scans the QQ toolbar row to cluster foreground icons (works identically
        // across private chats, group chats, different icon counts, any DPI, and Light/Dark themes!).
        // Returns prioritized candidate points: [2nd-from-right of left cluster ([🎤] before [🎙️文]),
        // last of left cluster (if no [🎙️文]), and user-calibrated offset fallback].
        public static List<Point> FindQQMicButtonCandidates(IntPtr qqHwnd, AppConfig cfg, out int chatLeftOut)
        {
            List<Point> candidates = new List<Point>();
            RECT r; double scale; int chatLeft, toolbarTop;
            DetectQQDividers(qqHwnd, out r, out scale, out chatLeft, out toolbarTop);
            chatLeftOut = chatLeft;
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (w < 400 || h < 300) return candidates;

            int stripTop = toolbarTop + (int)Math.Round(7.0 * scale);
            int stripH = Math.Max(20, (int)Math.Round(34.0 * scale));
            int stripLeft = chatLeft + (int)Math.Round(8.0 * scale);
            int stripW = Math.Max(120, w - stripLeft - (int)Math.Round(60.0 * scale));

            if (stripTop + stripH < h && stripLeft + stripW <= w)
            {
                try
                {
                    using (Bitmap bmp = new Bitmap(stripW, stripH, PixelFormat.Format24bppRgb))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                            g.CopyFromScreen(r.Left + stripLeft, r.Top + stripTop, 0, 0, new Size(stripW, stripH), CopyPixelOperation.SourceCopy);

                        // Sample clean background color from the empty middle-right zone of the toolbar (~72% across)
                        int bgSampleX = Math.Min(stripW - 10, Math.Max(10, (int)(stripW * 0.72)));
                        Color bg = bmp.GetPixel(bgSampleX, stripH / 2);

                        bool[] colHasFg = new bool[stripW];
                        for (int x = 0; x < stripW; x++)
                        {
                            int fgPixels = 0;
                            for (int y = 2; y < stripH - 2; y++)
                            {
                                Color c = bmp.GetPixel(x, y);
                                int diff = Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B);
                                if (diff >= 38) fgPixels++;
                            }
                            if (fgPixels >= 3) colHasFg[x] = true;
                        }

                        // Cluster foreground columns into individual icons; stop when encountering the wide empty gap
                        // separating the left icon group from the right-side history clock icon.
                        int maxIntraIconGap = Math.Max(5, (int)Math.Round(9.0 * scale));
                        int groupBreakGap = Math.Max(45, (int)Math.Round(55.0 * scale));
                        int minIconWidth = Math.Max(8, (int)Math.Round(10.0 * scale));

                        List<int> iconCentersX = new List<int>();
                        int curStart = -1;
                        int lastFgX = -1;
                        int lastIconEnd = -1;

                        for (int x = 0; x < stripW; x++)
                        {
                            if (colHasFg[x])
                            {
                                if (curStart < 0)
                                {
                                    if (lastIconEnd >= 0 && (x - lastIconEnd) >= groupBreakGap && iconCentersX.Count >= 4)
                                        break; // Reached the wide gap before right-side toolbar icons
                                    curStart = x;
                                }
                                lastFgX = x;
                            }
                            else if (curStart >= 0 && (x - lastFgX) > maxIntraIconGap)
                            {
                                if ((lastFgX - curStart + 1) >= minIconWidth)
                                {
                                    iconCentersX.Add((curStart + lastFgX) / 2);
                                    lastIconEnd = lastFgX;
                                }
                                curStart = -1;
                            }
                        }
                        if (curStart >= 0 && (lastFgX - curStart + 1) >= minIconWidth)
                        {
                            iconCentersX.Add((curStart + lastFgX) / 2);
                        }

                        int centerY = r.Top + stripTop + stripH / 2;
                        if (iconCentersX.Count >= 2)
                        {
                            // In QQ 9.9+, [🎤] is immediately left of [🎙️文] (2nd from right of left toolbar cluster)
                            candidates.Add(new Point(r.Left + stripLeft + iconCentersX[iconCentersX.Count - 2], centerY));
                            // Fallback if a QQ version does not show [🎙️文] and [🎤] is the rightmost icon
                            candidates.Add(new Point(r.Left + stripLeft + iconCentersX[iconCentersX.Count - 1], centerY));
                        }
                        else if (iconCentersX.Count == 1)
                        {
                            candidates.Add(new Point(r.Left + stripLeft + iconCentersX[0], centerY));
                        }
                    }
                }
                catch { }
            }

            // Final fallback: user-calibrated / default logical offset
            int offX = (cfg != null && cfg.QQMicOffsetX > 0) ? cfg.QQMicOffsetX : 255;
            int offY = (cfg != null && cfg.QQMicOffsetY > 0) ? cfg.QQMicOffsetY : 23;
            Point fallbackPt = new Point(r.Left + chatLeft + (int)Math.Round(offX * scale), r.Top + toolbarTop + (int)Math.Round(offY * scale));
            bool dup = false;
            foreach (Point p in candidates)
            {
                if (Math.Abs(p.X - fallbackPt.X) <= 10 && Math.Abs(p.Y - fallbackPt.Y) <= 10) { dup = true; break; }
            }
            if (!dup) candidates.Add(fallbackPt);

            return candidates;
        }

        // Dynamically locates QQ's [🎤] toolbar icon using auto icon-cluster detection
        public static Point FindQQMicButtonPos(IntPtr qqHwnd, AppConfig cfg, out int chatLeftOut)
        {
            List<Point> list = FindQQMicButtonCandidates(qqHwnd, cfg, out chatLeftOut);
            return list.Count > 0 ? list[0] : Point.Empty;
        }

        public static bool CalibrateQQMicFromCursor(out int offX, out int offY, out string detail)
        {
            offX = 255; offY = 23; detail = "";
            POINT p;
            if (!GetCursorPos(out p)) { detail = "获取鼠标坐标失败"; return false; }

            IntPtr root; uint pid; string proc;
            ClientKind kind = ClientDetector.IdentifyClientAtPoint(new Point(p.x, p.y), out root, out pid, out proc);
            if (kind != ClientKind.QQ || root == IntPtr.Zero)
            {
                detail = "鼠标当前未停留在 QQ 窗口上，请重试并将鼠标悬停在 QQ 工具栏的 [🎤] 图标中心。";
                return false;
            }

            RECT r; double scale; int chatLeft, toolbarTop;
            DetectQQDividers(root, out r, out scale, out chatLeft, out toolbarTop);
            int lx = (int)Math.Round((p.x - (r.Left + chatLeft)) / Math.Max(0.5, scale));
            int ly = (int)Math.Round((p.y - (r.Top + toolbarTop)) / Math.Max(0.5, scale));
            if (lx < 40 || lx > 700 || ly < 4 || ly > 100)
            {
                detail = string.Format("测得逻辑偏移 ({0}, {1}) 超出正常工具栏范围，请确保鼠标正对着 [🎤] 麦克风图标。", lx, ly);
                return false;
            }
            offX = lx;
            offY = ly;
            detail = string.Format("校准成功！已记录 QQ 麦克风逻辑偏移 X={0}, Y={1}（DPI {2:F2}x），请点击「保存设置」。", offX, offY, scale);
            return true;
        }

        // Finds the exact centroid of QQ's giant #0099FF blue microphone record circle in the bottom chat pane.
        // Returns Point.Empty if the blue record circle did not appear (prevents blind clicking!).
        public static Point FindQQBlueRecordButtonCenter(IntPtr qqHwnd, int chatLeft)
        {
            RECT r;
            if (!GetWindowRect(qqHwnd, out r)) return Point.Empty;
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (w < 400 || h < 300) return Point.Empty;

            double scale = 1.0;
            try
            {
                uint dpi = GetDpiForWindow(qqHwnd);
                if (dpi > 0) scale = dpi / 96.0;
            }
            catch { }

            if (chatLeft <= 0) chatLeft = (int)Math.Round(306.0 * scale);
            int scanX = Math.Max(0, chatLeft + 20);
            int scanW = Math.Max(100, w - scanX - 20);
            int scanH = Math.Min(h / 2, (int)Math.Round(240.0 * scale));
            int scanY = Math.Max(0, h - scanH);

            try
            {
                using (Bitmap bmp = new Bitmap(scanW, scanH, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(r.Left + scanX, r.Top + scanY, 0, 0, new Size(scanW, scanH), CopyPixelOperation.SourceCopy);

                    long sumX = 0, sumY = 0, cnt = 0;
                    for (int y = 0; y < scanH; y += 2)
                    {
                        for (int x = 0; x < scanW; x += 2)
                        {
                            Color c = bmp.GetPixel(x, y);
                            if (c.B >= 200 && c.R <= 60 && c.G >= 110 && c.G <= 200 && (c.B - c.R) >= 150)
                            {
                                sumX += x;
                                sumY += y;
                                cnt++;
                            }
                        }
                    }

                    if (cnt >= 100)
                    {
                        int cx = (int)(sumX / cnt);
                        int cy = (int)(sumY / cnt);
                        return new Point(r.Left + scanX + cx, r.Top + scanY + cy);
                    }
                }
            }
            catch { }

            return Point.Empty;
        }

        public static SendOutcome DownloadAndLaunchVbCableInstaller(Action<string> onStatus)
        {
            const string url = "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack45.zip";
            string workDir = Path.Combine(AppConfig.DataDir, "vbcable");
            string zipPath = Path.Combine(workDir, "VBCABLE_Driver_Pack45.zip");
            string setupExe = Path.Combine(workDir, Environment.Is64BitOperatingSystem ? "VBCABLE_Setup_x64.exe" : "VBCABLE_Setup.exe");

            // Snapshot the user's real default speaker & mic BEFORE installing VB-Cable!
            string prevRenderId = AudioEngine.GetDefaultDeviceId(false);
            string prevCaptureId = AudioEngine.GetDefaultDeviceId(true);

            try
            {
                Directory.CreateDirectory(workDir);
                if (!File.Exists(setupExe))
                {
                    if (onStatus != null) onStatus("正在从 VB-Audio 官网下载免费虚拟声卡 VB-Cable (~1.5MB)...");
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;
                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
                        wc.DownloadFile(url, zipPath);
                    }

                    if (onStatus != null) onStatus("正在解压 VB-Cable 安装包...");
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = string.Format("-NoProfile -ExecutionPolicy Bypass -Command \"Expand-Archive -Path '{0}' -DestinationPath '{1}' -Force\"", zipPath, workDir),
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (Process p = Process.Start(psi))
                    {
                        p.WaitForExit(15000);
                    }
                }

                if (!File.Exists(setupExe))
                {
                    Process.Start("https://vb-audio.com/Cable/");
                    return new SendOutcome { Ok = false, Message = "未在解压目录找到 VB-Cable 安装程序，已为你打开官网手动下载。" };
                }

                if (onStatus != null) onStatus("已启动 VB-Cable 安装程序：请点「是」->「Install Driver」，安装结束后将自动恢复你原本的耳机和麦克风...");
                ProcessStartInfo runPsi = new ProcessStartInfo
                {
                    FileName = setupExe,
                    WorkingDirectory = workDir,
                    UseShellExecute = true,
                    Verb = "runas"
                };
                using (Process setupProc = Process.Start(runPsi))
                {
                    if (setupProc != null) setupProc.WaitForExit();
                }

                // Automatically restore user's original physical speaker & microphone!
                Thread.Sleep(600);
                if (!string.IsNullOrEmpty(prevRenderId)) AudioEngine.SetDefaultEndpoint(prevRenderId);
                if (!string.IsNullOrEmpty(prevCaptureId)) AudioEngine.SetDefaultEndpoint(prevCaptureId);

                string restoreMsg;
                AudioEngine.RestoreNonVirtualDefaultDevices(out restoreMsg);
                return new SendOutcome
                {
                    Ok = true,
                    Message = "VB-Cable 安装器已退出，并已自动恢复你的原耳机与麦克风！点击「实测回路音量」即可确认就绪。"
                };
            }
            catch (Exception ex)
            {
                return new SendOutcome { Ok = false, Message = "下载或启动 VB-Cable 失败：" + ex.Message };
            }
        }

        public static SendOutcome SendQQOneBotVoiceBubble(
            AppConfig cfg, string targetHint, string audioFilePath, Action<string> onStatus)
        {
            string baseUrl = (cfg.OneBotBaseUrl ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl))
                return new SendOutcome { Ok = false, Message = "尚未配置 OneBot HTTP 地址，请先在「设置」中配置或切换为「QQ 原生真语音条」模式。" };

            if (!File.Exists(audioFilePath))
                return new SendOutcome { Ok = false, Message = "音频文件不存在：" + audioFilePath };

            string target = (targetHint ?? "").Trim();
            if (string.IsNullOrEmpty(target))
                return new SendOutcome { Ok = false, Message = "OneBot 模式需在转发框填写群名/好友名或 group:群号 / qq:QQ号。" };

            try
            {
                if (onStatus != null) onStatus("正在通过 OneBot v11 发送 QQ 真语音条...");
                string recordFile = "base64://" + Convert.ToBase64String(File.ReadAllBytes(audioFilePath));

                bool isGroup = false;
                long targetId = 0;
                if (target.StartsWith("group:", StringComparison.OrdinalIgnoreCase))
                {
                    isGroup = true;
                    long.TryParse(target.Substring(6).Trim(), out targetId);
                }
                else if (target.StartsWith("qq:", StringComparison.OrdinalIgnoreCase) || target.StartsWith("user:", StringComparison.OrdinalIgnoreCase))
                {
                    long.TryParse(target.Substring(target.IndexOf(':') + 1).Trim(), out targetId);
                }
                else if (!ResolveOneBotTarget(baseUrl, cfg.OneBotToken, target, out isGroup, out targetId))
                {
                    long rawId;
                    if (long.TryParse(target, out rawId) && rawId > 10000) targetId = rawId;
                    else return new SendOutcome { Ok = false, Message = "OneBot 未匹配到「" + target + "」，请改填 group:群号 或 qq:QQ号。" };
                }

                JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
                Dictionary<string, object> payload = new Dictionary<string, object>();
                if (isGroup) payload["group_id"] = targetId;
                else payload["user_id"] = targetId;
                payload["message"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        { "type", "record" },
                        { "data", new Dictionary<string, object> { { "file", recordFile } } }
                    }
                };

                string api = baseUrl + (isGroup ? "/send_group_msg" : "/send_private_msg");
                string resp = PostOneBotJson(api, cfg.OneBotToken, ser.Serialize(payload));
                Dictionary<string, object> obj = ser.Deserialize<Dictionary<string, object>>(resp);
                if (obj != null && obj.ContainsKey("status") && string.Equals(Convert.ToString(obj["status"]), "ok", StringComparison.OrdinalIgnoreCase))
                    return new SendOutcome { Ok = true, Message = string.Format("已通过 OneBot 向 {0} {1} 发送 QQ 真语音条！", isGroup ? "QQ群" : "QQ好友", targetId) };
                return new SendOutcome { Ok = false, Message = "OneBot 返回异常：" + resp };
            }
            catch (Exception ex)
            {
                return new SendOutcome { Ok = false, Message = "OneBot 发送失败：" + ex.Message };
            }
        }

        private static bool ResolveOneBotTarget(string baseUrl, string token, string query, out bool isGroup, out long id)
        {
            isGroup = false; id = 0;
            JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            try
            {
                Dictionary<string, object> gObj = ser.Deserialize<Dictionary<string, object>>(PostOneBotJson(baseUrl + "/get_group_list", token, "{}"));
                if (gObj != null && gObj.ContainsKey("data") && gObj["data"] is System.Collections.ArrayList)
                {
                    foreach (object item in (System.Collections.ArrayList)gObj["data"])
                    {
                        Dictionary<string, object> d = item as Dictionary<string, object>;
                        if (d == null) continue;
                        string gname = d.ContainsKey("group_name") ? Convert.ToString(d["group_name"]) : "";
                        string gid = d.ContainsKey("group_id") ? Convert.ToString(d["group_id"]) : "";
                        if (string.Equals(gid, query, StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrEmpty(gname) && gname.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                        { isGroup = true; id = Convert.ToInt64(d["group_id"]); return true; }
                    }
                }
            }
            catch { }
            try
            {
                Dictionary<string, object> fObj = ser.Deserialize<Dictionary<string, object>>(PostOneBotJson(baseUrl + "/get_friend_list", token, "{}"));
                if (fObj != null && fObj.ContainsKey("data") && fObj["data"] is System.Collections.ArrayList)
                {
                    foreach (object item in (System.Collections.ArrayList)fObj["data"])
                    {
                        Dictionary<string, object> d = item as Dictionary<string, object>;
                        if (d == null) continue;
                        string nick = d.ContainsKey("nickname") ? Convert.ToString(d["nickname"]) : "";
                        string remark = d.ContainsKey("remark") ? Convert.ToString(d["remark"]) : "";
                        string uid = d.ContainsKey("user_id") ? Convert.ToString(d["user_id"]) : "";
                        if (string.Equals(uid, query, StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrEmpty(remark) && remark.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (!string.IsNullOrEmpty(nick) && nick.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                        { isGroup = false; id = Convert.ToInt64(d["user_id"]); return true; }
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool TestOneBotConnection(string baseUrl, string token, out string message)
        {
            message = "";
            string url = (baseUrl ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(url)) { message = "请先填写 OneBot HTTP 地址"; return false; }
            try
            {
                string resp = PostOneBotJson(url + "/get_login_info", token, "{}");
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> obj = ser.Deserialize<Dictionary<string, object>>(resp);
                if (obj != null && obj.ContainsKey("status") && string.Equals(Convert.ToString(obj["status"]), "ok", StringComparison.OrdinalIgnoreCase))
                {
                    Dictionary<string, object> data = obj.ContainsKey("data") ? obj["data"] as Dictionary<string, object> : null;
                    string nick = (data != null && data.ContainsKey("nickname")) ? Convert.ToString(data["nickname"]) : "";
                    string uid = (data != null && data.ContainsKey("user_id")) ? Convert.ToString(data["user_id"]) : "";
                    message = string.Format("连接成功！当前登录 QQ：{0} ({1})", nick, uid);
                    return true;
                }
                message = "连接异常：" + resp;
                return false;
            }
            catch (Exception ex) { message = "连接失败：" + ex.Message; return false; }
        }

        private static string PostOneBotJson(string url, string token, string jsonBody)
        {
            using (WebClient wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers[HttpRequestHeader.ContentType] = "application/json; charset=utf-8";
                if (!string.IsNullOrWhiteSpace(token)) wc.Headers[HttpRequestHeader.Authorization] = "Bearer " + token.Trim();
                return wc.UploadString(url, "POST", jsonBody);
            }
        }
    }
}
