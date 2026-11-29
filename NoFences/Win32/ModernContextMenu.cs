using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NoFences.Win32
{
    /// <summary>
    /// Windows 11 style context menu for fence items. The shell is queried through
    /// the classic IContextMenu interface (which carries every installed command,
    /// including third party extensions) and the resulting menu is rendered with
    /// our themed rounded renderer. When the menu contains owner drawn entries
    /// that only render correctly through the classic TrackPopupMenu path,
    /// TryShow returns false so the caller can fall back to ShellContextMenu.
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
