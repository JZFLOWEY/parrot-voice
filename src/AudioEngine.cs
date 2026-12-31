using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ParrotVoice
{
    public class CaptureResult
    {
        public bool Ok;
        public bool Cancelled;
        public bool UsedProcessLoopback;
        public string Message;
        public int SampleRate;
        public float[] MonoSamples;
        public double DurationSeconds
        {
            get { return (MonoSamples != null && SampleRate > 0) ? (double)MonoSamples.Length / SampleRate : 0.0; }
        }
    }

    public struct SavedEndpointVolume
    {
        public string DeviceId;
        public bool Valid;
        public float Volume;
        public bool Muted;
    }

    public static class AudioEngine
    {
        private const int CLSCTX_ALL = 23;
        private const int eRender = 0;
        private const int eCapture = 1;
        private const int eConsole = 0;
        private const int eMultimedia = 1;
        private const int eCommunications = 2;
        private const uint DEVICE_STATE_ACTIVE = 0x00000001;

        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        private const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;
        private const uint AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
        private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

        private static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        private static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
        private static readonly Guid IID_IAudioRenderClient = new Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
        private static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");

        private static readonly object PlayLock = new object();
        private static volatile bool _stopPreviewRequested;
        private static Thread _previewThread;

        #region WASAPI & PolicyConfig COM Interop

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WAVEFORMATEXTENSIBLE
        {
            public WAVEFORMATEX Format;
            public ushort wValidBitsPerSample;
            public uint dwChannelMask;
            public Guid SubFormat;
        }

        private static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new Guid("00000003-0000-0010-8000-00aa00389b71");

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr p1, p2; }

        private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new PROPERTYKEY
        {
            fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
            pid = 14
        };

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint pcDevices);
            [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig] int GetState(out uint pdwState);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint cProps);
            [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr p);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr p);
            [PreserveSig] int GetChannelCount(out uint c);
            [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, IntPtr ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, IntPtr ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int ShareMode, uint StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
            [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
            [PreserveSig] int GetStreamLatency(out long phnsLatency);
            [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
            [PreserveSig] int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
            [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr eventHandle);
            [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
            [PreserveSig] int ReleaseBuffer(uint NumFramesRead);
            [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
        }

        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioRenderClient
        {
            [PreserveSig] int GetBuffer(uint NumFramesRequested, out IntPtr ppData);
            [PreserveSig] int ReleaseBuffer(uint NumFramesWritten, uint dwFlags);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS
        {
            public uint TargetProcessId;
            public uint ProcessLoopbackMode;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AUDIOCLIENT_ACTIVATION_PARAMS
        {
            public uint ActivationType;
            public AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS ProcessLoopbackParams;
        }

        [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IActivateAudioInterfaceAsyncOperation
        {
            [PreserveSig] int GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
        }

        [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IActivateAudioInterfaceCompletionHandler
        {
            [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
        }

        [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAgileObject { }

        private class ProcessLoopbackCompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
        {
            public ManualResetEventSlim Done = new ManualResetEventSlim(false);
            public int HResult = -1;
            public IAudioClient Client;

            public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation op)
            {
                try
                {
                    int hr;
                    object obj;
                    int r = op.GetActivateResult(out hr, out obj);
                    HResult = (r == 0) ? hr : r;
                    if (HResult == 0 && obj != null) Client = (IAudioClient)obj;
                }
                catch (Exception ex) { HResult = Marshal.GetHRForException(ex); }
                finally { Done.Set(); }
                return 0;
            }
        }

        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
        private class PolicyConfigClientCom { }

        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr ppFormat);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr ppFormat);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pmftPeriod);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr key, IntPtr pv);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr key, IntPtr pv);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
        }

        [DllImport("mmdevapi.dll", ExactSpelling = true, PreserveSig = true)]
        private static extern int ActivateAudioInterfaceAsync(
            [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
            ref Guid riid,
            IntPtr activationParams,
            IActivateAudioInterfaceCompletionHandler completionHandler,
            out IActivateAudioInterfaceAsyncOperation activationOperation);

        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pvar);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        #endregion

        public static uint FindRootSameNamePid(uint pid)
        {
            if (pid == 0) return 0;
            IntPtr snap = CreateToolhelp32Snapshot(0x00000002, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return pid;
            try
            {
                Dictionary<uint, uint> parentOf = new Dictionary<uint, uint>();
                Dictionary<uint, string> nameOf = new Dictionary<uint, string>();
                PROCESSENTRY32W pe = new PROCESSENTRY32W();
                pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                if (Process32FirstW(snap, ref pe))
                {
                    do
                    {
                        parentOf[pe.th32ProcessID] = pe.th32ParentProcessID;
                        nameOf[pe.th32ProcessID] = pe.szExeFile ?? "";
                    } while (Process32NextW(snap, ref pe));
                }

                string targetName;
                if (!nameOf.TryGetValue(pid, out targetName)) return pid;
                uint cur = pid;
                int guard = 0;
                while (guard++ < 16)
                {
                    uint p;
                    string pn;
                    if (parentOf.TryGetValue(cur, out p) && p != 0 && p != cur &&
                        nameOf.TryGetValue(p, out pn) &&
                        string.Equals(pn, targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        cur = p;
                    }
                    else break;
                }
                return cur;
            }
            finally { CloseHandle(snap); }
        }

        public static List<AudioDeviceInfo> ListDevices(bool capture)
        {
            List<AudioDeviceInfo> list = new List<AudioDeviceInfo>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection coll = null;
            IMMDevice defDev = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                string defId = "";
                if (enumerator.GetDefaultAudioEndpoint(capture ? eCapture : eRender, eConsole, out defDev) == 0 && defDev != null)
                {
                    defDev.GetId(out defId);
                }

                if (enumerator.EnumAudioEndpoints(capture ? eCapture : eRender, DEVICE_STATE_ACTIVE, out coll) == 0 && coll != null)
                {
                    uint count;
                    coll.GetCount(out count);
                    for (uint i = 0; i < count; i++)
                    {
                        IMMDevice dev = null;
                        IPropertyStore store = null;
                        try
                        {
                            if (coll.Item(i, out dev) != 0 || dev == null) continue;
                            string id;
                            dev.GetId(out id);
                            string name = id;
                            if (dev.OpenPropertyStore(0, out store) == 0 && store != null)
                            {
                                PROPERTYKEY pk = PKEY_Device_FriendlyName;
                                PROPVARIANT pv;
                                if (store.GetValue(ref pk, out pv) == 0)
                                {
                                    if (pv.vt == 31 && pv.p1 != IntPtr.Zero) name = Marshal.PtrToStringUni(pv.p1);
                                    PropVariantClear(ref pv);
                                }
                            }
                            string nl = (name ?? "").ToLowerInvariant();
                            bool isVirt = nl.Contains("vb-audio") || nl.Contains("cable input") || nl.Contains("cable output")
                                || nl.Contains("voicemeeter") || nl.Contains("virtual audio cable") || nl.Contains("vac");
                            list.Add(new AudioDeviceInfo
                            {
                                Id = id,
                                Name = name,
                                IsCapture = capture,
                                IsDefault = string.Equals(id, defId, StringComparison.OrdinalIgnoreCase),
                                IsVirtualCable = isVirt
                            });
                        }
                        finally
                        {
                            if (store != null) Marshal.ReleaseComObject(store);
                            if (dev != null) Marshal.ReleaseComObject(dev);
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (defDev != null) Marshal.ReleaseComObject(defDev);
                if (coll != null) Marshal.ReleaseComObject(coll);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
            return list;
        }

        // Only auto-select genuine virtual audio cables (VB-Cable / VoiceMeeter / VAC).
        // Realtek Stereo Mix is often a disconnected dummy pin on modern Intel SST laptops,
        // so it is only used if the user explicitly selects it in Settings.
        public static bool FindVirtualCablePair(AppConfig cfg, out AudioDeviceInfo renderDev, out AudioDeviceInfo captureDev)
        {
            renderDev = null;
            captureDev = null;
            List<AudioDeviceInfo> renders = ListDevices(false);
            List<AudioDeviceInfo> captures = ListDevices(true);

            if (cfg != null && !string.IsNullOrWhiteSpace(cfg.VirtualRenderDeviceName))
            {
                foreach (AudioDeviceInfo d in renders)
                    if (string.Equals(d.Name, cfg.VirtualRenderDeviceName, StringComparison.OrdinalIgnoreCase)) { renderDev = d; break; }
            }
            if (cfg != null && !string.IsNullOrWhiteSpace(cfg.VirtualCaptureDeviceName))
            {
                foreach (AudioDeviceInfo d in captures)
                    if (string.Equals(d.Name, cfg.VirtualCaptureDeviceName, StringComparison.OrdinalIgnoreCase)) { captureDev = d; break; }
            }
            if (renderDev != null && captureDev != null) return true;

            // Auto-detect VB-Cable (CABLE Input -> CABLE Output)
            foreach (AudioDeviceInfo d in renders)
            {
                string n = d.Name.ToLowerInvariant();
                if (n.Contains("cable input") || (n.Contains("vb-audio") && n.Contains("input")))
                {
                    renderDev = d; break;
                }
            }
            foreach (AudioDeviceInfo d in captures)
            {
                string n = d.Name.ToLowerInvariant();
                if (n.Contains("cable output") || (n.Contains("vb-audio") && n.Contains("output")))
                {
                    captureDev = d; break;
                }
            }
            if (renderDev != null && captureDev != null) return true;

            // Auto-detect VoiceMeeter Virtual Input/Output
            foreach (AudioDeviceInfo d in renders)
                if (d.Name.ToLowerInvariant().Contains("voicemeeter input")) { renderDev = d; break; }
            foreach (AudioDeviceInfo d in captures)
                if (d.Name.ToLowerInvariant().Contains("voicemeeter out")) { captureDev = d; break; }
            if (renderDev != null && captureDev != null) return true;

            // Auto-detect Virtual Audio Cable (Line 1)
            foreach (AudioDeviceInfo d in renders)
                if (d.Name.ToLowerInvariant().Contains("virtual audio cable")) { renderDev = d; break; }
            foreach (AudioDeviceInfo d in captures)
                if (d.Name.ToLowerInvariant().Contains("virtual audio cable")) { captureDev = d; break; }

            return renderDev != null && captureDev != null;
        }

        public static SavedEndpointVolume EnsureEndpointAudibleAndSave(string deviceId, float minVolume)
        {
            SavedEndpointVolume saved = new SavedEndpointVolume { DeviceId = deviceId };
            if (string.IsNullOrEmpty(deviceId)) return saved;
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (en.GetDevice(deviceId, out dev) != 0 || dev == null) return saved;
                Guid iid = IID_IAudioEndpointVolume;
                object o;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) != 0 || o == null) return saved;
                vol = (IAudioEndpointVolume)o;
                float curVol; bool curMute;
                if (vol.GetMasterVolumeLevelScalar(out curVol) == 0 && vol.GetMute(out curMute) == 0)
                {
                    saved.Valid = true;
                    saved.Volume = curVol;
                    saved.Muted = curMute;
                    if (curMute) vol.SetMute(false, IntPtr.Zero);
                    if (curVol < minVolume) vol.SetMasterVolumeLevelScalar(minVolume, IntPtr.Zero);
                }
            }
            catch { }
            finally
            {
                if (vol != null) { try { Marshal.ReleaseComObject(vol); } catch { } }
                if (dev != null) { try { Marshal.ReleaseComObject(dev); } catch { } }
                if (en != null) { try { Marshal.ReleaseComObject(en); } catch { } }
            }
            return saved;
        }

        public static void RestoreEndpointVolume(SavedEndpointVolume saved)
        {
            if (!saved.Valid || string.IsNullOrEmpty(saved.DeviceId)) return;
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (en.GetDevice(saved.DeviceId, out dev) != 0 || dev == null) return;
                Guid iid = IID_IAudioEndpointVolume;
                object o;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) != 0 || o == null) return;
                vol = (IAudioEndpointVolume)o;
                vol.SetMasterVolumeLevelScalar(saved.Volume, IntPtr.Zero);
                vol.SetMute(saved.Muted, IntPtr.Zero);
            }
            catch { }
            finally
            {
                if (vol != null) { try { Marshal.ReleaseComObject(vol); } catch { } }
                if (dev != null) { try { Marshal.ReleaseComObject(dev); } catch { } }
                if (en != null) { try { Marshal.ReleaseComObject(en); } catch { } }
            }
        }

        public static bool TestVirtualCableLoopback(string renderDeviceId, string captureDeviceId, out float recordedPeak)
        {
            recordedPeak = 0f;
            if (string.IsNullOrEmpty(renderDeviceId) || string.IsNullOrEmpty(captureDeviceId)) return false;

            SavedEndpointVolume sr = EnsureEndpointAudibleAndSave(renderDeviceId, 0.85f);
            SavedEndpointVolume sc = EnsureEndpointAudibleAndSave(captureDeviceId, 0.90f);
            float localPeak = 0f;
            try
            {
                Thread recThread = new Thread(delegate()
                {
                    IMMDeviceEnumerator en = null;
                    IMMDevice cd = null;
                    IAudioClient ac = null;
                    IAudioCaptureClient cap = null;
                    IntPtr fp = IntPtr.Zero;
                    try
                    {
                        en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                        if (en.GetDevice(captureDeviceId, out cd) != 0 || cd == null) return;
                        Guid acIid = IID_IAudioClient;
                        object o;
                        if (cd.Activate(ref acIid, CLSCTX_ALL, IntPtr.Zero, out o) != 0 || o == null) return;
                        ac = (IAudioClient)o;
                        if (ac.GetMixFormat(out fp) != 0 || fp == IntPtr.Zero) return;
                        WAVEFORMATEX wfx = (WAVEFORMATEX)Marshal.PtrToStructure(fp, typeof(WAVEFORMATEX));
                        if (ac.Initialize(AUDCLNT_SHAREMODE_SHARED, 0, 10000000, 0, fp, IntPtr.Zero) != 0) return;
                        Guid capIid = IID_IAudioCaptureClient;
                        object co;
                        if (ac.GetService(ref capIid, out co) != 0 || co == null) return;
                        cap = (IAudioCaptureClient)co;
                        ac.Start();
                        DateTime end = DateTime.UtcNow.AddMilliseconds(650);
                        while (DateTime.UtcNow < end)
                        {
                            uint nf;
                            cap.GetNextPacketSize(out nf);
                            while (nf > 0)
                            {
                                IntPtr dp; uint cnt, flg; ulong p1, p2;
                                if (cap.GetBuffer(out dp, out cnt, out flg, out p1, out p2) != 0) break;
                                int bytes = (int)(cnt * wfx.nBlockAlign);
                                byte[] buf = new byte[bytes];
                                Marshal.Copy(dp, buf, 0, bytes);
                                if (wfx.wBitsPerSample == 32)
                                {
                                    for (int i = 0; i + 3 < bytes; i += 4)
                                    {
                                        float v = Math.Abs(BitConverter.ToSingle(buf, i));
                                        if (v > localPeak && v <= 2f) localPeak = v;
                                    }
                                }
                                else if (wfx.wBitsPerSample == 16)
                                {
                                    for (int i = 0; i + 1 < bytes; i += 2)
                                    {
                                        float v = Math.Abs(BitConverter.ToInt16(buf, i) / 32768f);
                                        if (v > localPeak) localPeak = v;
                                    }
                                }
                                cap.ReleaseBuffer(cnt);
                                cap.GetNextPacketSize(out nf);
                            }
                            Thread.Sleep(15);
                        }
                        ac.Stop();
                    }
                    catch { }
                    finally
                    {
                        if (fp != IntPtr.Zero) Marshal.FreeCoTaskMem(fp);
                        if (cap != null) { try { Marshal.ReleaseComObject(cap); } catch { } }
                        if (ac != null) { try { Marshal.ReleaseComObject(ac); } catch { } }
                        if (cd != null) { try { Marshal.ReleaseComObject(cd); } catch { } }
                        if (en != null) { try { Marshal.ReleaseComObject(en); } catch { } }
                    }
                });
                recThread.IsBackground = true;
                recThread.SetApartmentState(ApartmentState.MTA);
                recThread.Start();

                Thread.Sleep(100);
                float[] tone = new float[14400]; // 0.3s 440Hz test tone
                for (int i = 0; i < tone.Length; i++) tone[i] = (float)(0.45 * Math.Sin(2 * Math.PI * 440 * i / 48000.0));
                PlayMonoToDevice(tone, 48000, renderDeviceId, null);
                recThread.Join(1200);
                recordedPeak = localPeak;
                return recordedPeak >= 0.05f;
            }
            finally
            {
                RestoreEndpointVolume(sr);
                RestoreEndpointVolume(sc);
            }
        }

        public static string GetDefaultDeviceId(bool capture)
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice dev = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (enumerator.GetDefaultAudioEndpoint(capture ? eCapture : eRender, eConsole, out dev) == 0 && dev != null)
                {
                    string id;
                    dev.GetId(out id);
                    return id;
                }
            }
            catch { }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
            return null;
        }

        public static bool SetDefaultEndpoint(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return false;
            IPolicyConfig pc = null;
            try
            {
                pc = (IPolicyConfig)new PolicyConfigClientCom();
                int r1 = pc.SetDefaultEndpoint(deviceId, eConsole);
                int r2 = pc.SetDefaultEndpoint(deviceId, eMultimedia);
                int r3 = pc.SetDefaultEndpoint(deviceId, eCommunications);
                return (r1 == 0 || r2 == 0 || r3 == 0);
            }
            catch { return false; }
            finally { if (pc != null) Marshal.ReleaseComObject(pc); }
        }

        // Restores Windows default speaker & microphone to genuine physical audio devices
        // (helpful if VB-Cable installation switched system defaults to CABLE Input / Output).
        public static bool RestoreNonVirtualDefaultDevices(out string message)
        {
            message = "";
            List<AudioDeviceInfo> renders = ListDevices(false);
            List<AudioDeviceInfo> captures = ListDevices(true);

            AudioDeviceInfo realRender = PickBestPhysicalDevice(renders);
            AudioDeviceInfo realCapture = PickBestPhysicalDevice(captures);

            List<string> restored = new List<string>();
            if (realRender != null && !realRender.IsDefault)
            {
                if (SetDefaultEndpoint(realRender.Id)) restored.Add("扬声器→" + realRender.Name);
            }
            if (realCapture != null && !realCapture.IsDefault)
            {
                if (SetDefaultEndpoint(realCapture.Id)) restored.Add("麦克风→" + realCapture.Name);
            }

            if (restored.Count > 0)
            {
                message = "已恢复默认设备：" + string.Join("；", restored.ToArray());
                return true;
            }
            if (realRender != null || realCapture != null)
            {
                message = "当前默认扬声器和麦克风均已是物理设备（未被虚拟声卡占用）。";
                return true;
            }
            message = "未找到可用的物理音频设备，请在 Windows 声音设置中手动确认。";
            return false;
        }

        private static AudioDeviceInfo PickBestPhysicalDevice(List<AudioDeviceInfo> devices)
        {
            AudioDeviceInfo fallback = null;
            foreach (AudioDeviceInfo d in devices)
            {
                string nl = (d.Name ?? "").ToLowerInvariant();
                bool isVirtOrMix = d.IsVirtualCable || nl.Contains("stereo mix") || nl.Contains("立体声混音");
                if (isVirtOrMix) continue;
                if (d.IsDefault) return d;
                if (fallback == null) fallback = d;
            }
            return fallback;
        }

        private static bool TryCreateProcessLoopbackClient(uint targetPid, out IAudioClient client, out WAVEFORMATEX fmt)
        {
            client = null;
            fmt = new WAVEFORMATEX
            {
                wFormatTag = 3,
                nChannels = 2,
                nSamplesPerSec = 48000,
                wBitsPerSample = 32,
                nBlockAlign = 8,
                nAvgBytesPerSec = 48000 * 8,
                cbSize = 0
            };

            if (targetPid == 0) return false;
            uint rootPid = FindRootSameNamePid(targetPid);

            IntPtr blobPtr = IntPtr.Zero;
            IntPtr pvPtr = IntPtr.Zero;
            try
            {
                AUDIOCLIENT_ACTIVATION_PARAMS actParams = new AUDIOCLIENT_ACTIVATION_PARAMS
                {
                    ActivationType = 1,
                    ProcessLoopbackParams = new AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS
                    {
                        TargetProcessId = rootPid,
                        ProcessLoopbackMode = 0
                    }
                };

                int blobSize = Marshal.SizeOf(typeof(AUDIOCLIENT_ACTIVATION_PARAMS));
                blobPtr = Marshal.AllocHGlobal(blobSize);
                Marshal.StructureToPtr(actParams, blobPtr, false);

                PROPVARIANT pv = new PROPVARIANT { vt = 65, p1 = (IntPtr)blobSize, p2 = blobPtr };
                pvPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(PROPVARIANT)));
                Marshal.StructureToPtr(pv, pvPtr, false);

                Guid iid = IID_IAudioClient;
                ProcessLoopbackCompletionHandler handler = new ProcessLoopbackCompletionHandler();
                IActivateAudioInterfaceAsyncOperation op;
                int hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, pvPtr, handler, out op);
                if (hr != 0) return false;

                if (!handler.Done.Wait(2500)) return false;
                if (handler.HResult != 0 || handler.Client == null) return false;

                IntPtr fmtPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WAVEFORMATEX)));
                try
                {
                    Marshal.StructureToPtr(fmt, fmtPtr, false);
                    int initHr = handler.Client.Initialize(
                        AUDCLNT_SHAREMODE_SHARED,
                        AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,
                        10000000,
                        0,
                        fmtPtr,
                        IntPtr.Zero);
                    if (initHr != 0)
                    {
                        Marshal.ReleaseComObject(handler.Client);
                        return false;
                    }
                }
                finally { Marshal.FreeHGlobal(fmtPtr); }

                client = handler.Client;
                return true;
            }
            catch { return false; }
            finally
            {
                if (pvPtr != IntPtr.Zero) Marshal.FreeHGlobal(pvPtr);
                if (blobPtr != IntPtr.Zero) Marshal.FreeHGlobal(blobPtr);
            }
        }

        private static bool TryCreateSystemLoopbackClient(out IAudioClient client, out int sampleRate, out int channels, out bool isFloat, out int bitsPerSample)
        {
            client = null;
            sampleRate = 48000;
            channels = 2;
            isFloat = true;
            bitsPerSample = 32;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice dev = null;
            IntPtr fmtPtr = IntPtr.Zero;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (enumerator.GetDefaultAudioEndpoint(eRender, eConsole, out dev) != 0 || dev == null)
                    return false;

                Guid iid = IID_IAudioClient;
                object obj;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out obj) != 0 || obj == null)
                    return false;

                client = (IAudioClient)obj;
                if (client.GetMixFormat(out fmtPtr) != 0 || fmtPtr == IntPtr.Zero)
                    return false;

                WAVEFORMATEX wfx = (WAVEFORMATEX)Marshal.PtrToStructure(fmtPtr, typeof(WAVEFORMATEX));
                sampleRate = (int)wfx.nSamplesPerSec;
                channels = wfx.nChannels;
                bitsPerSample = wfx.wBitsPerSample;

                if (wfx.wFormatTag == 3) isFloat = true;
                else if (wfx.wFormatTag == 1) isFloat = false;
                else if (wfx.wFormatTag == 0xFFFE)
                {
                    WAVEFORMATEXTENSIBLE wfxe = (WAVEFORMATEXTENSIBLE)Marshal.PtrToStructure(fmtPtr, typeof(WAVEFORMATEXTENSIBLE));
                    isFloat = (wfxe.SubFormat == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
                }

                int hr = client.Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK, 10000000, 0, fmtPtr, IntPtr.Zero);
                if (hr != 0)
                {
                    Marshal.ReleaseComObject(client);
                    client = null;
                    return false;
                }
                return true;
            }
            catch
            {
                if (client != null) { try { Marshal.ReleaseComObject(client); } catch { } client = null; }
                return false;
            }
            finally
            {
                if (fmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fmtPtr);
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        public static CaptureResult CaptureLoopbackVoice(
            uint targetPid,
            bool useProcessLoopback,
            double silenceStopSec,
            double maxDurationSec,
            double waitStartTimeoutSec,
            int durationHintSec,
            Action onReadyToPlay,
            Func<bool> shouldStopEarly,
            Func<bool> shouldCancel,
            Action<float, double, bool> onProgress)
        {
            CaptureResult result = new CaptureResult();
            IAudioClient client = null;
            IAudioCaptureClient capClient = null;

            int sampleRate = 48000;
            int channels = 2;
            bool isFloat = true;
            int bitsPerSample = 32;
            bool usedProc = false;

            try
            {
                WAVEFORMATEX procFmt;
                if (useProcessLoopback && targetPid != 0 && TryCreateProcessLoopbackClient(targetPid, out client, out procFmt))
                {
                    usedProc = true;
                    sampleRate = (int)procFmt.nSamplesPerSec;
                    channels = procFmt.nChannels;
                    isFloat = true;
                    bitsPerSample = 32;
                }
                else
                {
                    if (!TryCreateSystemLoopbackClient(out client, out sampleRate, out channels, out isFloat, out bitsPerSample))
                    {
                        result.Message = "无法初始化 WASAPI 系统环回采集，请确认有可用的扬声器/耳机输出设备。";
                        return result;
                    }
                }
                result.UsedProcessLoopback = usedProc;

                Guid capIid = IID_IAudioCaptureClient;
                object capObj;
                if (client.GetService(ref capIid, out capObj) != 0 || capObj == null)
                {
                    result.Message = "无法获取 WASAPI IAudioCaptureClient 服务。";
                    return result;
                }
                capClient = (IAudioCaptureClient)capObj;

                if (client.Start() != 0)
                {
                    result.Message = "启动音频采集失败。";
                    return result;
                }

                if (onReadyToPlay != null) onReadyToPlay();

                List<float> mono = new List<float>(sampleRate * 8);
                Stopwatch totalSw = Stopwatch.StartNew();
                Stopwatch voiceSw = new Stopwatch();
                Stopwatch silenceSw = new Stopwatch();

                bool speechStarted = false;
                // Sensitive thresholds so even soft voice messages are captured cleanly
                const float onsetThreshold = 0.0022f;
                const float silenceThreshold = 0.0014f;
                int bytesPerSample = bitsPerSample / 8;
                int frameBytes = channels * bytesPerSample;

                // If UIA gave us the exact voice duration (e.g. 5"), don't cut off early on mid-sentence pauses
                double minHoldBeforeSilenceStop = (durationHintSec >= 2) ? Math.Max(0.9, durationHintSec - 0.6) : 0.65;

                while (true)
                {
                    if (shouldCancel != null && shouldCancel())
                    {
                        result.Cancelled = true;
                        result.Message = "已取消采集";
                        return result;
                    }

                    uint packetFrames = 0;
                    capClient.GetNextPacketSize(out packetFrames);

                    float chunkPeak = 0f;
                    bool gotAudio = false;

                    while (packetFrames > 0)
                    {
                        IntPtr dataPtr;
                        uint numFrames, flags;
                        ulong devPos, qpcPos;
                        int hr = capClient.GetBuffer(out dataPtr, out numFrames, out flags, out devPos, out qpcPos);
                        if (hr != 0) break;

                        try
                        {
                            if (numFrames > 0)
                            {
                                gotAudio = true;
                                bool isSilentFlag = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                                if (isSilentFlag)
                                {
                                    if (speechStarted)
                                    {
                                        for (uint f = 0; f < numFrames; f++) mono.Add(0f);
                                    }
                                }
                                else
                                {
                                    int byteCount = (int)(numFrames * frameBytes);
                                    byte[] raw = new byte[byteCount];
                                    Marshal.Copy(dataPtr, raw, 0, byteCount);

                                    double sumSq = 0.0;
                                    float[] frameMono = new float[numFrames];

                                    for (int f = 0; f < numFrames; f++)
                                    {
                                        float acc = 0f;
                                        int baseOff = f * frameBytes;
                                        for (int ch = 0; ch < channels; ch++)
                                        {
                                            int off = baseOff + ch * bytesPerSample;
                                            float s = 0f;
                                            if (isFloat && bitsPerSample == 32) s = BitConverter.ToSingle(raw, off);
                                            else if (!isFloat && bitsPerSample == 16) s = BitConverter.ToInt16(raw, off) / 32768f;
                                            else if (!isFloat && bitsPerSample == 32) s = BitConverter.ToInt32(raw, off) / 2147483648f;
                                            acc += s;
                                        }
                                        float m = acc / Math.Max(1, channels);
                                        frameMono[f] = m;
                                        float am = Math.Abs(m);
                                        if (am > chunkPeak) chunkPeak = am;
                                        sumSq += m * m;
                                    }

                                    float rms = (float)Math.Sqrt(sumSq / Math.Max(1, (int)numFrames));
                                    if (!speechStarted)
                                    {
                                        if (rms >= onsetThreshold || chunkPeak >= onsetThreshold * 2.5f)
                                        {
                                            speechStarted = true;
                                            voiceSw.Start();
                                            silenceSw.Reset();
                                            mono.AddRange(frameMono);
                                        }
                                    }
                                    else
                                    {
                                        mono.AddRange(frameMono);
                                        if (rms >= silenceThreshold || chunkPeak >= silenceThreshold * 2.5f)
                                        {
                                            silenceSw.Reset();
                                        }
                                        else if (!silenceSw.IsRunning)
                                        {
                                            silenceSw.Start();
                                        }
                                    }
                                }
                            }
                        }
                        finally { capClient.ReleaseBuffer(numFrames); }

                        capClient.GetNextPacketSize(out packetFrames);
                    }

                    if (!gotAudio && speechStarted)
                    {
                        if (!silenceSw.IsRunning) silenceSw.Start();
                    }

                    double elapsed = speechStarted ? voiceSw.Elapsed.TotalSeconds : totalSw.Elapsed.TotalSeconds;
                    if (onProgress != null) onProgress(chunkPeak, elapsed, speechStarted);

                    if (shouldStopEarly != null && shouldStopEarly())
                    {
                        if (mono.Count > sampleRate / 6) break;
                    }

                    if (!speechStarted && totalSw.Elapsed.TotalSeconds >= waitStartTimeoutSec)
                    {
                        result.Message = "未检测到语音播放声音（请确认点击了语音气泡本身，且该语音条有声音未静音）。";
                        return result;
                    }

                    if (speechStarted)
                    {
                        if (voiceSw.Elapsed.TotalSeconds >= maxDurationSec) break;
                        if (silenceSw.IsRunning &&
                            silenceSw.Elapsed.TotalSeconds >= silenceStopSec &&
                            voiceSw.Elapsed.TotalSeconds >= minHoldBeforeSilenceStop)
                        {
                            break;
                        }
                    }

                    Thread.Sleep(15);
                }

                client.Stop();

                float[] trimmed = VoiceDsp.TrimSilence(mono.ToArray(), sampleRate, 0.0015f, 0.08);
                if (trimmed.Length < sampleRate / 10)
                {
                    result.Message = "采集到的有效语音过短或接近静音，请重试。";
                    return result;
                }

                result.Ok = true;
                result.SampleRate = sampleRate;
                result.MonoSamples = trimmed;
                result.Message = usedProc ? "已通过进程内录无损采集" : "已通过系统环回采集";
                return result;
            }
            catch (Exception ex)
            {
                result.Message = "音频采集异常：" + ex.Message;
                return result;
            }
            finally
            {
                if (client != null) { try { client.Stop(); } catch { } }
                if (capClient != null) { try { Marshal.ReleaseComObject(capClient); } catch { } }
                if (client != null) { try { Marshal.ReleaseComObject(client); } catch { } }
            }
        }

        public static void StopPreview()
        {
            _stopPreviewRequested = true;
            Thread t;
            lock (PlayLock) { t = _previewThread; }
            if (t != null && t.IsAlive) { try { t.Join(350); } catch { } }
        }

        public static void PlayPreviewAsync(float[] monoSamples, int sampleRate, Action onFinished)
        {
            StopPreview();
            _stopPreviewRequested = false;
            Thread t = new Thread(delegate()
            {
                try { PlayMonoToDevice(monoSamples, sampleRate, null, delegate() { return _stopPreviewRequested; }); }
                finally { if (onFinished != null) onFinished(); }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            lock (PlayLock) { _previewThread = t; }
            t.Start();
        }

        public static bool PlayMonoToDevice(float[] monoSamples, int sampleRate, string renderDeviceId, Func<bool> shouldStop)
        {
            if (monoSamples == null || monoSamples.Length == 0) return false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice dev = null;
            IAudioClient client = null;
            IAudioRenderClient render = null;
            IntPtr fmtPtr = IntPtr.Zero;

            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                int hr = string.IsNullOrEmpty(renderDeviceId)
                    ? enumerator.GetDefaultAudioEndpoint(eRender, eConsole, out dev)
                    : enumerator.GetDevice(renderDeviceId, out dev);
                if (hr != 0 || dev == null) return false;

                Guid iid = IID_IAudioClient;
                object obj;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out obj) != 0 || obj == null) return false;
                client = (IAudioClient)obj;

                if (client.GetMixFormat(out fmtPtr) != 0 || fmtPtr == IntPtr.Zero) return false;
                WAVEFORMATEX wfx = (WAVEFORMATEX)Marshal.PtrToStructure(fmtPtr, typeof(WAVEFORMATEX));
                int devRate = (int)wfx.nSamplesPerSec;
                int devChannels = wfx.nChannels;
                int devBits = wfx.wBitsPerSample;
                bool devFloat = (wfx.wFormatTag == 3);
                if (wfx.wFormatTag == 0xFFFE)
                {
                    WAVEFORMATEXTENSIBLE wfxe = (WAVEFORMATEXTENSIBLE)Marshal.PtrToStructure(fmtPtr, typeof(WAVEFORMATEXTENSIBLE));
                    devFloat = (wfxe.SubFormat == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
                }

                float[] playBuf = monoSamples;
                if (devRate != sampleRate)
                {
                    double ratio = (double)sampleRate / devRate;
                    int outLen = Math.Max(1, (int)Math.Round(monoSamples.Length / ratio));
                    playBuf = new float[outLen];
                    for (int i = 0; i < outLen; i++)
                    {
                        double p = i * ratio;
                        int idx = (int)p;
                        double frac = p - idx;
                        float a = monoSamples[Math.Min(idx, monoSamples.Length - 1)];
                        float b = monoSamples[Math.Min(idx + 1, monoSamples.Length - 1)];
                        playBuf[i] = (float)(a + (b - a) * frac);
                    }
                }

                if (client.Initialize(AUDCLNT_SHAREMODE_SHARED, 0, 10000000, 0, fmtPtr, IntPtr.Zero) != 0)
                    return false;

                uint bufferFrameCount;
                client.GetBufferSize(out bufferFrameCount);

                Guid rendIid = IID_IAudioRenderClient;
                object rendObj;
                if (client.GetService(ref rendIid, out rendObj) != 0 || rendObj == null) return false;
                render = (IAudioRenderClient)rendObj;

                int pos = 0;
                int bytesPerSample = devBits / 8;
                int frameBytes = devChannels * bytesPerSample;

                client.Start();

                while (pos < playBuf.Length)
                {
                    if (shouldStop != null && shouldStop()) break;
                    uint padding;
                    client.GetCurrentPadding(out padding);
                    uint avail = bufferFrameCount - padding;
                    if (avail == 0) { Thread.Sleep(10); continue; }

                    uint toWrite = (uint)Math.Min((int)avail, playBuf.Length - pos);
                    IntPtr dataPtr;
                    if (render.GetBuffer(toWrite, out dataPtr) != 0) break;

                    byte[] raw = new byte[toWrite * frameBytes];
                    for (int f = 0; f < toWrite; f++)
                    {
                        float s = playBuf[pos + f];
                        if (s > 1f) s = 1f;
                        else if (s < -1f) s = -1f;

                        int baseOff = f * frameBytes;
                        for (int ch = 0; ch < devChannels; ch++)
                        {
                            int off = baseOff + ch * bytesPerSample;
                            if (devFloat && devBits == 32)
                            {
                                byte[] fb = BitConverter.GetBytes(s);
                                raw[off] = fb[0]; raw[off + 1] = fb[1]; raw[off + 2] = fb[2]; raw[off + 3] = fb[3];
                            }
                            else if (!devFloat && devBits == 16)
                            {
                                short iv = (short)Math.Round(s * 32767f);
                                raw[off] = (byte)(iv & 0xFF);
                                raw[off + 1] = (byte)((iv >> 8) & 0xFF);
                            }
                        }
                    }

                    Marshal.Copy(raw, 0, dataPtr, raw.Length);
                    render.ReleaseBuffer(toWrite, 0);
                    pos += (int)toWrite;
                    Thread.Sleep(8);
                }

                if (shouldStop == null || !shouldStop())
                {
                    Stopwatch drainSw = Stopwatch.StartNew();
                    while (drainSw.ElapsedMilliseconds < 1500)
                    {
                        if (shouldStop != null && shouldStop()) break;
                        uint pad;
                        client.GetCurrentPadding(out pad);
                        if (pad == 0) break;
                        Thread.Sleep(15);
                    }
                }

                client.Stop();
                return true;
            }
            catch { return false; }
            finally
            {
                if (fmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fmtPtr);
                if (render != null) { try { Marshal.ReleaseComObject(render); } catch { } }
                if (client != null) { try { Marshal.ReleaseComObject(client); } catch { } }
                if (dev != null) { try { Marshal.ReleaseComObject(dev); } catch { } }
                if (enumerator != null) { try { Marshal.ReleaseComObject(enumerator); } catch { } }
            }
        }

        public static string SaveWavFile(float[] monoSamples, int sampleRate, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            int numSamples = monoSamples.Length;
            int dataBytes = numSamples * 2;

            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)1);
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);

                for (int i = 0; i < numSamples; i++)
                {
                    float v = monoSamples[i];
                    if (v > 1f) v = 1f;
                    else if (v < -1f) v = -1f;
                    bw.Write((short)Math.Round(v * 32767f));
                }
            }
            return path;
        }

        private static string _cachedFfmpegPath;
        private static bool _ffmpegChecked;

        public static string FindFfmpegExe()
        {
            if (_ffmpegChecked) return _cachedFfmpegPath;
            _ffmpegChecked = true;
            try
            {
                string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string dir in envPath.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    string p = Path.Combine(dir.Trim(), "ffmpeg.exe");
                    if (File.Exists(p)) { _cachedFfmpegPath = p; return p; }
                }
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string pyRoot = Path.Combine(localApp, "Programs", "Python");
                if (Directory.Exists(pyRoot))
                {
                    foreach (string pyDir in Directory.GetDirectories(pyRoot, "Python*"))
                    {
                        string binDir = Path.Combine(pyDir, "Lib", "site-packages", "imageio_ffmpeg", "binaries");
                        if (Directory.Exists(binDir))
                        {
                            string[] exes = Directory.GetFiles(binDir, "ffmpeg*.exe");
                            if (exes.Length > 0) { _cachedFfmpegPath = exes[0]; return exes[0]; }
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        public static string SaveAudioFile(float[] monoSamples, int sampleRate, string basePathNoExt, bool preferMp3)
        {
            string wavPath = basePathNoExt + ".wav";
            SaveWavFile(monoSamples, sampleRate, wavPath);

            if (preferMp3)
            {
                string ff = FindFfmpegExe();
                if (!string.IsNullOrEmpty(ff))
                {
                    string mp3Path = basePathNoExt + ".mp3";
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = ff,
                            Arguments = string.Format("-y -i \"{0}\" -codec:a libmp3lame -b:a 128k \"{1}\"", wavPath, mp3Path),
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardError = true,
                            RedirectStandardOutput = true
                        };
                        using (Process p = Process.Start(psi))
                        {
                            p.WaitForExit(8000);
                            if (p.ExitCode == 0 && File.Exists(mp3Path) && new FileInfo(mp3Path).Length > 100)
                            {
                                try { File.Delete(wavPath); } catch { }
                                return mp3Path;
                            }
                        }
                    }
                    catch { }
                }
            }
            return wavPath;
        }
    }
}
