using NoFences.Model;
using NoFences.Properties;
using NoFences.Util;
using NoFences.Win32;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace NoFences
{
    static class Program
    {
        private static NotifyIcon trayIcon;
        private static ToolStripMenuItem trayToggleButton;
        private static ToolStripMenuItem trayAutoStartItem;
        private static HotkeyWindow hotkeyWindow;
        private static System.Windows.Forms.Timer privacyTimer;
        private static bool privacyMasked;

        /// <summary>隐私遮罩是否生效（FenceWindow 绘制时读取）。</summary>
        public static bool PrivacyMasked
        {
            get { return privacyMasked; }
        }

        /// <summary>恢复布局后重启退出期间为 true：围栏关闭冲刷不得把旧布局写回磁盘。</summary>
        public static bool SuppressLayoutSave { get; set; }

        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            //allows the context menu to be in dark mode
            //inherits from the system settings
            WindowUtil.SetPreferredAppMode(1);

            AppSettings.Load();
            AppSettings.ApplyCulture();

            using (var mutex = new Mutex(true, "No_fences", out var createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        // 重启中的实例退出时会释放互斥体；稍等片刻
                        if (mutex.WaitOne(TimeSpan.FromSeconds(5)))
                            createdNew = true;
                    }
                    catch (AbandonedMutexException)
                    {
                        createdNew = true;   // 前任属主已死亡，互斥体归我们所有
                    }
                }

                if (createdNew)
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);

                    FenceManager.Instance.LoadFences();
                    if (Application.OpenForms.Count == 0)
                        FenceManager.Instance.CreateFence(Resources.FirstFenceName);

                    CreateTrayIcon();
                    StartPrivacyMonitor();

                    hotkeyWindow = new HotkeyWindow();
                    hotkeyWindow.HotkeyPressed += delegate { ToggleAllFences(); };
                    hotkeyWindow.PeekPressed += delegate { TogglePeek(); };
                    bool showHideRegistered = hotkeyWindow.Register(HotkeyWindow.ShowHideHotkeyId, AppSettings.Instance.ShowHideHotkey);
                    bool peekRegistered = hotkeyWindow.Register(HotkeyWindow.PeekHotkeyId, AppSettings.Instance.PeekHotkey);
                    NotifyHotkeyFailure(showHideRegistered, peekRegistered);
                    hotkeyWindow.CommandReceived += delegate(int command)
                    {
                        if (command == DesktopInteraction.CommandToggleFences)
                            ToggleAllFences();
                        else if (command == DesktopInteraction.CommandCreateFence)
                        {
                            Rectangle bounds = DesktopInteraction.TakePendingRectangle();
                            if (bounds.Width > 0)
                                FenceManager.Instance.CreateFence(Resources.NewFenceName, bounds);
                        }
                    };
                    DesktopInteraction.Install(hotkeyWindow.Handle);

                    Application.ApplicationExit += delegate
                    {
                        DesktopInteraction.Uninstall();
                        if (hotkeyWindow != null)
                        {
                            hotkeyWindow.Unregister();
                            hotkeyWindow = null;
                        }
                        if (trayIcon != null)
                        {
                            trayIcon.Visible = false;
                            trayIcon.Dispose();
                            trayIcon = null;
                        }
                    };

                    Application.Run();
                }
            }
        }

        #region 托盘与全局切换

        // 热键注册失败时用托盘气泡提示（被占用是常见原因，静默会让用户以为功能坏了）
        private static void NotifyHotkeyFailure(bool showHideRegistered, bool peekRegistered)
        {
            if (showHideRegistered && peekRegistered)
                return;
            string failed = null;
            if (!showHideRegistered)
                failed = AppSettings.Instance.ShowHideHotkey;
            if (!peekRegistered)
                failed = failed == null ? AppSettings.Instance.PeekHotkey : failed + "、" + AppSettings.Instance.PeekHotkey;
            if (trayIcon != null)
                trayIcon.ShowBalloonTip(4000, "NoFences", string.Format(Resources.HotkeyRegisterFailed, failed), ToolTipIcon.Warning);
        }

        private static void CreateTrayIcon()
        {
            var trayMenu = new ContextMenuStrip();

            trayToggleButton = new ToolStripMenuItem(Resources.TrayHideAll);
            trayToggleButton.Click += delegate { ToggleAllFences(); };

            var peekItem = new ToolStripMenuItem(Resources.PeekItem);
            peekItem.Click += delegate { TogglePeek(); };

            var quickHideItem = new ToolStripMenuItem(Resources.QuickHideToggle) { CheckOnClick = true, Checked = AppSettings.Instance.QuickHideOnDesktopDoubleClick };
            quickHideItem.Click += delegate
            {
                AppSettings.Instance.QuickHideOnDesktopDoubleClick = quickHideItem.Checked;
                AppSettings.Instance.Save();
            };

            // 桌面双击检测间隔（调小可减少误触发的围栏隐藏）
            var intervalMenu = new ToolStripMenuItem(Resources.DoubleClickIntervalMenu);
            AddIntervalItem(intervalMenu, Resources.DoubleClickIntervalFast, 200);
            AddIntervalItem(intervalMenu, Resources.DoubleClickIntervalStandard, 300);
            AddIntervalItem(intervalMenu, Resources.DoubleClickIntervalSystem, 0);
            quickHideItem.DropDownItems.Add(intervalMenu);

            var dragCreateItem = new ToolStripMenuItem(Resources.DragCreateFence) { CheckOnClick = true, Checked = AppSettings.Instance.DragCreateFenceOnDesktop };
            dragCreateItem.Click += delegate
            {
                AppSettings.Instance.DragCreateFenceOnDesktop = dragCreateItem.Checked;
                AppSettings.Instance.Save();
            };

            var privacyItem = new ToolStripMenuItem(Resources.PrivacyModeItem) { CheckOnClick = true, Checked = AppSettings.Instance.PrivacyMode };
            privacyItem.Click += delegate
            {
                AppSettings.Instance.PrivacyMode = privacyItem.Checked;
                AppSettings.Instance.Save();
                UpdatePrivacyState();
            };

            var backdropMenu = new ToolStripMenuItem(Resources.BackdropMenu);
            var blurItem = new ToolStripMenuItem(Resources.BackdropBlur);
            var micaItem = new ToolStripMenuItem(Resources.BackdropMica);
            blurItem.Click += delegate { SetBackdrop("blur"); };
            micaItem.Click += delegate { SetBackdrop("mica"); };
            backdropMenu.DropDownItems.Add(blurItem);
            backdropMenu.DropDownItems.Add(micaItem);

            var backupItem = new ToolStripMenuItem(Resources.BackupLayout);
            backupItem.Click += delegate
            {
                using (var dialog = new SaveFileDialog { Filter = "Zip (*.zip)|*.zip", FileName = "NoFences-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip" })
                    if (dialog.ShowDialog() == DialogResult.OK)
                        LayoutBackup.Export(dialog.FileName);
            };

            var restoreItem = new ToolStripMenuItem(Resources.RestoreLayout);
            restoreItem.Click += delegate
            {
                using (var dialog = new OpenFileDialog { Filter = "Zip (*.zip)|*.zip" })
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                        return;
                    bool restored = false;
                    try
                    {
                        restored = LayoutBackup.Import(dialog.FileName);
                    }
                    catch
                    {
                        restored = false;
                    }
                    if (!restored)
                    {
                        MessageBox.Show(Resources.RestoreFailed, "NoFences", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    if (MessageBox.Show(Resources.RestoreRestart, "NoFences", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        // 磁盘上已是导入的新布局：退出冲刷不得用内存旧位置覆盖
                        Program.SuppressLayoutSave = true;
                        RestartApplication();
                    }
                }
            };

            trayAutoStartItem = new ToolStripMenuItem(Resources.TrayAutoStart) { CheckOnClick = true };
            trayAutoStartItem.Click += delegate { AutoStartUtil.SetEnabled(trayAutoStartItem.Checked); };

            var exitItem = new ToolStripMenuItem(Resources.TrayExit);
            exitItem.Click += delegate { Application.Exit(); };

            trayMenu.Items.AddRange(new ToolStripItem[]
            {
                trayToggleButton,
                peekItem,
                new ToolStripSeparator(),
                quickHideItem,
                dragCreateItem,
                privacyItem,
                backdropMenu,
                new ToolStripSeparator(),
                backupItem,
                restoreItem,
                new ToolStripSeparator(),
                trayAutoStartItem,
                new ToolStripSeparator(),
                exitItem
            });
            trayMenu.Opening += delegate
            {
                trayToggleButton.Text = AnyFenceVisible() ? Resources.TrayHideAll : Resources.TrayShowAll;
                trayAutoStartItem.Checked = AutoStartUtil.IsEnabled();
                quickHideItem.Checked = AppSettings.Instance.QuickHideOnDesktopDoubleClick;
                foreach (var item in intervalItems)
                    item.Checked = (int)item.Tag == AppSettings.Instance.QuickHideDoubleClickIntervalMs;
                dragCreateItem.Checked = AppSettings.Instance.DragCreateFenceOnDesktop;
                privacyItem.Checked = AppSettings.Instance.PrivacyMode;
                blurItem.Checked = !MicaEnabled();
                micaItem.Checked = MicaEnabled();
            };

            trayIcon = new NotifyIcon
            {
                Text = "NoFences",
                Icon = IconUtil.FolderLarge,
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            trayIcon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                    ToggleAllFences();
            };
        }

        private static readonly List<ToolStripMenuItem> intervalItems = new List<ToolStripMenuItem>();

        // 桌面双击间隔预设：快速 200 / 标准 300 / 跟随系统 0
        private static void AddIntervalItem(ToolStripDropDownItem parent, string label, int intervalMs)
        {
            var item = new ToolStripMenuItem(label) { Tag = intervalMs };
            item.Click += delegate
            {
                AppSettings.Instance.QuickHideDoubleClickIntervalMs = intervalMs;
                AppSettings.Instance.Save();
                UpdateIntervalChecks();
            };
            intervalItems.Add(item);
            parent.DropDownItems.Add(item);
        }

        private static void UpdateIntervalChecks()
        {
            foreach (var item in intervalItems)
                item.Checked = (int)item.Tag == AppSettings.Instance.QuickHideDoubleClickIntervalMs;
        }

        // 退出并重新启动应用（新实例会等待互斥体释放）
        public static void RestartApplication()
        {
            System.Diagnostics.Process.Start(Application.ExecutablePath);
            Application.Exit();
        }

        private static bool MicaEnabled()
        {
            return WindowUtil.IsMicaMaterial(AppSettings.Instance.Backdrop);
        }

        // 切换背景材质并立即作用于所有围栏
        private static void SetBackdrop(string backdrop)
        {
            AppSettings.Instance.Backdrop = backdrop;
            AppSettings.Instance.Save();
            foreach (Form form in Application.OpenForms)
            {
                FenceWindow fence = form as FenceWindow;
                if (fence != null)
                {
                    WindowUtil.ApplyBackdrop(fence.Handle, backdrop);
                    fence.Refresh();
                }
            }
        }

        private static bool AnyFenceVisible()
        {
            foreach (Form form in Application.OpenForms)
                if (form is FenceWindow && form.Visible)
                    return true;
            return false;
        }

        #region 隐私模式

        private static void StartPrivacyMonitor()
        {
            privacyTimer = new System.Windows.Forms.Timer { Interval = 500 };
            privacyTimer.Tick += delegate { UpdatePrivacyState(); };
            privacyTimer.Start();
            UpdatePrivacyState();
        }

        private static void UpdatePrivacyState()
        {
            bool masked = false;
            if (AppSettings.Instance.PrivacyMode)
            {
                // 前台窗口不属于桌面时进入遮罩态
                IntPtr foreground = WindowUtil.GetForegroundWindow();
                string className = WindowUtil.GetWindowClassName(foreground);
                bool desktopActive = foreground == WindowUtil.GetShellWindow() ||
                    className == "Progman" || className == "WorkerW" ||
                    className == "SysListView32" || className == "SHELLDLL_DefView";
                masked = !desktopActive;
            }
            if (masked == privacyMasked)
                return;
            privacyMasked = masked;
            foreach (Form form in Application.OpenForms)
            {
                FenceWindow fence = form as FenceWindow;
                if (fence != null)
                    fence.Refresh();
            }
        }

        #endregion

        // 全局切换所有围栏的可见性（托盘与热键共用）
        private static void ToggleAllFences()
        {
            bool anyVisible = AnyFenceVisible();
            foreach (Form form in Application.OpenForms)
            {
                FenceWindow fence = form as FenceWindow;
                if (fence == null)
                    continue;
                if (anyVisible)
                    fence.Hide();
                else
                    fence.Show();
            }
        }

        private static readonly List<Form> fencesHiddenBeforePeek = new List<Form>();
        private static bool peekActive;

        // Peek：把全部围栏临时置顶到普通窗口之上，再次触发恢复原层级与隐藏状态
        private static void TogglePeek()
        {
            peekActive = !peekActive;
            foreach (Form form in Application.OpenForms)
            {
                FenceWindow fence = form as FenceWindow;
                if (fence == null)
                    continue;
                if (peekActive)
                {
                    if (!fence.Visible)
                    {
                        fencesHiddenBeforePeek.Add(fence);
                        fence.Show();
                    }
                    WindowUtil.SetTopmost(fence.Handle, true);
                }
                else
                {
                    WindowUtil.SetTopmost(fence.Handle, false);
                }
            }
            if (!peekActive)
            {
                foreach (Form fence in fencesHiddenBeforePeek)
                    if (!fence.IsDisposed)
                        fence.Hide();
                fencesHiddenBeforePeek.Clear();
            }
        }

        #endregion
    }
}
