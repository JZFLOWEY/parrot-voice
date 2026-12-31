using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ParrotVoice
{
    public class CaptureHudForm : Form
    {
        private readonly float[] _bars = new float[16];
        private int _barCursor;
        private string _statusText = "正在等待语音条播放...";
        private double _elapsedSec;
        private bool _speechStarted;
        private bool _isDark;
        private Color _accent;

        private readonly Button _btnDone;
        private readonly Button _btnCancel;

        public volatile bool StopEarlyRequested;
        public volatile bool CancelRequested;

        public CaptureHudForm(CapturedContext ctx)
        {
            _isDark = (ctx != null && ctx.IsDarkTheme);
            _accent = (ctx != null && ctx.Client == ClientKind.WeChat)
                ? Color.FromArgb(7, 193, 96)
                : Color.FromArgb(0, 153, 255);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(370, 74);
            Font = new Font("Microsoft YaHei UI", 9f);

            // Position neatly near the clicked voice bubble without covering it
            Point pt = ctx != null ? ctx.ClickPoint : Cursor.Position;
            Screen scr = Screen.FromPoint(pt);
            Rectangle wa = scr.WorkingArea;
            int x = Math.Max(wa.Left + 12, Math.Min(wa.Right - Width - 12, pt.X - Width / 2));
            int y = pt.Y - Height - 32;
            if (y < wa.Top + 12) y = pt.Y + 34;
            Location = new Point(x, y);

            using (GraphicsPath gp = GluedMenuForm.CreateRoundedRect(new Rectangle(0, 0, Width, Height), 14))
            {
                Region = new Region(gp);
            }

            _btnDone = new Button
            {
                Text = "完成",
                Size = new Size(56, 28),
                Location = new Point(Width - 126, 23),
                FlatStyle = FlatStyle.Flat,
                BackColor = _accent,
                ForeColor = Color.White,
                Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold)
            };
            _btnDone.FlatAppearance.BorderSize = 0;
            _btnDone.Click += delegate { StopEarlyRequested = true; };

            _btnCancel = new Button
            {
                Text = "取消",
                Size = new Size(52, 28),
                Location = new Point(Width - 64, 23),
                FlatStyle = FlatStyle.Flat,
                BackColor = _isDark ? Color.FromArgb(62, 66, 74) : Color.FromArgb(236, 239, 244),
                ForeColor = _isDark ? Color.FromArgb(228, 232, 238) : Color.FromArgb(60, 66, 74),
                Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            _btnCancel.FlatAppearance.BorderSize = 0;
            _btnCancel.Click += delegate { CancelRequested = true; };

            Controls.Add(_btnDone);
            Controls.Add(_btnCancel);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        public void UpdateProgress(float peak, double elapsed, bool speechStarted)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    _elapsedSec = elapsed;
                    _speechStarted = speechStarted;
                    _bars[_barCursor] = Math.Min(1f, peak * 3.8f);
                    _barCursor = (_barCursor + 1) % _bars.Length;
                    _statusText = speechStarted
                        ? string.Format("正在采集语音  {0:F1}s", elapsed)
                        : string.Format("等待语音播放  {0:F1}s...", elapsed);
                    Invalidate();
                });
            }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = _isDark ? Color.FromArgb(34, 37, 42) : Color.FromArgb(255, 255, 255);
            Color border = _isDark ? Color.FromArgb(68, 72, 82) : Color.FromArgb(218, 224, 232);
            Color fg = _isDark ? Color.FromArgb(242, 244, 248) : Color.FromArgb(28, 32, 38);
            Color sub = _isDark ? Color.FromArgb(156, 164, 178) : Color.FromArgb(110, 120, 134);

            using (GraphicsPath gp = GluedMenuForm.CreateRoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), 14))
            using (SolidBrush br = new SolidBrush(bg))
            using (Pen pen = new Pen(border, 1.2f))
            {
                g.FillPath(br, gp);
                g.DrawPath(pen, gp);
            }

            GluedMenuForm.DrawParrotIcon(g, new Rectangle(14, 16, 26, 26), _accent);

            using (SolidBrush tb = new SolidBrush(fg))
            using (Font fBold = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold))
            {
                g.DrawString(_statusText, fBold, tb, 48f, 13f);
            }

            // Live equalizer bars
            int barBaseX = 48;
            int barBottomY = 58;
            int maxBarH = 18;
            for (int i = 0; i < _bars.Length; i++)
            {
                int idx = (_barCursor + i) % _bars.Length;
                float val = _speechStarted ? Math.Max(0.14f, _bars[idx]) : 0.12f;
                int bh = Math.Max(3, (int)(val * maxBarH));
                int bx = barBaseX + i * 11;
                using (SolidBrush bb = new SolidBrush(_speechStarted ? _accent : sub))
                {
                    g.FillRectangle(bb, bx, barBottomY - bh, 6, bh);
                }
            }
        }
    }
}
