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
        public static bool TryShow(string[] paths, Point screenPoint, bool extendedVerbs)
        {
            if (paths == null || paths.Length == 0)
                return false;

            ShellMenuInterop.IContextMenu contextMenu = null;
            try
            {
                contextMenu = ShellMenuInterop.BindContextMenu(paths);
                ShellMenuInterop.ShellMenuItemModel[] items = ShellMenuInterop.QueryMenuItems(contextMenu, paths, extendedVerbs);
                if (items == null || items.Length == 0)
                    return false;

                string workingDirectory = Path.GetDirectoryName(paths[0]);
                using (ContextMenuStrip menu = BuildMenu(items, contextMenu, workingDirectory, screenPoint))
                {
                    ModernMenuTheme.Apply(menu);
                    menu.Show(screenPoint);
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (contextMenu != null && Marshal.IsComObject(contextMenu))
                    Marshal.ReleaseComObject(contextMenu);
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
