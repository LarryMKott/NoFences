using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NoFences.Win32
{
    /// <summary>
    /// 围栏条目的 Windows 11 风格右键菜单。Shell 经典 IContextMenu 接口承载全部
    /// 已安装命令（含第三方扩展），再由我们的主题渲染器绘制。当菜单包含只能
    /// 通过经典 TrackPopupMenu 正确绘制的自绘项时，TryShow 返回 false，
    /// 由调用方回退到 ShellContextMenu。
    /// </summary>
    public static class ModernContextMenu
    {
        // 上一次显示的外壳菜单：仅保留一个存活实例，显示新菜单时释放旧的
        // （连同其绑定的 IContextMenu COM 对象一起释放——菜单项的 Click 闭包
        // 引用该 COM 对象执行命令，绝不能在 TryShow 返回时提前 ReleaseComObject，
        // 否则点击菜单项时 RCW 已分离抛 InvalidComObjectException）
        private static ContextMenuStrip lastContextMenu;
        private static ShellMenuInterop.IContextMenu lastContextMenuCOM;

        public static bool TryShow(string[] paths, Point screenPoint, bool extendedVerbs)
        {
            return TryShow(null, paths, screenPoint, extendedVerbs);
        }

        // ---------- 异步构建 ----------
        // 完整外壳菜单枚举（QueryContextMenu 加载全部第三方扩展 + 子菜单惰性填充
        // + 位图转换）在 UI 线程同步执行时需要 1~2 秒，右键会明显卡顿。
        // 拆成 BeginBuild（后台线程枚举，返回句柄供 ShowBuilt 在 UI 线程显示）。

        /// <summary>后台枚举外壳菜单。返回非 null 表示成功（须配对调用 ShowBuilt）。</summary>
        internal static ShellMenuInterop.IContextMenu BeginBuild(string[] paths, bool extendedVerbs,
            out ShellMenuInterop.ShellMenuItemModel[] items, out string workingDirectory)
        {
            items = null;
            workingDirectory = null;
            if (paths == null || paths.Length == 0)
                return null;
            try
            {
                var contextMenu = ShellMenuInterop.BindContextMenu(paths);
                items = ShellMenuInterop.QueryMenuItems(contextMenu, paths, extendedVerbs);
                if (items == null || items.Length == 0)
                {
                    ReleaseContextMenu(contextMenu);
                    return null;
                }
                workingDirectory = Path.GetDirectoryName(paths[0]);
                return contextMenu;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>丢弃后台枚举结果（未显示的 COM 对象直接释放）。</summary>
        internal static void CancelBuild(ShellMenuInterop.IContextMenu contextMenu)
        {
            if (contextMenu != null && Marshal.IsComObject(contextMenu))
            {
                try { Marshal.ReleaseComObject(contextMenu); } catch { }
            }
        }

        /// <summary>在 UI 线程显示后台枚举好的菜单（带所有者，坐标为屏幕坐标）。</summary>
        internal static void ShowBuilt(Control owner, ShellMenuInterop.IContextMenu contextMenu,
            ShellMenuInterop.ShellMenuItemModel[] items, string workingDirectory, Point screenPoint)
        {
            ReleaseLastMenu();
            ContextMenuStrip menu = BuildMenu(items, contextMenu, workingDirectory, screenPoint);
            ModernMenuTheme.Apply(menu);
            lastContextMenu = menu;
            lastContextMenuCOM = contextMenu;
            if (owner != null)
                menu.Show(owner, owner.PointToClient(screenPoint));
            else
                menu.Show(screenPoint);
        }

        // owner：所有者控件（如围栏窗体）。带所有者显示可避免菜单因窗口未激活被系统立即关闭
        public static bool TryShow(Control owner, string[] paths, Point screenPoint, bool extendedVerbs)
        {
            if (paths == null || paths.Length == 0)
                return false;

            try
            {
                ShellMenuInterop.IContextMenu contextMenu = ShellMenuInterop.BindContextMenu(paths);
                ShellMenuInterop.ShellMenuItemModel[] items = ShellMenuInterop.QueryMenuItems(contextMenu, paths, extendedVerbs);
                if (items == null || items.Length == 0)
                {
                    ReleaseContextMenu(contextMenu);
                    return false;
                }

                string workingDirectory = Path.GetDirectoryName(paths[0]);
                // 注意：Show 是异步的，菜单与其 COM 对象必须在显示期间保持存活——
                // 若用 using 立即 Dispose，菜单窗口刚显示即被销毁（右键菜单无法弹出的根因）；
                // 也不能在 Closed 事件里 Dispose（激活切换时 WinForms 内部仍会访问它导致
                // ObjectDisposedException 崩溃），因此在显示新菜单时释放上一个
                ReleaseLastMenu();
                ContextMenuStrip menu = BuildMenu(items, contextMenu, workingDirectory, screenPoint);
                ModernMenuTheme.Apply(menu);
                lastContextMenu = menu;
                lastContextMenuCOM = contextMenu;
                if (owner != null)
                    // 带所有者显示，菜单不会被系统立即关闭；Show(Control, Point) 的
                    // 坐标是相对 owner 客户区的，需把屏幕坐标换算过去
                    menu.Show(owner, owner.PointToClient(screenPoint));
                else
                    menu.Show(screenPoint);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void ReleaseLastMenu()
        {
            if (lastContextMenu != null)
            {
                try { lastContextMenu.Dispose(); } catch { }
                lastContextMenu = null;
            }
            if (lastContextMenuCOM != null)
            {
                ReleaseContextMenu(lastContextMenuCOM);
                lastContextMenuCOM = null;
            }
        }

        private static void ReleaseContextMenu(ShellMenuInterop.IContextMenu contextMenu)
        {
            if (contextMenu != null && Marshal.IsComObject(contextMenu))
            {
                try { Marshal.ReleaseComObject(contextMenu); } catch { }
            }
        }

        private static ContextMenuStrip BuildMenu(ShellMenuInterop.ShellMenuItemModel[] items, ShellMenuInterop.IContextMenu contextMenu, string workingDirectory, Point invokePoint)
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            FillMenu(menu.Items, items, contextMenu, workingDirectory, invokePoint);
            return menu;
        }

        private static void FillMenu(ToolStripItemCollection target, ShellMenuInterop.ShellMenuItemModel[] items, ShellMenuInterop.IContextMenu contextMenu, string workingDirectory, Point invokePoint)
        {
            foreach (ShellMenuInterop.ShellMenuItemModel item in items)
            {
                if (item.Separator)
                {
                    target.Add(new ToolStripSeparator());
                    continue;
                }

                ToolStripMenuItem menuItem = new ToolStripMenuItem(item.Label != null ? item.Label : "");
                menuItem.Enabled = item.Enabled;
                menuItem.Checked = item.Checked;
                if (item.Icon != null)
                    menuItem.Image = item.Icon;

                if (item.SubItems != null && item.SubItems.Count > 0)
                {
                    ContextMenuStrip dropDown = new ContextMenuStrip();
                    ModernMenuTheme.Apply(dropDown);
                    FillMenu(dropDown.Items, item.SubItems.ToArray(), contextMenu, workingDirectory, invokePoint);
                    menuItem.DropDown = dropDown;
                }
                else
                {
                    uint idOffset = item.IdOffset;
                    menuItem.Click += delegate
                    {
                        ShellMenuInterop.InvokeMenuCommand(contextMenu, idOffset, invokePoint, workingDirectory);
                    };
                }

                target.Add(menuItem);
            }
        }
    }
}
