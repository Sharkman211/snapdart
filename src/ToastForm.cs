using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace SnapDart
{
    /// <summary>
    /// Small click-through, no-activate, topmost confirmation card.
    /// It is shown only after the frame has been captured, so it never ends up in its own screenshot.
    /// </summary>
    public sealed class ToastForm : Form
    {
        private readonly Timer _hideTimer = new Timer();
        private readonly Font _titleFont;
        private readonly Font _detailFont;
        private string _title = "";
        private string _detail = "";
        private float _scale = 1f;

        public ToastForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            Opacity = 0.96;
            BackColor = Color.FromArgb(11, 17, 31);
            Text = "SnapDart Toast";
            _titleFont = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold, GraphicsUnit.Point);
            _detailFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
            _hideTimer.Tick += delegate { _hideTimer.Stop(); Hide(); };
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Hide the confirmation card from screen captures so it never pollutes a rapid follow-up screenshot.
            // (SNAPDART_TOAST_CAPTURABLE=1 is a development-only escape hatch for previewing the overlay.)
            try
            {
                if (Environment.GetEnvironmentVariable("SNAPDART_TOAST_CAPTURABLE") != "1")
                    Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE);
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE)
            {
                m.Result = new IntPtr(Native.MA_NOACTIVATE);
                return;
            }
            base.WndProc(ref m);
        }

        public void ShowToast(string title, string detail, int milliseconds)
        {
            _title = title ?? "";
            _detail = detail ?? "";
            using (Graphics g = CreateGraphics()) _scale = Math.Max(1f, g.DpiX / 96f);
            int width = (int)Math.Round(540 * _scale);
            int height = (int)Math.Round(86 * _scale);

            Screen screen = Screen.FromPoint(Cursor.Position);
            if (screen == null) screen = Screen.PrimaryScreen;
            Rectangle area = screen.WorkingArea;
            Location = new Point(area.Right - width - (int)(20 * _scale), area.Top + (int)(20 * _scale));
            Size = new Size(width, height);
            SetRoundedRegion();

            if (!Visible) Show(); else Invalidate();
            _hideTimer.Stop();
            _hideTimer.Interval = milliseconds;
            _hideTimer.Start();
        }

        private void SetRoundedRegion()
        {
            using (GraphicsPath path = RoundedRectangle(new RectangleF(0, 0, Width, Height), 15f * _scale))
            {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        private static GraphicsPath RoundedRectangle(RectangleF rect, float radius)
        {
            float d = radius * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float s = _scale;
            int w = ClientSize.Width;
            int h = ClientSize.Height;

            // deep navy panel with a soft vertical gradient
            using (LinearGradientBrush panel = new LinearGradientBrush(new Rectangle(0, 0, w, h),
                Color.FromArgb(16, 25, 44), Color.FromArgb(10, 15, 28), 90f))
            {
                g.FillRectangle(panel, 0, 0, w, h);
            }
            // electric accent bar on the left
            using (LinearGradientBrush accent = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, (int)(5 * s)), h),
                Color.FromArgb(34, 211, 238), Color.FromArgb(129, 140, 248), 90f))
            {
                g.FillRectangle(accent, 0, 0, (int)Math.Round(5 * s), h);
            }

            // check badge
            float cx = 40f * s;
            float cy = h / 2f;
            float r = 16f * s;
            using (SolidBrush badge = new SolidBrush(Color.FromArgb(34, 211, 238)))
            {
                g.FillEllipse(badge, cx - r, cy - r, r * 2, r * 2);
            }
            using (Pen check = new Pen(Color.FromArgb(8, 20, 34), Math.Max(2f, 2.6f * s)))
            {
                check.StartCap = LineCap.Round;
                check.EndCap = LineCap.Round;
                check.LineJoin = LineJoin.Round;
                PointF[] pts = new PointF[]
                {
                    new PointF(cx - 7f * s, cy + 1f * s),
                    new PointF(cx - 2f * s, cy + 6f * s),
                    new PointF(cx + 8f * s, cy - 6f * s)
                };
                g.DrawLines(check, pts);
            }

            using (StringFormat fmt = new StringFormat())
            {
                fmt.Alignment = StringAlignment.Near;
                fmt.LineAlignment = StringAlignment.Center;
                fmt.FormatFlags = StringFormatFlags.NoWrap;
                fmt.Trimming = StringTrimming.EllipsisCharacter;
                RectangleF titleRect = new RectangleF(68f * s, 10f * s, w - 86f * s, 40f * s);
                using (SolidBrush text = new SolidBrush(Color.FromArgb(248, 250, 252)))
                {
                    g.DrawString(_title, _titleFont, text, titleRect, fmt);
                }
                RectangleF detailRect = new RectangleF(68f * s, 43f * s, w - 86f * s, 32f * s);
                using (SolidBrush sub = new SolidBrush(Color.FromArgb(154, 169, 192)))
                {
                    g.DrawString(_detail, _detailFont, sub, detailRect, fmt);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hideTimer.Dispose();
                _titleFont.Dispose();
                _detailFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
