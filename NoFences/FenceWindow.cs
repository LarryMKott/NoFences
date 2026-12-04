using NoFences.Model;
using NoFences.Properties;
using NoFences.Util;
using NoFences.Win32;
using Peter;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using static NoFences.Win32.WindowUtil;

namespace NoFences
{
    public partial class FenceWindow : Form
    {
        private int logicalTitleHeight;
        private int titleHeight;
        private int titleOffset;
        private int itemWidth;
        private int itemHeight;
        private int textHeight;
        private int itemPadding;
        private int edgeZone;
        private int iconSize;
        private int itemGapX;   // 条目横向间距（设备像素，外观菜单可调）
        private int itemGapY;   // 条目纵向间距
        private int scrollbarWidth;
        private int iconLogicalSize = 32;
        private int tabBarHeight;
        private float dpiScale = 1f;
        private readonly List<Rectangle> tabRects = new List<Rectangle>();
        private const float shadowDist = 1.5f;

        private readonly FenceInfo fenceInfo;

        private Font titleFont;
        private Font iconFont;

        private string selectedItem;
        private string hoveringItem;

        // 条目拖出（OLE 拖放）状态
        private Point dragStartPoint;
        private string dragItemPath;
        private bool dragStarted;
        private bool selfDropHandled;
        private bool shouldUpdateSelection;
        private bool shouldRunDoubleClick;
        private bool hasSelectionUpdated;
        private bool hasHoverUpdated;
        private bool isMinified;
        private int prevHeight;

        private int scrollHeight;
        private int scrollOffset;

        private readonly ThrottledExecution throttledMove = new ThrottledExecution(TimeSpan.FromSeconds(4));
        private readonly ThrottledExecution throttledResize = new ThrottledExecution(TimeSpan.FromSeconds(4));

        private readonly ShellContextMenu shellContextMenu = new ShellContextMenu();

        private readonly ThumbnailProvider thumbnailProvider = new ThumbnailProvider();

        // 文件夹门户状态
        private FileSystemWatcher portalWatcher;
        private System.Windows.Forms.Timer portalRefreshTimer;
        private List<FenceEntry> portalEntries = new List<FenceEntry>();
        private bool portalUnavailable;

        // 围栏内快速搜索状态
        private bool searchMode;
        private Rectangle searchIconRect;      // 标题栏右侧放大镜命中区（设备像素）
        private Rectangle searchClearRect;     // 搜索模式下 × 关闭按钮命中区
        private Rectangle searchBoxRect;       // 搜索胶囊底（含 TextBox 区域）

        private bool IsPortal
        {
            get { return !string.IsNullOrEmpty(fenceInfo.PortalPath); }
        }

        /// <summary>所属分页索引（转发 fenceInfo.Page，供分页可见性过滤）。</summary>
        public int Page
        {
            get { return fenceInfo.Page; }
            set { fenceInfo.Page = value; }
        }

        /// <summary>围栏 Id（自动归位引擎等外部组件定位窗口用）。</summary>
        public Guid FenceId
        {
            get { return fenceInfo.Id; }
        }

        // 围栏已被移除（或应用正因恢复布局而退出）时抑制一切保存，
        // 防止关闭冲刷把已删除/已导入的元数据重新写回磁盘
        private bool removed;

        private FenceTabInfo ActiveTab
        {
            get { return fenceInfo.Tabs[fenceInfo.ActiveTabIndex]; }
        }

        private bool HasMultipleTabs
        {
            get { return fenceInfo.Tabs.Count > 1; }
        }

        // 条目区的纵向偏移：多标签时包含标签条高度
        private int EntriesTopOffset
        {
            get { return HasMultipleTabs ? tabBarHeight : 0; }
        }

        private void ReloadFonts()
        {
            var family = new FontFamily("Segoe UI");
            titleFont = new Font(family, (int)Math.Floor(logicalTitleHeight / 2.0));
            iconFont = new Font(family, 9);
        }

        // 布局度量（设备像素），随显示器 DPI 缩放
        private void InitScale()
        {
            dpiScale = DeviceDpi / 96f;
            titleOffset = ScalePixels(3, dpiScale);
            itemWidth = ScalePixels(75, dpiScale);
            textHeight = ScalePixels(35, dpiScale);
            itemPadding = ScalePixels(15, dpiScale);
            iconSize = ScalePixels(iconLogicalSize, dpiScale);
            itemHeight = iconSize + itemPadding + textHeight;
            edgeZone = ScalePixels(10, dpiScale);
            scrollbarWidth = ScalePixels(5, dpiScale);
            tabBarHeight = ScalePixels(26, dpiScale);
            itemGapX = ScalePixels(Math.Max(0, fenceInfo.ItemSpacingX), dpiScale);
            itemGapY = ScalePixels(Math.Max(0, fenceInfo.ItemSpacingY), dpiScale);
        }

        private static int ScalePixels(int logical, float scale)
        {
            return (int)Math.Round(logical * scale);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Windows 11 下保持围栏方角，应用背景材质，并按真实显示器 DPI 重新缩放
            WindowUtil.SetRoundedCorners(Handle, false);
            WindowUtil.ApplyBackdrop(Handle, AppSettings.Instance.Backdrop);
            InitScale();
        }

        public FenceWindow(FenceInfo fenceInfo)
        {
            InitializeComponent();
            // 先赋值再构建菜单：各 Build* 方法依赖 this.fenceInfo
            this.fenceInfo = fenceInfo;
            fenceInfo.EnsureTabs();

            DropShadow.ApplyShadows(this);
            WindowUtil.HideFromAltTab(Handle);   // 句柄在此首次创建，OnHandleCreated 会应用背景材质
            DesktopUtil.GlueToDesktop(Handle);
            //DesktopUtil.PreventMinimize(Handle);
            logicalTitleHeight = (fenceInfo.TitleHeight < 16 || fenceInfo.TitleHeight > 100) ? 35 : fenceInfo.TitleHeight;
            titleHeight = LogicalToDeviceUnits(logicalTitleHeight);
            iconLogicalSize = fenceInfo.IconSizeLogical < 16 || fenceInfo.IconSizeLogical > 96 ? 32 : fenceInfo.IconSizeLogical;

            InitScale();
            ModernMenuTheme.Apply(appContextMenu);
            BuildSortMenu();
            BuildAppearanceMenu();
            BuildPortalMenu();
            BuildAutoRuleMenu();
            BuildTabMenu();
            BuildLanguageMenu();
            BuildPageMenu();
            UpdateAutoRuleChecks();

            this.MouseWheel += FenceWindow_MouseWheel;
            this.MouseDown += FenceWindow_MouseDown;
            thumbnailProvider.IconThumbnailLoaded += ThumbnailProvider_IconThumbnailLoaded;
            StartEntryValidityTimer();

            ReloadFonts();

            AllowDrop = true;

            Text = fenceInfo.Name;
            Location = new Point(fenceInfo.PosX, fenceInfo.PosY);

            Width = fenceInfo.Width;
            Height = fenceInfo.Height;

            prevHeight = Height;
            lockedToolStripMenuItem.Checked = fenceInfo.Locked;
            minifyToolStripMenuItem.Checked = fenceInfo.CanMinify;
            Minify();

            // 任务栏集成：按全局设置把围栏注册为应用窗口（带缩略图预览）
            if (AppSettings.Instance.FencesInTaskbar)
                WindowUtil.SetTaskbarPresence(Handle, true);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            // 任务栏「关闭窗口」/系统关机流程之外的用户关闭都转为隐藏：
            // 围栏的数据模型要求窗口存活（关闭即删除元数据），只能经右键「移除桌面分区」走 removed 流程
            if (!removed && e.CloseReason != CloseReason.WindowsShutDown && e.CloseReason != CloseReason.TaskManagerClosing)
            {
                e.Cancel = true;
                Hide();
            }
        }

