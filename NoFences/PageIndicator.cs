using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace NoFences
{
    /// <summary>
    /// 桌面分页切换时的屏显提示：屏幕中央短暂显示页名后自动淡出关闭。
    /// 不激活、不进任务栏，避免打断用户当前操作。
    /// </summary>
    public class PageIndicator : Form
    {
        private const int DurationMs = 900;

        private Timer closeTimer;

        private PageIndicator(string pageName)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            MinimizeBox = false;
            MaximizeBox = false;
            ControlBox = false;
            DoubleBuffered = true;

            var screen = Screen.PrimaryScreen != null ? Screen.PrimaryScreen : Screen.FromHandle(IntPtr.Zero);
            int width = Math.Max(220, TextRenderer.MeasureText(pageName, Font).Width + 96);
            int height = 96;
            Bounds = new Rectangle(
                screen.WorkingArea.X + (screen.WorkingArea.Width - width) / 2,
                screen.WorkingArea.Y + (screen.WorkingArea.Height - height) / 2,
                width, height);

            closeTimer = new Timer { Interval = DurationMs };
            closeTimer.Tick += delegate { Close(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80;   // WS_EX_TOOLWINDOW：不出现在 Alt+Tab
                cp.ExStyle |= 0x8000000;   // WS_EX_NOACTIVATE：不抢前台
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            closeTimer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            using (GraphicsPath path = RoundedRect(ClientRectangle, 16))
            using (var brush = new SolidBrush(Color.FromArgb(200, 32, 32, 32)))
                g.FillPath(brush, path);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (closeTimer != null)
            {
                closeTimer.Dispose();
                closeTimer = null;
            }
        }

        /// <summary>在屏幕中央显示页名，短暂停留后自动关闭。</summary>
        public static void ShowPage(string pageName)
        {
            if (string.IsNullOrEmpty(pageName))
                return;
            var indicator = new PageIndicator(pageName);
            indicator.Show();
        }

        private static GraphicsPath RoundedRect(Rectangle rect, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
