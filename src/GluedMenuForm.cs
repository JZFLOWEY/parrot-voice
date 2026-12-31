using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ParrotVoice
{
    public class GluedMenuForm : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int CS_DROPSHADOW = 0x00020000;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;
        private const int SW_SHOWNOACTIVATE = 4;

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        private CapturedContext _ctx;
        private bool _hover;

        public event Action<CapturedContext> ParrotClicked;

        public GluedMenuForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            Size = new Size(168, 42);
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
                cp.ClassStyle |= CS_DROPSHADOW;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref m);
        }

        public bool ContainsScreenPoint(Point pt)
        {
            if (!Visible) return false;
            return Bounds.Contains(pt);
        }

        public void ShowGluedTo(CapturedContext ctx)
        {
            _ctx = ctx;
            _hover = false;

            Rectangle menu = ctx.MenuRect;
            int w = Math.Max(156, Math.Min(260, menu.Width));
            int h = 42;

            Screen scr = Screen.FromPoint(ctx.ClickPoint);
            Rectangle wa = scr.WorkingArea;

            int x = menu.Left;
            if (x + w > wa.Right - 4) x = wa.Right - w - 4;
            if (x < wa.Left + 4) x = wa.Left + 4;

            // Attach seamlessly flush beneath native context menu; flip above if near bottom edge
            int y = menu.Bottom + 3;
            if (y + h > wa.Bottom - 4)
            {
                y = menu.Top - h - 3;
            }
            if (y < wa.Top + 4) y = wa.Top + 4;

            Size = new Size(w, h);
            Location = new Point(x, y);
            UpdateRoundedRegion(w, h, 8);

            SetWindowPos(Handle, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            ShowWindow(Handle, SW_SHOWNOACTIVATE);
            Visible = true;
            Invalidate();
        }

        public void Dismiss()
        {
            if (Visible)
            {
                Visible = false;
                Hide();
            }
            _ctx = null;
        }

        private void UpdateRoundedRegion(int w, int h, int radius)
        {
            using (GraphicsPath gp = CreateRoundedRect(new Rectangle(0, 0, w, h), radius))
            {
                Region = new Region(gp);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && _ctx != null)
            {
                CapturedContext captured = _ctx;
                Dismiss();
                Action<CapturedContext> ev = ParrotClicked;
                if (ev != null) ev(captured);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = _ctx != null ? _ctx.MenuBackColor : Color.White;
            Color border = _ctx != null ? _ctx.MenuBorderColor : Color.FromArgb(220, 224, 230);
            Color fg = _ctx != null ? _ctx.MenuTextColor : Color.FromArgb(28, 30, 34);
            Color hoverBg = _ctx != null ? _ctx.MenuHoverColor : Color.FromArgb(238, 243, 248);
            bool isWeChat = (_ctx != null && _ctx.Client == ClientKind.WeChat);
            Color accent = isWeChat ? Color.FromArgb(7, 193, 96) : Color.FromArgb(0, 153, 255);

            Rectangle full = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath gp = CreateRoundedRect(full, 8))
            using (SolidBrush br = new SolidBrush(bg))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(br, gp);
                g.DrawPath(pen, gp);
            }

            if (_hover)
            {
                Rectangle inner = new Rectangle(4, 4, Width - 9, Height - 9);
                using (GraphicsPath gp = CreateRoundedRect(inner, 6))
                using (SolidBrush hb = new SolidBrush(hoverBg))
                {
                    g.FillPath(hb, gp);
                }
            }

            // Crisp vector parrot badge
            DrawParrotIcon(g, new Rectangle(12, (Height - 20) / 2, 20, 20), accent);

            // Title text
            using (SolidBrush tb = new SolidBrush(fg))
            {
                g.DrawString("鹦鹉学舌", Font, tb, 38f, (Height - Font.Height) / 2f - 1f);
            }

            // Subtle right tag ("变声/转发")
            string tag = "变声/发回";
            using (Font smallFont = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Regular))
            {
                SizeF sz = g.MeasureString(tag, smallFont);
                float tx = Width - sz.Width - 10f;
                if (tx > 98f)
                {
                    Color subColor = (_ctx != null && _ctx.IsDarkTheme)
                        ? Color.FromArgb(148, 156, 168)
                        : Color.FromArgb(132, 140, 152);
                    using (SolidBrush sb = new SolidBrush(subColor))
                    {
                        g.DrawString(tag, smallFont, sb, tx, (Height - sz.Height) / 2f);
                    }
                }
            }
        }

        public static void DrawParrotIcon(Graphics g, Rectangle r, Color primary)
        {
            // Emerald/accent body circle + playful curved beak & bright eye
            using (SolidBrush body = new SolidBrush(primary))
            {
                g.FillEllipse(body, r.X, r.Y, r.Width, r.Height);
            }
            // Inner wing highlight
            using (SolidBrush wing = new SolidBrush(Color.FromArgb(80, 255, 255, 255)))
            {
                g.FillPie(wing, r.X + 2, r.Y + 3, r.Width - 4, r.Height - 4, 110, 130);
            }
            // Golden parrot beak
            PointF[] beak = new PointF[]
            {
                new PointF(r.X + r.Width * 0.62f, r.Y + r.Height * 0.36f),
                new PointF(r.X + r.Width * 0.96f, r.Y + r.Height * 0.50f),
                new PointF(r.X + r.Width * 0.66f, r.Y + r.Height * 0.68f)
            };
            using (SolidBrush bk = new SolidBrush(Color.FromArgb(255, 196, 46)))
            {
                g.FillPolygon(bk, beak);
            }
            // White sclera + dark pupil
            float ex = r.X + r.Width * 0.44f;
            float ey = r.Y + r.Height * 0.28f;
            float es = r.Width * 0.24f;
            g.FillEllipse(Brushes.White, ex, ey, es, es);
            g.FillEllipse(Brushes.Black, ex + es * 0.32f, ey + es * 0.25f, es * 0.5f, es * 0.5f);
        }

        public static GraphicsPath CreateRoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath gp = new GraphicsPath();
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }
}
