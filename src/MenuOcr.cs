using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ParrotVoice
{
    public static class MenuOcr
    {
        private class OcrJob
        {
            public Bitmap Image;
            public string Result;
            public ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        private static readonly object QueueLock = new object();
        private static readonly Queue<OcrJob> Queue = new Queue<OcrJob>();
        private static readonly AutoResetEvent WakeEvent = new AutoResetEvent(false);
        private static readonly ManualResetEventSlim ReadyEvent = new ManualResetEventSlim(false);
        private static Thread _staThread;
        private static bool _started;
        private static volatile bool _available;

        // Exclusive voice-message context menu keywords across QQ 9.9+ and WeChat 3.x/4.x
        private static readonly string[] PositiveVoiceKeywords = new string[]
        {
            "语音转文字", "转文字", "转成文字", "收起文字",
            "静音播放", "听筒播放", "扬声器播放", "倍速播放",
            "倍速", "重新播放", "播放语音", "转为文字"
        };

        // Items that NEVER appear on a voice-message bubble menu
        private static readonly string[] NegativeNonVoiceKeywords = new string[]
        {
            "复制", "另存为", "添加到表情", "提取图中", "识别图中", "翻译", "搜一搜", "打开文件夹", "保存图片", "编辑图片"
        };

        private static void EnsureStarted()
        {
            if (_started) return;
            lock (QueueLock)
            {
                if (_started) return;
                _started = true;
                _staThread = new Thread(StaWorkerLoop);
                _staThread.IsBackground = true;
                _staThread.SetApartmentState(ApartmentState.STA);
                _staThread.Start();
            }
        }

        public static void WarmUpAsync()
        {
            EnsureStarted();
        }

        public static bool IsAvailable
        {
            get
            {
                EnsureStarted();
                ReadyEvent.Wait(2500);
                return _available;
            }
        }

        private static void StaWorkerLoop()
        {
            OcrEngine engine = CreateEngineOnSta();
            _available = (engine != null);
            ReadyEvent.Set();

            if (engine == null) return;

            while (true)
            {
                WakeEvent.WaitOne();
                while (true)
                {
                    OcrJob job = null;
                    lock (QueueLock)
                    {
                        if (Queue.Count > 0) job = Queue.Dequeue();
                    }
                    if (job == null) break;

                    try
                    {
                        job.Result = RecognizeOnSta(engine, job.Image);
                    }
                    catch
                    {
                        job.Result = "";
                    }
                    finally
                    {
                        if (job.Image != null) { try { job.Image.Dispose(); } catch { } }
                        job.Done.Set();
                    }
                }
            }
        }

        private static OcrEngine CreateEngineOnSta()
        {
            OcrEngine engine = null;
            try
            {
                Language zh = new Language("zh-Hans-CN");
                if (OcrEngine.IsLanguageSupported(zh))
                    engine = OcrEngine.TryCreateFromLanguage(zh);
            }
            catch { }

            if (engine == null)
            {
                try { engine = OcrEngine.TryCreateFromUserProfileLanguages(); }
                catch { }
            }
            return engine;
        }

        public static string RecognizeCompactText(Bitmap srcBitmap)
        {
            if (srcBitmap == null) return "";
            if (!IsAvailable) return "";

            OcrJob job = new OcrJob { Image = (Bitmap)srcBitmap.Clone() };
            lock (QueueLock)
            {
                Queue.Enqueue(job);
            }
            WakeEvent.Set();
            if (!job.Done.Wait(2200)) return "";
            return job.Result ?? "";
        }

        private static string RecognizeOnSta(OcrEngine engine, Bitmap srcBitmap)
        {
            Bitmap workBmp = null;
            try
            {
                if (srcBitmap.Width < 260)
                {
                    int nw = srcBitmap.Width * 2;
                    int nh = srcBitmap.Height * 2;
                    workBmp = new Bitmap(nw, nh, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(workBmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(srcBitmap, 0, 0, nw, nh);
                    }
                }
                else
                {
                    workBmp = srcBitmap;
                }

                byte[] pngBytes;
                using (MemoryStream ms = new MemoryStream())
                {
                    workBmp.Save(ms, ImageFormat.Png);
                    pngBytes = ms.ToArray();
                }

                using (InMemoryRandomAccessStream ras = new InMemoryRandomAccessStream())
                {
                    using (DataWriter dw = new DataWriter(ras.GetOutputStreamAt(0)))
                    {
                        dw.WriteBytes(pngBytes);
                        AwaitOp(dw.StoreAsync(), 1500);
                        AwaitOp(dw.FlushAsync(), 1500);
                        dw.DetachStream();
                    }
                    ras.Seek(0);

                    BitmapDecoder decoder = AwaitOp(BitmapDecoder.CreateAsync(ras), 1500);
                    if (decoder == null) return "";
                    using (SoftwareBitmap sbmp = AwaitOp(decoder.GetSoftwareBitmapAsync(), 1500))
                    {
                        if (sbmp == null) return "";
                        OcrResult res = AwaitOp(engine.RecognizeAsync(sbmp), 2000);
                        return Compact(res != null ? res.Text : "");
                    }
                }
            }
            catch
            {
                return "";
            }
            finally
            {
                if (workBmp != null && !ReferenceEquals(workBmp, srcBitmap))
                    workBmp.Dispose();
            }
        }

        private static T AwaitOp<T>(IAsyncOperation<T> op, int timeoutMs)
        {
            if (op == null) return default(T);
            if (op.Status == AsyncStatus.Started)
            {
                ManualResetEventSlim mre = new ManualResetEventSlim(false);
                op.Completed = delegate { mre.Set(); };
                if (op.Status == AsyncStatus.Started) mre.Wait(timeoutMs);
            }
            return (op.Status == AsyncStatus.Completed) ? op.GetResults() : default(T);
        }

        public static bool IsVoiceContextMenuBitmap(Bitmap menuBmp, out string matchedKeyword, out string ocrText)
        {
            matchedKeyword = null;
            ocrText = RecognizeCompactText(menuBmp);
            if (string.IsNullOrEmpty(ocrText)) return false;

            for (int i = 0; i < PositiveVoiceKeywords.Length; i++)
            {
                string kw = PositiveVoiceKeywords[i];
                if (ocrText.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (ocrText.IndexOf("图中文字", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        ocrText.IndexOf("转文字", StringComparison.OrdinalIgnoreCase) < 0 &&
                        ocrText.IndexOf("倍速", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return false;
                    }
                    matchedKeyword = kw;
                    return true;
                }
            }

            for (int i = 0; i < NegativeNonVoiceKeywords.Length; i++)
            {
                if (ocrText.IndexOf(NegativeNonVoiceKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }

            return false;
        }

        private static string Compact(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (!char.IsWhiteSpace(c)) sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