        protected override void WndProc(ref Message m)
        {
            //Console.WriteLine(m.Msg.ToString("X4"));

            // Remove border
            if (m.Msg == 0x0083)
            {
                m.Result = IntPtr.Zero;
                return;
            }

            // 双击标题栏收起/展开（WM_NCLBUTTONDBLCLK）
            if (m.Msg == 0x00A3)
            {
                var ncPt = PointToClient(new Point(m.LParam.ToInt32()));
                if (ncPt.Y < titleHeight)
                {
                    ToggleCollapse();
                    m.Result = IntPtr.Zero;
                    return;
                }
            }

            // Mouse leave
            var myrect = new Rectangle(Location, Size);
            if (m.Msg == 0x02a2 && !myrect.IntersectsWith(new Rectangle(MousePosition, new Size(1, 1))))
            {
                Minify();
            }

            // Prevent maximize
            if ((m.Msg == WM_SYSCOMMAND) && m.WParam.ToInt32() == 0xF032)
            {
                m.Result = IntPtr.Zero;
                return;
            }

            // Prevent foreground
            if (m.Msg == WM_SETFOCUS)
            {
                SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
                return;
            }

            // Other messages
            base.WndProc(ref m);

            // If not locked and using the left mouse button
            if (MouseButtons == MouseButtons.Right || lockedToolStripMenuItem.Checked)
                return;

            // Then, allow dragging and resizing
            if (m.Msg == WM_NCHITTEST)
            {

                var pt = PointToClient(new Point(m.LParam.ToInt32()));

                if ((int)m.Result == HTCLIENT && pt.Y < titleHeight)     // drag the form
                {
                    // 搜索图标/× 按钮与搜索输入框区域保持 HTCLIENT，让点击进入控件而不是拖动
                    bool keepClient = searchMode
                        ? searchBoxRect.Contains(pt) || searchClearRect.Contains(pt)
                        : searchIconRect.Contains(pt);
                    if (!keepClient)
                    {
                        m.Result = (IntPtr)HTCAPTION;
                        FenceWindow_MouseEnter(null, null);
                    }
                }

                if (pt.X < edgeZone && pt.Y < edgeZone)
                    m.Result = new IntPtr(HTTOPLEFT);
                else if (pt.X > (Width - edgeZone) && pt.Y < edgeZone)
                    m.Result = new IntPtr(HTTOPRIGHT);
                else if (pt.X < edgeZone && pt.Y > (Height - edgeZone))
                    m.Result = new IntPtr(HTBOTTOMLEFT);
                else if (pt.X > (Width - edgeZone) && pt.Y > (Height - edgeZone))
                    m.Result = new IntPtr(HTBOTTOMRIGHT);
                else if (pt.Y > (Height - edgeZone))
                    m.Result = new IntPtr(HTBOTTOM);
                else if (pt.X < edgeZone)
                    m.Result = new IntPtr(HTLEFT);
                else if (pt.X > (Width - edgeZone))
                    m.Result = new IntPtr(HTRIGHT);
            }
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, Resources.RemoveConfirm, Resources.RemoveTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                removed = true;   // 先标记再删除：关闭冲刷不得把元数据写回
                FenceManager.Instance.RemoveFence(fenceInfo);
                Close();
            }
        }

