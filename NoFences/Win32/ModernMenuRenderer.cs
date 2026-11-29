using Microsoft.Win32;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace NoFences.Win32
{
    /// <summary>
    /// 为 ContextMenuStrip 应用 Windows 11 风格主题（亮/暗、扁平配色、圆角）。
    /// 圆角通过 DWMWA_WINDOW_CORNER_PREFERENCE 实现，仅 Windows 11 及以上生效。
    /// </summary>
    public static class ModernMenuTheme
    {
        private static bool? isDark;

        public static bool IsDark
        {
            get
            {
                if (!isDark.HasValue)
                    isDark = ReadDarkModeSetting();
                return isDark.Value;
            }
        }

        public static void Apply(ContextMenuStrip menu)
        {
            bool rounded = IsRoundedCornersSupported();
            menu.Renderer = new ModernMenuRenderer(IsDark, rounded);
            menu.ShowImageMargin = false;

            if (rounded)
            {
                menu.HandleCreated += delegate
                {
                    WindowUtil.SetRoundedCorners(menu.Handle, true);
                };
            }
        }

        private static bool IsRoundedCornersSupported()
        {
            return Environment.OSVersion.Version.Build >= 22000;
        }

        private static bool ReadDarkModeSetting()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object value = key.GetValue("AppsUseLightTheme");
                        if (value is int)
                            return ((int)value) == 0;
                    }
                }
            }
            catch
            {
                // 读取不到设置时回退到亮色模式
            }
            return false;
        }
    }

    /// <summary>
    /// 扁平化的主题感知菜单渲染器，近似 Windows 11 右键菜单观感：
    /// 纯色背景、圆角悬停高亮、细分割线、无图标边条。
    /// </summary>
    public class ModernMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly bool dark;
        private readonly bool rounded;

        private readonly Color background;
        private readonly Color hover;
        private readonly Color border;
        private readonly Color separator;
        private readonly Color text;
        private readonly Color textDisabled;
        private readonly Color arrow;

        public ModernMenuRenderer(bool dark, bool rounded)
            : base(new ProfessionalColorTable())
        {
            this.dark = dark;
            this.rounded = rounded;

            if (dark)
            {
                background = Color.FromArgb(43, 43, 43);
                hover = Color.FromArgb(63, 63, 63);
                border = Color.FromArgb(96, 96, 96);
                separator = Color.FromArgb(66, 66, 66);
                text = Color.FromArgb(243, 243, 243);
                textDisabled = Color.FromArgb(138, 138, 138);
                arrow = Color.FromArgb(160, 160, 160);
            }
            else
            {
                background = Color.FromArgb(249, 249, 249);
                hover = Color.FromArgb(229, 229, 229);
                border = Color.FromArgb(217, 217, 217);
                separator = Color.FromArgb(224, 224, 224);
                text = Color.FromArgb(27, 27, 27);
                textDisabled = Color.FromArgb(157, 157, 157);
                arrow = Color.FromArgb(95, 95, 95);
            }
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(background);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (rounded)
                return;   // Windows 11 的圆角窗口由 DWM 负责描边

            using (Pen pen = new Pen(border))
            {
                Rectangle rect = e.ToolStrip.ClientRectangle;
                rect.Width -= 1;
                rect.Height -= 1;
                e.Graphics.DrawRectangle(pen, rect);
            }
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            // 不绘制图标边条
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            ToolStripMenuItem item = e.Item as ToolStripMenuItem;
            if (item == null)
                return;

            bool highlighted = item.Selected || item.Pressed;
            if (!highlighted || !item.Enabled)
                return;

            Rectangle rect = new Rectangle(2, 2, item.Width - 5, item.Height - 4);
            using (GraphicsPath path = CreateRoundedRect(rect, 4))
            using (SolidBrush brush = new SolidBrush(hover))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillPath(brush, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled)
                e.TextColor = textDisabled;
            else
                e.TextColor = text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = arrow;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            Rectangle rect = e.Item.ContentRectangle;
            int y = rect.Y + rect.Height / 2;
            using (Pen pen = new Pen(separator))
            {
                e.Graphics.DrawLine(pen, rect.X + 2, y, rect.Right - 3, y);
            }
        }

        private static GraphicsPath CreateRoundedRect(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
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