        private void deleteItemToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ActiveTab.Files.Remove(hoveringItem);
            hoveringItem = null;
            Save();
            Refresh();
        }

        private void contextMenuStrip1_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // 门户条目是实时目录内容，“删除项目”不适用
            deleteItemToolStripMenuItem.Visible = hoveringItem != null && !IsPortal;
            // 门户与标签页互斥
            tabMenuItem.Visible = !IsPortal;
            portalConvertItem.Visible = !IsPortal && fenceInfo.Tabs.Count <= 1;
            portalChangeItem.Visible = IsPortal;
            portalRemoveItem.Visible = IsPortal;
            portalUpItem.Visible = IsPortal && Directory.GetParent(fenceInfo.PortalPath) != null;
            // 门户围栏的内容由目录决定，自动归位无意义
            autoRuleMenu.Visible = !IsPortal;
            // 只剩一页时“移动到页”没有意义
            pageMenu.Visible = AppSettings.Instance.Pages.Count > 1;
        }

        private void FenceWindow_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && !lockedToolStripMenuItem.Checked)
                e.Effect = DragDropEffects.Move;
        }

        private void FenceWindow_DragDrop(object sender, DragEventArgs e)
        {
            var dropped = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (dropped == null)
                return;

            var dropPoint = PointToClient(new Point(e.X, e.Y));

            // 拖回原围栏：命中其他标签头 = 收纳进该标签页；否则按落点重排（仅自定义顺序有效）
            string sourceId = e.Data.GetDataPresent("NoFencesItemId") ? (string)e.Data.GetData("NoFencesItemId") : null;
            if (sourceId == fenceInfo.Id.ToString())
            {
                selfDropHandled = true;
                if (HasMultipleTabs)
                {
                    int tab = HitTestTab(dropPoint);
                    if (tab >= 0 && tab != fenceInfo.ActiveTabIndex)
                    {
                        FenceTabInfo selfTargetTab = fenceInfo.Tabs[tab];
                        if (!selfTargetTab.Files.Contains(dragItemPath) && ItemExists(dragItemPath))
                            selfTargetTab.Files.Add(dragItemPath);
                        ActiveTab.Files.Remove(dragItemPath);
                        fenceInfo.ActiveTabIndex = tab;   // 收纳后切换过去展示
                        scrollOffset = 0;
                        Save();
                        Refresh();
                        return;
                    }
                }
                ReorderActiveTabItem(dragItemPath, dropPoint);
                return;
            }

            // 命中标签条 = 拖入指定标签页
            FenceTabInfo targetTab = null;
            if (HasMultipleTabs)
            {
                int tab = HitTestTab(dropPoint);
                if (tab >= 0)
                    targetTab = fenceInfo.Tabs[tab];
            }
            var files = targetTab != null ? targetTab.Files : ActiveTab.Files;

            if (IsPortal)
            {
                // 拖入门户 = 移动/复制到门户目录（同卷移动、跨卷复制）
                foreach (var file in dropped)
                    ShellFileOps.MoveOrCopy(file, fenceInfo.PortalPath);
                RefreshPortalEntries();
                return;
            }

            foreach (var file in dropped)
                if (!files.Contains(file) && ItemExists(file))
                    files.Add(file);
            Save();
            Refresh();
        }

        private void FenceWindow_Resize(object sender, EventArgs e)
        {
            throttledResize.Run(() =>
            {
                fenceInfo.Width = Width;
                fenceInfo.Height = isMinified ? prevHeight : Height;
                Save();
            });

            Refresh();
        }

        private void FenceWindow_MouseDown(object sender, MouseEventArgs e)
        {
            dragStarted = false;
            if (e.Button == MouseButtons.Left && hoveringItem != null && !lockedToolStripMenuItem.Checked)
            {
                dragStartPoint = e.Location;
                dragItemPath = hoveringItem;
            }
            else
            {
                dragItemPath = null;
            }
        }

        private Point lastMouseMovePaint;

        private void FenceWindow_MouseMove(object sender, MouseEventArgs e)
        {
            // 按住条目移动超过系统拖拽阈值时启动 OLE 拖放
            if (e.Button == MouseButtons.Left && dragItemPath != null && !dragStarted &&
                (Math.Abs(e.X - dragStartPoint.X) > SystemInformation.DragSize.Width ||
                 Math.Abs(e.Y - dragStartPoint.Y) > SystemInformation.DragSize.Height))
            {
                dragStarted = true;
                StartItemDrag();
            }

            // 悬停高亮的整帧重绘按距离量化，避免鼠标每动一像素就重绘一次
            if (Math.Abs(e.X - lastMouseMovePaint.X) > 3 || Math.Abs(e.Y - lastMouseMovePaint.Y) > 3)
            {
                lastMouseMovePaint = e.Location;
                Refresh();
            }
        }

        // 以 OLE 拖放把条目拖出：目标可以是桌面/资源管理器（真实文件操作）或其它围栏
        private void StartItemDrag()
        {
            string path = dragItemPath;
            selfDropHandled = false;
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, new[] { path });
            data.SetData("NoFencesItemId", fenceInfo.Id.ToString());
            DragDropEffects effect = DoDragDrop(data, DragDropEffects.All);

            // 目标接受为“移动”且源是普通围栏时，从源围栏移除条目；
            // 拖回本围栏的重排在 DragDrop 里已处理；门户围栏的内容由目录决定
            if ((effect & DragDropEffects.Move) != 0 && !IsPortal && !selfDropHandled)
            {
                ActiveTab.Files.Remove(path);
                Save();
            }
            Refresh();
        }

        private void FenceWindow_MouseEnter(object sender, EventArgs e)
        {
            if (IsPortal)
                RefreshPortalEntries();   // 进入围栏时补一次目录刷新（监视器失效时兜底）

            if (minifyToolStripMenuItem.Checked && isMinified)
            {
                isMinified = false;
                Height = prevHeight;
            }
        }

        private void FenceWindow_MouseLeave(object sender, EventArgs e)
        {
            Minify();
            selectedItem = null;
            Refresh();
        }

        private void Minify()
        {
            // 搜索输入进行中不收起，避免输入框随围栏一起缩起
            if (minifyToolStripMenuItem.Checked && !isMinified && !searchMode)
            {
                isMinified = true;
                prevHeight = Height;
                Height = titleHeight;
                Refresh();
            }
        }

        // 双击标题栏触发的收起/展开（与悬停收起相互独立）
        private void ToggleCollapse()
        {
            if (isMinified)
            {
                isMinified = false;
                Height = prevHeight;
            }
            else
            {
                prevHeight = Height;
                isMinified = true;
                Height = titleHeight;
            }
            Refresh();
        }

        private void minifyToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (isMinified)
            {
                Height = prevHeight;
                isMinified = false;
            }
            fenceInfo.CanMinify = minifyToolStripMenuItem.Checked;
            Save();

        }

        private void FenceWindow_Click(object sender, EventArgs e)
        {
            shouldUpdateSelection = true;
            Refresh();
        }

        private void FenceWindow_DoubleClick(object sender, EventArgs e)
        {
            shouldRunDoubleClick = true;
            Refresh();
        }

        private void FenceWindow_Paint(object sender, PaintEventArgs e)
        {
            e.Graphics.Clip = new Region(ClientRectangle);
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            // 背景
            bool mica = WindowUtil.IsMicaMaterial(AppSettings.Instance.Backdrop);
            if (mica)
            {
                // 系统材质自带底色，仅叠加极淡的黑色保持条目可读
                e.Graphics.FillRectangle(new SolidBrush(Color.FromArgb(40, Color.Black)), ClientRectangle);
            }
            else
            {
                int backAlpha = fenceInfo.BackgroundOpacity;
                if (backAlpha < 0) backAlpha = 0;
                if (backAlpha > 255) backAlpha = 255;
                e.Graphics.FillRectangle(new SolidBrush(Color.FromArgb(backAlpha, Color.Black)), ClientRectangle);
            }

            // 标题栏底色遮罩
            bool lightText = !mica || ModernMenuTheme.IsDark;
            Color titleColor;
            if (fenceInfo.TitleColorArgb != 0)
                titleColor = Color.FromArgb(fenceInfo.TitleColorArgb);
            else
                titleColor = lightText ? Color.White : Color.FromArgb(27, 27, 27);
            e.Graphics.FillRectangle(new SolidBrush(Color.FromArgb(50, Color.Black)), new RectangleF(0, 0, Width, titleHeight));

            // 标题区：搜索模式显示胶囊输入框，否则显示标题文字 + 放大镜入口
            if (searchMode)
                DrawSearchMode(e.Graphics, titleColor, lightText);
            else
            {
                // 居中区域让出右侧图标区，避免长标题与图标重叠
                int centerWidth = Width - titleHeight;
                e.Graphics.DrawString(Text, titleFont, new SolidBrush(titleColor), new PointF(centerWidth / 2, titleOffset), new StringFormat { Alignment = StringAlignment.Center });
                DrawSearchIcon(e.Graphics, titleColor, lightText);
            }

            // 标签条（多标签时显示在标题栏下方）
            tabRects.Clear();
            int entriesTop = titleHeight + EntriesTopOffset;
            if (HasMultipleTabs)
                DrawTabStrip(e.Graphics);

            // 条目（隐私模式以占位块遮罩内容）
            var x = itemPadding;
            var y = itemPadding;
            scrollHeight = 0;
            e.Graphics.Clip = new Region(new Rectangle(0, entriesTop, Width, Height - entriesTop));
            if (Program.PrivacyMasked)
            {
                DrawPrivacyPlaceholders(e.Graphics, entriesTop);
            }
            else
            {
                // 先按条目数量钳制滚动偏移：内容变少（外部删除/门户切换）时单次重绘即回到有效区间
                var entries = new List<FenceEntry>();
                foreach (var entry in GetDisplayEntries())
                    entries.Add(entry);
                int columns = Math.Max(1, (Width - itemPadding) / (itemWidth + itemPadding));
                int rows = (entries.Count + columns - 1) / columns;
                int maxOffset = Math.Max(0, rows * (itemHeight + itemPadding) - (Height - entriesTop));
                if (scrollOffset > maxOffset)
                    scrollOffset = maxOffset;
                if (scrollOffset < 0)
                    scrollOffset = 0;

                foreach (var entry in entries)
                {
                    RenderEntry(e.Graphics, entry, x, y + entriesTop - scrollOffset);

                    var itemBottom = y + itemHeight;
                    if (itemBottom > scrollHeight)
                        scrollHeight = itemBottom;

                    x += itemWidth + itemGapX;
                    if (x + itemWidth > Width)
                    {
                        x = itemPadding;
                        y += itemHeight + itemGapY;
                    }
                }

                // 搜索词非空且无匹配：显示占位提示
                if (searchMode && !string.IsNullOrEmpty(SearchText) && entries.Count == 0)
                    e.Graphics.DrawString(Resources.SearchNoMatches, iconFont, new SolidBrush(EntryTextColor()), new PointF(Width / 2, entriesTop + itemPadding), new StringFormat { Alignment = StringAlignment.Center });
            }

            if (IsPortal && portalUnavailable)
                e.Graphics.DrawString(Resources.PortalUnavailable, iconFont, Brushes.White, new PointF(Width / 2, entriesTop + itemPadding), new StringFormat { Alignment = StringAlignment.Center });

            scrollHeight -= (ClientRectangle.Height - entriesTop);

            // Scroll bars
            if (scrollHeight > 0)
            {
                var contentHeight = Height - titleHeight;
                var scrollbarHeight = contentHeight - scrollHeight;
                e.Graphics.FillRectangle(new SolidBrush(Color.FromArgb(150, Color.Black)), new Rectangle(Width - scrollbarWidth, titleHeight + scrollOffset, scrollbarWidth, scrollbarHeight));

                scrollOffset = Math.Min(scrollOffset, scrollHeight);
            }
            else
            {
                scrollOffset = 0;   // 内容不足一屏时清掉残留偏移（外部删除/门户切换后防空白）
            }



            // Click handlers
            if (shouldUpdateSelection && !hasSelectionUpdated)
                selectedItem = null;

            if (!hasHoverUpdated)
                hoveringItem = null;

            shouldRunDoubleClick = false;
            shouldUpdateSelection = false;
            hasSelectionUpdated = false;
            hasHoverUpdated = false;
        }

        #region 围栏内搜索

        private Font searchGlyphFont;

        // 标题栏图标字形字体：Win11 用 Segoe Fluent Icons，旧系统回退 Segoe MDL2 Assets
        private Font GetGlyphFont(int sizePx)
        {
            if (searchGlyphFont == null || searchGlyphFont.Size != sizePx)
            {
                string family = "Segoe Fluent Icons";
                try
                {
                    if (!IsFontFamilyAvailable(family))
                        family = "Segoe MDL2 Assets";
                }
                catch
                {
                    family = "Segoe MDL2 Assets";
                }
                try
                {
                    searchGlyphFont = new Font(family, sizePx, GraphicsUnit.Pixel);
                }
                catch
                {
                    searchGlyphFont = new Font(FontFamily.GenericSansSerif, sizePx, GraphicsUnit.Pixel);
                }
            }
            return searchGlyphFont;
        }

        private static bool IsFontFamilyAvailable(string family)
        {
            using (var test = new Font(family, 10))
                return string.Equals(test.FontFamily.Name, family, StringComparison.OrdinalIgnoreCase);
        }

        // 搜索命中矩形：标题栏右侧方形区域
        private void UpdateSearchRects()
        {
            searchIconRect = new Rectangle(Width - titleHeight, 0, titleHeight, titleHeight);
            int boxHeight = Math.Min(titleHeight - ScalePixels(8, dpiScale), ScalePixels(26, dpiScale));
            if (boxHeight < ScalePixels(18, dpiScale))
                boxHeight = ScalePixels(18, dpiScale);
            searchBoxRect = new Rectangle(
                itemPadding,
                (titleHeight - boxHeight) / 2,
                Math.Max(ScalePixels(60, dpiScale), Width - titleHeight - itemPadding * 2),
                boxHeight);
            searchClearRect = new Rectangle(searchBoxRect.Right - boxHeight, searchBoxRect.Y, boxHeight, boxHeight);
        }

        private void DrawSearchIcon(Graphics g, Color titleColor, bool lightText)
        {
            UpdateSearchRects();
            Color iconColor = Color.FromArgb(170, titleColor);
            var mouse = PointToClient(MousePosition);
            if (searchIconRect.Contains(mouse))
                iconColor = titleColor;
            using (var brush = new SolidBrush(iconColor))
                g.DrawString("\uE721", GetGlyphFont(titleHeight / 2), brush, searchIconRect,
                    new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        }

        // 搜索模式标题栏：胶囊输入底 + × 退出按钮；TextBox 覆盖在胶囊上
        private void DrawSearchMode(Graphics g, Color titleColor, bool lightText)
        {
            UpdateSearchRects();
            Color boxBack = lightText ? Color.FromArgb(45, 45, 45) : Color.FromArgb(245, 245, 245);
            Color boxText = lightText ? Color.White : Color.FromArgb(27, 27, 27);
            using (GraphicsPath path = RoundedRect(searchBoxRect, searchBoxRect.Height / 2))
            using (var brush = new SolidBrush(boxBack))
                g.FillPath(brush, path);

            searchTextBox.BackColor = boxBack;
            searchTextBox.ForeColor = boxText;
            LayoutSearchBox();

            // × 退出按钮
            using (var brush = new SolidBrush(Color.FromArgb(180, boxText)))
                g.DrawString("\uE8BB", GetGlyphFont(searchClearRect.Height / 3), brush, searchClearRect,
                    new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        }

        // 把 TextBox 放进胶囊（随标题高度/DPI/窗宽变化重定位）
        private void LayoutSearchBox()
        {
            if (!searchMode || searchTextBox == null)
                return;
            int pad = ScalePixels(6, dpiScale);
            int boxH = searchTextBox.Height;
            searchTextBox.SetBounds(
                searchBoxRect.X + pad,
                searchBoxRect.Y + (searchBoxRect.Height - boxH) / 2,
                Math.Max(ScalePixels(40, dpiScale), searchClearRect.X - searchBoxRect.X - pad * 2),
                boxH);
        }

        private void EnterSearchMode()
        {
            if (searchMode)
                return;
            searchMode = true;
            UpdateSearchRects();
            searchTextBox.SetBounds(
                searchBoxRect.X + ScalePixels(6, dpiScale),
                searchBoxRect.Y + (searchBoxRect.Height - searchTextBox.Height) / 2,
                Math.Max(ScalePixels(40, dpiScale), searchClearRect.X - searchBoxRect.X - ScalePixels(12, dpiScale)),
                searchTextBox.Height);
            searchTextBox.Visible = true;
            searchTextBox.BringToFront();
            searchTextBox.Focus();
            Refresh();
        }

        private void ExitSearchMode()
        {
            if (!searchMode)
                return;
            searchMode = false;
            searchTextBox.Visible = false;
            searchTextBox.Clear();
            scrollOffset = 0;
            Refresh();
        }

        private void SearchTextBox_TextChanged(object sender, EventArgs e)
        {
            scrollOffset = 0;   // 结果集变化后回到顶部，避免停在空白区
            Refresh();
        }

        private void SearchTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                ExitSearchMode();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        // 当前搜索词（非搜索模式为空）
        private string SearchText
        {
            get { return searchMode ? searchTextBox.Text.Trim() : null; }
        }

        #endregion

        // 围栏激活时 Ctrl+F 快速进入搜索（Enter 由 TextBox 自身处理，Esc 在其 KeyDown 退出）
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F) && !searchMode && !lockedToolStripMenuItem.Checked)
            {
                EnterSearchMode();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void RenderEntry(Graphics g, FenceEntry entry, int x, int y)
        {            var icon = entry.ExtractIcon(thumbnailProvider, iconSize);
            var name = entry.Name;

            var textPosition = new PointF(x, y + icon.Height + 5);
            var textMaxSize = new SizeF(itemWidth, textHeight);

            var stringFormat = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

            var textSize = g.MeasureString(name, iconFont, textMaxSize, stringFormat);
            var outlineRect = new Rectangle(x - 2, y - 2, itemWidth + 2, icon.Height + (int)textSize.Height + 5 + 2);
            var outlineRectInner = outlineRect.Shrink(1);

            var mousePos = PointToClient(MousePosition);
            var mouseOver = mousePos.X >= x && mousePos.Y >= y && mousePos.X < x + outlineRect.Width && mousePos.Y < y + outlineRect.Height;

            if (mouseOver)
            {
                hoveringItem = entry.Path;
                hasHoverUpdated = true;
            }

            if (mouseOver && shouldUpdateSelection)
            {
                selectedItem = entry.Path;
                shouldUpdateSelection = false;
                hasSelectionUpdated = true;
            }

            if (mouseOver && shouldRunDoubleClick)
            {
                shouldRunDoubleClick = false;
                if (IsPortal && entry.Type == EntryType.Folder)
                    SetPortal(entry.Path);   // 门户内双击文件夹 = 进入该目录
                else
                    entry.Open();
            }

            if (selectedItem == entry.Path)
            {
                if (mouseOver)
                {
                    g.DrawRectangle(new Pen(Color.FromArgb(120, SystemColors.ActiveBorder)), outlineRectInner);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(100, SystemColors.GradientActiveCaption)), outlineRect);
                }
                else
                {
                    g.DrawRectangle(new Pen(Color.FromArgb(120, SystemColors.ActiveBorder)), outlineRectInner);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(80, SystemColors.GradientInactiveCaption)), outlineRect);
                }
            }
            else
            {
                if (mouseOver)
                {
                    g.DrawRectangle(new Pen(Color.FromArgb(120, SystemColors.ActiveBorder)), outlineRectInner);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(80, SystemColors.ActiveCaption)), outlineRect);
                }
            }

            g.DrawIcon(icon, x + itemWidth / 2 - icon.Width / 2, y);
            // 搜索模式下命中条目用强调色标记，其余保持常规双色阴影文字
            Color textMain = EntryTextColor();
            string keyword = SearchText;
            if (!string.IsNullOrEmpty(keyword))
                textMain = Color.FromArgb(255, 130, 200, 255);
            g.DrawString(name, iconFont, new SolidBrush(Color.FromArgb(180, 15, 15, 15)), new RectangleF(textPosition.Move(shadowDist, shadowDist), textMaxSize), stringFormat);
            g.DrawString(name, iconFont, new SolidBrush(textMain), new RectangleF(textPosition, textMaxSize), stringFormat);
        }

        // 条目文字颜色：Mica 亮色主题下用深色文字，其余保持白色
        private Color EntryTextColor()
        {
            bool mica = WindowUtil.IsMicaMaterial(AppSettings.Instance.Backdrop);
            if (mica && !ModernMenuTheme.IsDark)
                return Color.FromArgb(15, 15, 15);
            return Color.White;
        }

        private void renameToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dialog = new EditDialog(Text);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                Text = dialog.NewName;
                fenceInfo.Name = Text;
                Refresh();
                Save();
            }
        }

        private void newFenceToolStripMenuItem_Click(object sender, EventArgs e)
        {
            FenceManager.Instance.CreateFence(Resources.NewFenceName);
        }

        #region 排序

        private readonly List<ToolStripMenuItem> sortItems = new List<ToolStripMenuItem>();

        private ToolStripMenuItem InsertBeforeSeparator(ToolStripMenuItem item)
        {
            int index = appContextMenu.Items.IndexOf(toolStripSeparator1);
            if (index >= 0)
                appContextMenu.Items.Insert(index, item);
            else
                appContextMenu.Items.Add(item);
            return item;
        }

        private void BuildSortMenu()
        {
            var sortMenu = new ToolStripMenuItem(Resources.SortMenu);
            AddSortItem(sortMenu, Resources.SortCustom, "custom");
            AddSortItem(sortMenu, Resources.SortByName, "name");
            AddSortItem(sortMenu, Resources.SortByType, "type");
            AddSortItem(sortMenu, Resources.SortByDate, "date");

            var ascending = new ToolStripMenuItem(Resources.SortAscending) { Checked = fenceInfo.SortAscending };
            ascending.Click += delegate
            {
                fenceInfo.SortAscending = !fenceInfo.SortAscending;
                ascending.Checked = fenceInfo.SortAscending;
                Save();
                Refresh();
            };
            sortMenu.DropDownItems.Add(new ToolStripSeparator());
            sortMenu.DropDownItems.Add(ascending);

            InsertBeforeSeparator(sortMenu);
        }

        private void AddSortItem(ToolStripDropDownItem parent, string label, string sortBy)
        {
            var item = new ToolStripMenuItem(label) { Checked = fenceInfo.SortBy == sortBy };
            item.Click += delegate
            {
                fenceInfo.SortBy = sortBy;
                foreach (var other in sortItems)
                    other.Checked = other == item;
                Save();
                Refresh();
            };
            sortItems.Add(item);
            parent.DropDownItems.Add(item);
        }

        // 当前应显示的条目（普通围栏来自持久化列表，门户围栏来自实时目录枚举；搜索词非空时过滤）
        private IEnumerable<FenceEntry> GetDisplayEntries()
        {
            List<FenceEntry> entries = IsPortal ? portalEntries : LoadFenceEntries();
            string keyword = SearchText;
            if (!string.IsNullOrEmpty(keyword))
            {
                var filtered = new List<FenceEntry>();
                foreach (var entry in entries)
                    if (entry.Name.IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0)
                        filtered.Add(entry);
                entries = filtered;
            }
            return SortEntries(entries);
        }

        private List<FenceEntry> LoadFenceEntries()
        {
            var entries = new List<FenceEntry>();
            foreach (var file in ActiveTab.Files)
            {
                var entry = FenceEntry.FromPath(file);
                if (entry != null)
                    entries.Add(entry);
            }
            return entries;
        }

        private List<FenceEntry> SortEntries(List<FenceEntry> entries)
        {
            int direction = fenceInfo.SortAscending ? 1 : -1;
            switch (fenceInfo.SortBy)
            {
                case "name":
                    entries.Sort(delegate(FenceEntry a, FenceEntry b)
                    {
                        return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase) * direction;
                    });
                    break;
                case "type":
                    entries.Sort(delegate(FenceEntry a, FenceEntry b)
                    {
                        if (a.Type != b.Type)
                            return (a.Type == EntryType.Folder ? -1 : 1) * direction;
                        return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase) * direction;
                    });
                    break;
                case "date":
                    entries.Sort(delegate(FenceEntry a, FenceEntry b)
                    {
                        return a.ModifiedTime.CompareTo(b.ModifiedTime) * direction;
                    });
                    break;
            }
            return entries;
        }

        #endregion

        #region 外观

        private readonly List<ToolStripMenuItem> opacityItems = new List<ToolStripMenuItem>();

        private void BuildAppearanceMenu()
        {
            var appearanceMenu = new ToolStripMenuItem(Resources.AppearanceMenu);

            var titleColor = new ToolStripMenuItem(Resources.TitleColor);
            titleColor.Click += delegate
            {
                using (var dialog = new ColorDialog())
                {
                    dialog.FullOpen = true;
                    dialog.Color = fenceInfo.TitleColorArgb == 0 ? Color.White : Color.FromArgb(fenceInfo.TitleColorArgb);
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        fenceInfo.TitleColorArgb = dialog.Color.ToArgb();
                        Save();
                        Refresh();
                    }
                }
            };
            appearanceMenu.DropDownItems.Add(titleColor);

            var opacityMenu = new ToolStripMenuItem(Resources.BackgroundOpacity);
            appearanceMenu.DropDownItems.Add(opacityMenu);
            AddOpacityItem(opacityMenu, Resources.OpacityLow, 38);
            AddOpacityItem(opacityMenu, Resources.OpacityMedium, 102);
            AddOpacityItem(opacityMenu, Resources.OpacityHigh, 178);
            AddOpacityItem(opacityMenu, Resources.OpacityFull, 255);
            UpdateOpacityChecks();

            var iconSizeMenu = new ToolStripMenuItem(Resources.IconSizeMenu);
            appearanceMenu.DropDownItems.Add(iconSizeMenu);
            AddIconSizeItem(iconSizeMenu, Resources.IconSizeSmall, 24);
            AddIconSizeItem(iconSizeMenu, Resources.IconSizeMedium, 32);
            AddIconSizeItem(iconSizeMenu, Resources.IconSizeLarge, 48);
            AddIconSizeItem(iconSizeMenu, Resources.IconSizeXL, 64);
            UpdateIconSizeChecks();

            // 条目间距（水平/垂直分别可调）
            var spacingH = new ToolStripMenuItem(Resources.AppearanceSpacingH);
            AddSpacingItems(spacingH, true);
            var spacingV = new ToolStripMenuItem(Resources.AppearanceSpacingV);
            AddSpacingItems(spacingV, false);
            appearanceMenu.DropDownItems.Add(spacingH);
            appearanceMenu.DropDownItems.Add(spacingV);

            var reset = new ToolStripMenuItem(Resources.ResetAppearance);
            reset.Click += delegate
            {
                fenceInfo.TitleColorArgb = 0;
                fenceInfo.BackgroundOpacity = 100;
                fenceInfo.ItemSpacingX = 6;
                fenceInfo.ItemSpacingY = 6;
                UpdateOpacityChecks();
                InitScale();
                Save();
                Refresh();
            };
            appearanceMenu.DropDownItems.Add(new ToolStripSeparator());
            appearanceMenu.DropDownItems.Add(reset);

            InsertBeforeSeparator(appearanceMenu);
        }

        private void AddOpacityItem(ToolStripDropDownItem parent, string label, int alpha)
        {
            var item = new ToolStripMenuItem(label) { Tag = alpha };
            item.Click += delegate
            {
                fenceInfo.BackgroundOpacity = alpha;
                UpdateOpacityChecks();
                Save();
                Refresh();
            };
            opacityItems.Add(item);
            parent.DropDownItems.Add(item);
        }

        // 勾选与当前不透明度最接近的预设
        private void UpdateOpacityChecks()
        {
            int[] presets = { 38, 102, 178, 255 };
            int nearest = presets[0];
            foreach (int preset in presets)
                if (Math.Abs(preset - fenceInfo.BackgroundOpacity) < Math.Abs(nearest - fenceInfo.BackgroundOpacity))
                    nearest = preset;
            foreach (var item in opacityItems)
                item.Checked = (int)item.Tag == nearest;
        }

        private readonly List<ToolStripMenuItem> iconSizeItems = new List<ToolStripMenuItem>();

        private void AddIconSizeItem(ToolStripDropDownItem parent, string label, int size)
        {
            var item = new ToolStripMenuItem(label) { Tag = size };
            item.Click += delegate
            {
                iconLogicalSize = size;
                fenceInfo.IconSizeLogical = size;
                InitScale();
                UpdateIconSizeChecks();
                Save();
                Refresh();
            };
            iconSizeItems.Add(item);
            parent.DropDownItems.Add(item);
        }

        private void UpdateIconSizeChecks()
        {
            foreach (var item in iconSizeItems)
                item.Checked = (int)item.Tag == iconLogicalSize;
        }

        // 间距预设：紧凑 2 / 标准 6 / 宽松 12（DPI 缩放前像素）
        private readonly List<ToolStripMenuItem> spacingItems = new List<ToolStripMenuItem>();

        private void AddSpacingItems(ToolStripDropDownItem parent, bool horizontal)
        {
            foreach (var pair in new[] { (Resources.SpacingCompact, 2), (Resources.SpacingStandard, 6), (Resources.SpacingLoose, 12) })
            {
                var item = new ToolStripMenuItem(pair.Item1) { Tag = pair.Item2, Name = horizontal ? "H" : "V" };
                item.Click += delegate
                {
                    if (horizontal)
                        fenceInfo.ItemSpacingX = pair.Item2;
                    else
                        fenceInfo.ItemSpacingY = pair.Item2;
                    InitScale();
                    UpdateSpacingChecks();
                    Save();
                    Refresh();
                };
                spacingItems.Add(item);
                parent.DropDownItems.Add(item);
            }
            UpdateSpacingChecks();
        }

        private void UpdateSpacingChecks()
        {
            foreach (var item in spacingItems)
            {
                int value = (int)item.Tag;
                bool horizontal = item.Name == "H";
                item.Checked = value == (horizontal ? fenceInfo.ItemSpacingX : fenceInfo.ItemSpacingY);
            }
        }

        #endregion

        #region 文件夹门户

        private ToolStripMenuItem portalConvertItem;
        private ToolStripMenuItem portalChangeItem;
        private ToolStripMenuItem portalRemoveItem;
        private ToolStripMenuItem portalUpItem;

        private void BuildPortalMenu()
        {
            var portalMenu = new ToolStripMenuItem(Resources.PortalMenu);

            portalConvertItem = new ToolStripMenuItem(Resources.PortalConvert);
            portalConvertItem.Click += delegate { PickPortalFolder(); };

            portalChangeItem = new ToolStripMenuItem(Resources.PortalChange);
            portalChangeItem.Click += delegate { PickPortalFolder(); };

            portalRemoveItem = new ToolStripMenuItem(Resources.PortalRemove);
            portalRemoveItem.Click += delegate { SetPortal(null); };

            portalUpItem = new ToolStripMenuItem(Resources.PortalUp);
            portalUpItem.Click += delegate
            {
                var parent = Directory.GetParent(fenceInfo.PortalPath);
                if (parent != null)
                    SetPortal(parent.FullName);
            };

            portalMenu.DropDownItems.AddRange(new ToolStripItem[]
            {
                portalConvertItem,
                portalChangeItem,
                portalRemoveItem,
                new ToolStripSeparator(),
                portalUpItem
            });

            InsertBeforeSeparator(portalMenu);
        }

        private void PickPortalFolder()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.ShowNewFolderButton = false;
                if (IsPortal)
                    dialog.SelectedPath = fenceInfo.PortalPath;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    SetPortal(dialog.SelectedPath);
            }
        }

        // 设置/切换/取消门户围栏
        private void SetPortal(string path)
        {
            StopPortalWatcher();
            portalUnavailable = false;
            scrollOffset = 0;   // 目录切换后从头显示，防内容变少时残留偏移导致空白
            if (string.IsNullOrEmpty(path))
            {
                fenceInfo.PortalPath = null;
                portalEntries = new List<FenceEntry>();
            }
            else
            {
                fenceInfo.PortalPath = path;
                StartPortalWatcher(path);
                RefreshPortalEntries();
            }
            Save();
            Refresh();
        }

        private void RefreshPortalEntries()
        {
            try
            {
                var entries = new List<FenceEntry>();
                foreach (var entryPath in Directory.GetFileSystemEntries(fenceInfo.PortalPath))
                {
                    var entry = FenceEntry.FromPath(entryPath);
                    if (entry != null)
                        entries.Add(entry);
                }
                portalEntries = entries;
                portalUnavailable = false;
            }
            catch
            {
                // 目录不可用（被删除/无权限）时显示占位提示
                portalEntries = new List<FenceEntry>();
                portalUnavailable = true;
            }
            Invalidate();
        }

        private void StartPortalWatcher(string path)
        {
            EnsurePortalTimer();
            try
            {
                var watcher = new FileSystemWatcher(path)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                    IncludeSubdirectories = false
                };
                watcher.Created += delegate { SchedulePortalRefresh(); };
                watcher.Deleted += delegate { SchedulePortalRefresh(); };
                watcher.Renamed += delegate { SchedulePortalRefresh(); };
                watcher.Changed += delegate { SchedulePortalRefresh(); };
                watcher.Error += delegate
                {
                    // 监视器失效（目录被删除等）时停止并标记不可用
                    try
                    {
                        if (IsDisposed || !IsHandleCreated)
                            return;
                        BeginInvoke(new Action(delegate
                        {
                            StopPortalWatcher();
                            portalUnavailable = true;
                            portalEntries = new List<FenceEntry>();
                            Invalidate();
                        }));
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                };
                portalWatcher = watcher;
                watcher.EnableRaisingEvents = true;
            }
            catch
            {
                // 个别目录（网络/云盘）不支持监视，依靠进入围栏时手动刷新兜底
                portalWatcher = null;
            }
        }

        private void EnsurePortalTimer()
        {
            if (portalRefreshTimer != null)
                return;
            portalRefreshTimer = new System.Windows.Forms.Timer { Interval = 300 };
            portalRefreshTimer.Tick += delegate
            {
                portalRefreshTimer.Stop();
                if (IsPortal)
                    RefreshPortalEntries();
            };
        }

        // 文件系统监视回调来自线程池线程，防抖后回到 UI 线程刷新
        private void SchedulePortalRefresh()
        {
            try
            {
                if (IsDisposed || !IsHandleCreated)
                    return;
                if (InvokeRequired)
                {
                    BeginInvoke(new Action(SchedulePortalRefresh));
                    return;
                }
                portalRefreshTimer.Stop();
                portalRefreshTimer.Start();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void StopPortalWatcher()
        {
            if (portalWatcher != null)
            {
                portalWatcher.EnableRaisingEvents = false;
                portalWatcher.Dispose();
                portalWatcher = null;
            }
            if (portalRefreshTimer != null)
                portalRefreshTimer.Stop();
        }

        #endregion

        #region 自动归位

        private ToolStripMenuItem autoRuleMenu;
        private ToolStripMenuItem autoRuleEnableItem;
        private readonly List<ToolStripMenuItem> autoRulePresetItems = new List<ToolStripMenuItem>();

        // 预设规则（标签 → 分号分隔扩展名）
        private static readonly string[][] AutoRulePresets = new[]
        {
            new[] { "Documents", ".doc;.docx;.xls;.xlsx;.ppt;.pptx;.pdf;.txt;.md;.rtf" },
            new[] { "Images",    ".jpg;.jpeg;.png;.gif;.bmp;.webp;.svg;.heic;.ico" },
            new[] { "Music",     ".mp3;.wav;.flac;.aac;.ogg;.m4a;.wma" },
            new[] { "Videos",    ".mp4;.mkv;.avi;.mov;.wmv;.webm;.m4v" },
            new[] { "Archives",  ".zip;.rar;.7z;.tar;.gz;.iso" }
        };

        private void BuildAutoRuleMenu()
        {
            autoRuleMenu = new ToolStripMenuItem(Resources.AutoRuleMenu);

            autoRuleEnableItem = new ToolStripMenuItem(Resources.AutoRuleEnable)
            {
                CheckOnClick = true,
                Checked = fenceInfo.AutoRule != null && fenceInfo.AutoRule.Enabled
            };
            autoRuleEnableItem.Click += delegate
            {
                EnsureAutoRule();
                fenceInfo.AutoRule.Enabled = autoRuleEnableItem.Checked;
                Save();
            };
            autoRuleMenu.DropDownItems.Add(autoRuleEnableItem);
            autoRuleMenu.DropDownItems.Add(new ToolStripSeparator());

            foreach (var preset in AutoRulePresets)
            {
                var item = new ToolStripMenuItem(Resources.ResourceManager.GetString("AutoRule" + preset[0])) { Tag = preset[1] };
                item.Click += delegate
                {
                    EnsureAutoRule();
                    fenceInfo.AutoRule.Pattern = (string)item.Tag;
                    fenceInfo.AutoRule.Enabled = true;
                    autoRuleEnableItem.Checked = true;
                    UpdateAutoRuleChecks();
                    Save();
                };
                autoRulePresetItems.Add(item);
                autoRuleMenu.DropDownItems.Add(item);
            }

            var customItem = new ToolStripMenuItem(Resources.AutoRuleCustom);
            customItem.Click += delegate
            {
                EnsureAutoRule();
                var dialog = new EditDialog(fenceInfo.AutoRule.Pattern);
                dialog.Text = Resources.AutoRuleCustomTitle;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    fenceInfo.AutoRule.Pattern = dialog.NewName.Trim().ToLowerInvariant();
                    fenceInfo.AutoRule.Enabled = fenceInfo.AutoRule.Pattern.Length > 0;
                    autoRuleEnableItem.Checked = fenceInfo.AutoRule.Enabled;
                    UpdateAutoRuleChecks();
                    Save();
                }
            };
            autoRuleMenu.DropDownItems.Add(customItem);

            InsertBeforeSeparator(autoRuleMenu);
        }

        private void EnsureAutoRule()
        {
            if (fenceInfo.AutoRule == null)
                fenceInfo.AutoRule = new AutoRuleInfo();
        }

        private void UpdateAutoRuleChecks()
        {
            string current = fenceInfo.AutoRule != null ? fenceInfo.AutoRule.Pattern.Trim() : "";
            foreach (var item in autoRulePresetItems)
                item.Checked = string.Equals((string)item.Tag, current, StringComparison.OrdinalIgnoreCase);
        }

        #endregion

        #region 桌面分页

        private ToolStripMenuItem pageMenu;

        private void BuildPageMenu()
        {
            pageMenu = new ToolStripMenuItem(Resources.PageMenu);
            pageMenu.DropDownOpening += delegate { RebuildPageMenuItems(); };
            InsertBeforeSeparator(pageMenu);
        }

        // 下拉时按当前页列表重建（页可被托盘动态增删）
        private void RebuildPageMenuItems()
        {
            pageMenu.DropDownItems.Clear();
            var pages = AppSettings.Instance.Pages;
            for (int i = 0; i < pages.Count; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(pages[i]) { Checked = fenceInfo.Page == index };
                item.Click += delegate
                {
                    fenceInfo.Page = index;
                    Save();
                    Program.ApplyPageVisibility();
                };
                pageMenu.DropDownItems.Add(item);
            }
        }

        /// <summary>外部（托盘删除页）把围栏移到指定页并落盘。</summary>
        public void SetPage(int page)
        {
            fenceInfo.Page = page;
            Save();
        }

        #endregion

        #region 标签页

        private ToolStripMenuItem tabMenuItem;
        private ToolStripMenuItem tabNewItem;
        private ToolStripMenuItem tabRenameItem;
        private ToolStripMenuItem tabDeleteItem;

        private void BuildTabMenu()
        {
            tabMenuItem = new ToolStripMenuItem(Resources.TabMenu);

            tabNewItem = new ToolStripMenuItem(Resources.TabNew);
            tabNewItem.Click += delegate
            {
                fenceInfo.Tabs.Add(new FenceTabInfo { Name = Resources.TabDefaultName + " " + (fenceInfo.Tabs.Count + 1) });
                fenceInfo.ActiveTabIndex = fenceInfo.Tabs.Count - 1;
                scrollOffset = 0;
                Save();
                Refresh();
            };

            tabRenameItem = new ToolStripMenuItem(Resources.TabRename);
            tabRenameItem.Click += delegate
            {
                var dialog = new EditDialog(ActiveTab.Name);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    ActiveTab.Name = dialog.NewName;
                    Save();
                    Refresh();
                }
            };

            tabDeleteItem = new ToolStripMenuItem(Resources.TabDelete);
            tabDeleteItem.Click += delegate
            {
                if (fenceInfo.Tabs.Count <= 1)
                    return;
                if (MessageBox.Show(this, Resources.TabDeleteConfirm, Resources.TabMenu, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                fenceInfo.Tabs.RemoveAt(fenceInfo.ActiveTabIndex);
                fenceInfo.ActiveTabIndex = 0;
                scrollOffset = 0;
                Save();
                Refresh();
            };

            tabMenuItem.DropDownItems.AddRange(new ToolStripItem[] { tabNewItem, tabRenameItem, tabDeleteItem });
            InsertBeforeSeparator(tabMenuItem);
        }

        // 绘制标签条并缓存各标签的命中区域
        private void DrawTabStrip(Graphics g)
        {
            int tabs = fenceInfo.Tabs.Count;
            int tabWidth = Math.Min(ScalePixels(110, dpiScale), Math.Max(40, (Width - 2 * itemPadding) / tabs));
            int x = itemPadding;
            int y = titleHeight + 2;
            int height = tabBarHeight - 4;
            Color textColor = EntryTextColor();
            for (int i = 0; i < tabs; i++)
            {
                var rect = new Rectangle(x, y, tabWidth, height);
                bool active = i == fenceInfo.ActiveTabIndex;
                using (GraphicsPath path = RoundedRect(rect, 4))
                using (SolidBrush brush = new SolidBrush(active ? Color.FromArgb(70, Color.White) : Color.FromArgb(30, Color.White)))
                    g.FillPath(brush, path);

                string label = fenceInfo.Tabs[i].Name;
                if (string.IsNullOrEmpty(label))
                    label = Text;
                var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
                g.DrawString(label, iconFont, new SolidBrush(active ? textColor : Color.FromArgb(150, textColor)), rect, format);

                tabRects.Add(rect);
                x += tabWidth + ScalePixels(4, dpiScale);
            }
        }

        private int HitTestTab(Point location)
        {
            for (int i = 0; i < tabRects.Count; i++)
                if (tabRects[i].Contains(location))
                    return i;
            return -1;
        }

        #endregion

        #region 语言菜单

        private ToolStripMenuItem languageToolStripMenuItem;
        private readonly List<ToolStripMenuItem> languageItems = new List<ToolStripMenuItem>();

        // 语言设置在启动时应用（CurrentUICulture），窗体在构造时读取本地化字符串，因此切换需要重启
        private void BuildLanguageMenu()
        {
            languageToolStripMenuItem = new ToolStripMenuItem(Resources.LanguageMenu);

            AddLanguageItem(Resources.LanguageSystem, "auto");
            AddLanguageItem("English", "en");
            AddLanguageItem("简体中文", "zh-CN");

            int index = appContextMenu.Items.IndexOf(toolStripSeparator1);
            if (index >= 0)
                appContextMenu.Items.Insert(index, languageToolStripMenuItem);
            else
                appContextMenu.Items.Add(languageToolStripMenuItem);
        }

        private void AddLanguageItem(string label, string language)
        {
            var item = new ToolStripMenuItem(label)
            {
                Checked = AppSettings.Instance.Language == language
            };
            item.Click += delegate
            {
                ChangeLanguage(language);
            };
            languageItems.Add(item);
            languageToolStripMenuItem.DropDownItems.Add(item);
        }

        private void ChangeLanguage(string language)
        {
            if (AppSettings.Instance.Language == language)
                return;

            if (MessageBox.Show(this, Resources.LanguageRestartPrompt, Resources.LanguageRestartTitle,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            AppSettings.Instance.Language = language;
            AppSettings.Instance.Save();

            Program.RestartApplication();
        }

        #endregion

        // 外部删除条目文件后的自动重绘：门户已有 FileSystemWatcher，普通围栏
        // 条目为静态引用，外部删除不会触发任何事件——用轻量定时器周期检查
        // 引用的有效性（若干次文件状态查询，开销可忽略），发现失效即重绘
        private Timer entryValidityTimer;
        private bool lastAllValid = true;

        private void StartEntryValidityTimer()
        {
            entryValidityTimer = new Timer { Interval = 5000 };
            entryValidityTimer.Tick += delegate
            {
                if (IsPortal || Disposing || IsDisposed)
                    return;
                var files = ActiveTab.Files;
                bool allValid = true;
                foreach (var file in files)
                {
                    if (!File.Exists(file) && !Directory.Exists(file))
                    {
                        allValid = false;
                        break;
                    }
                }
                if (allValid != lastAllValid)
                {
                    lastAllValid = allValid;
                    Invalidate();
                }
            };
            entryValidityTimer.Start();
        }

        private void FenceWindow_FormClosed(object sender, FormClosedEventArgs e)
        {
            if (entryValidityTimer != null)
            {
                entryValidityTimer.Stop();
                entryValidityTimer.Dispose();
                entryValidityTimer = null;
            }

            foreach (var qm in quickMenus)
            {
                try { qm.Dispose(); } catch { }
            }
            quickMenus.Clear();

            // 退出前冲刷节流中的位置/尺寸保存
            throttledMove.Flush();
            throttledResize.Flush();

            StopPortalWatcher();
            if (portalRefreshTimer != null)
                portalRefreshTimer.Dispose();

            if (Application.OpenForms.Count == 0)
                Application.Exit();
        }

        private readonly object saveLock = new object();
        private void Save()
        {
            // 围栏已移除，或正因恢复布局退出（磁盘上已是导入的新布局）时禁止写回
            if (removed || Program.SuppressLayoutSave)
                return;
            lock (saveLock)
            {
                FenceManager.Instance.UpdateFence(fenceInfo);
            }
        }

        private void FenceWindow_LocationChanged(object sender, EventArgs e)
        {
            throttledMove.Run(() =>
            {
                fenceInfo.PosX = Location.X;
                fenceInfo.PosY = Location.Y;
                Save();
            });
        }

        private void lockedToolStripMenuItem_Click(object sender, EventArgs e)
        {
            fenceInfo.Locked = lockedToolStripMenuItem.Checked;
            Save();
        }

        private void FenceWindow_Load(object sender, EventArgs e)
        {

        }

        private void titleSizeToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var dialog = new HeightDialog(fenceInfo.TitleHeight);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                fenceInfo.TitleHeight = dialog.TitleHeight;
                logicalTitleHeight = dialog.TitleHeight;
                titleHeight = LogicalToDeviceUnits(logicalTitleHeight);
                ReloadFonts();
                Minify();
                if (isMinified)
                {
                    Height = titleHeight;
                }
                Refresh();
                Save();
            }
        }

        private void FenceWindow_MouseClick(object sender, MouseEventArgs e)
        {
            // 左键点击标题栏：搜索图标进入搜索；搜索模式下 × 退出
            if (e.Button == MouseButtons.Left && e.Y < titleHeight && !lockedToolStripMenuItem.Checked)
            {
                UpdateSearchRects();
                if (!searchMode && searchIconRect.Contains(e.Location))
                {
                    EnterSearchMode();
                    return;
                }
                if (searchMode && searchClearRect.Contains(e.Location))
                {
                    ExitSearchMode();
                    return;
                }
            }

            // 左键点击标签条切换标签页
            if (e.Button == MouseButtons.Left && HasMultipleTabs)
            {
                int tab = HitTestTab(e.Location);
                if (tab >= 0 && tab != fenceInfo.ActiveTabIndex)
                {
                    fenceInfo.ActiveTabIndex = tab;
                    scrollOffset = 0;
                    Save();
                    Refresh();
                    return;
                }
            }

            if (e.Button != MouseButtons.Right)
                return;

            if (hoveringItem != null && !ModifierKeys.HasFlag(Keys.Shift))
            {
                // 非前台窗口上的菜单会被系统立即关闭，先抢前台
                SetForegroundWindow(Handle);

                // 外壳菜单枚举需 1~2 秒（加载全部第三方扩展），同步等待右键会明显卡顿。
                // 立即弹出轻量常用菜单，同时后台枚举完整外壳菜单，就绪后替换显示。
                string item = hoveringItem;
                Point at = MousePosition;
                // 释放上一次的占位菜单（Show 异步存活的特性使然，只能延迟清理）
            foreach (var old in quickMenus)
            {
                try { old.Dispose(); } catch { }
            }
            quickMenus.Clear();
            var quick = BuildQuickMenu(item, at);
                pendingShellMenuPaths = new[] { item };
                pendingShellMenuPoint = at;
                pendingShellMenuGeneration++;
                int generation = pendingShellMenuGeneration;
                quick.Closed += delegate
                {
                    // 占位菜单被关闭（点了命令/按了 Esc/点了别处）后丢弃后台结果，
                    // 避免几秒后突然弹出一份过时菜单
                    if (pendingShellMenuGeneration == generation)
                        pendingShellMenuPaths = null;
                };
                quick.Show(this, PointToClient(at));

                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    ShellMenuInterop.IContextMenu contextMenu = ModernContextMenu.BeginBuild(
                        new[] { item }, false, out var shellItems, out string workingDir);
                    try
                    {
                        // 是否替换只在 UI 线程判定（后台线程的检查存在竞态窗口）：
                        // 占位菜单已关闭（generation 不匹配）时在这里释放 COM 对象
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (pendingShellMenuGeneration != generation || !IsHandleCreated || IsDisposed)
                            {
                                ModernContextMenu.CancelBuild(contextMenu);
                                return;
                            }
                            pendingShellMenuPaths = null;
                            ModernContextMenu.ShowBuilt(this, contextMenu, shellItems, workingDir, at);
                        });
                    }
                    catch (ObjectDisposedException)
                    {
                        ModernContextMenu.CancelBuild(contextMenu);
                    }
                    catch (InvalidOperationException)
                    {
                        ModernContextMenu.CancelBuild(contextMenu);
                    }
                });
            }
            else
            {
                appContextMenu.Show(this, e.Location);
            }
        }

        // 占位菜单期间的右键请求：非 null 表示后台枚举结果仍待显示
        private string[] pendingShellMenuPaths;
        private Point pendingShellMenuPoint;
        private int pendingShellMenuGeneration;

        // 轻量常用菜单：零外壳扩展加载，几十毫秒内弹出
        private ContextMenuStrip BuildQuickMenu(string path, Point at)
        {
            var menu = new ContextMenuStrip();
            var openItem = new ToolStripMenuItem(Resources.QuickMenuOpen);
            openItem.Click += delegate { try { Process.Start(path); } catch { } };
            var exploreItem = new ToolStripMenuItem(Resources.QuickMenuOpenFolder);
            exploreItem.Click += delegate
            {
                try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
            };
            var copyPathItem = new ToolStripMenuItem(Resources.QuickMenuCopyPath);
            copyPathItem.Click += delegate
            {
                try { Clipboard.SetText(path); } catch { }
            };
            menu.Items.AddRange(new ToolStripItem[] { openItem, exploreItem, copyPathItem });
            ModernMenuTheme.Apply(menu);
            quickMenus.Add(menu);
            return menu;
        }

        private readonly List<ContextMenuStrip> quickMenus = new List<ContextMenuStrip>();

        private void FenceWindow_MouseWheel(object sender, MouseEventArgs e)
        {
            if (scrollHeight < 1)
            {
                // 内容不足一屏：清除历史残留偏移（否则围栏会一直显示空白）
                scrollOffset = 0;
                Invalidate();
                return;
            }

            scrollOffset -= Math.Sign(e.Delta) * 10;
            if (scrollOffset < 0)
                scrollOffset = 0;
            if (scrollOffset > scrollHeight)
                scrollOffset = scrollHeight;

            Invalidate();
        }

        private void ThumbnailProvider_IconThumbnailLoaded(object sender, EventArgs e)
        {
            Invalidate();
        }

        // 隐私模式：用低对比圆角占位块替代真实条目
        private void DrawPrivacyPlaceholders(Graphics g, int entriesTop)
        {
            int rowHeight = itemHeight + itemGapY;
            int rows = Math.Max(1, (Height - entriesTop) / rowHeight);
            int columns = Math.Max(1, Width / (itemWidth + itemGapX));
            int index = 0;
            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < columns; col++)
                {
                    int width = itemWidth - (index % 3) * (itemWidth / 6);   // 交错宽度模拟条目排布
                    var rect = new Rectangle(itemPadding + col * (itemWidth + itemGapX), entriesTop + itemPadding + row * rowHeight, width, iconSize + textHeight / 2);
                    using (GraphicsPath path = RoundedRect(rect, 4))
                    using (SolidBrush brush = new SolidBrush(Color.FromArgb(28, Color.White)))
                        g.FillPath(brush, path);
                    index++;
                }
            }
        }

        // 右键条目弹出系统菜单前必须保证围栏为前台窗口，否则
        // TrackPopupMenu 会被系统立即关闭（表现为菜单无法弹出）
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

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

        // 拖回本围栏：按落点把条目移到新位置（仅自定义顺序有效）
        private void ReorderActiveTabItem(string path, Point dropPoint)
        {
            if (fenceInfo.SortBy != "custom" || string.IsNullOrEmpty(path))
                return;
            var files = ActiveTab.Files;
            files.Remove(path);
            int index = HitTestItemIndex(dropPoint, files.Count);
            files.Insert(index, path);
            Save();
            Refresh();
        }

        // 计算落点对应的插入索引（与绘制布局同一套网格算法）
        private int HitTestItemIndex(Point dropPoint, int count)
        {
            int entriesTop = titleHeight + EntriesTopOffset;
            int columns = Math.Max(1, (Width - itemPadding) / (itemWidth + itemGapX));
            int col = Math.Max(0, (dropPoint.X - itemPadding) / (itemWidth + itemGapX));
            int row = Math.Max(0, (dropPoint.Y - entriesTop - itemPadding) / (itemHeight + itemGapY));
            int index = row * columns + col;
            if (index > count)
                index = count;
            return index;
        }

        private bool ItemExists(string path)
        {
            return File.Exists(path) || Directory.Exists(path);
        }
    }

}

