using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

namespace NoFences.Win32
{
    /// <summary>
    /// 在自绘界面中承载 Shell 右键菜单所需的 COM 互操作（不使用 TrackPopupMenu）。
    /// 绑定方式沿用 ShellContextMenu 中已验证的 GetUIObjectOf 路线。
    /// </summary>
    internal static class ShellMenuInterop
    {
        private const uint CMD_FIRST = 1;

        #region 标志常量

        private const uint MIIM_BITMAP = 0x80;
        private const uint MIIM_FTYPE = 0x100;
        private const uint MIIM_ID = 0x2;
        private const uint MIIM_STATE = 0x1;
        private const uint MIIM_STRING = 0x40;
        private const uint MIIM_SUBMENU = 0x4;

        private const uint MFT_BITMAP = 0x4;
        private const uint MFT_OWNERDRAW = 0x100;
        private const uint MFT_SEPARATOR = 0x800;

        private const uint MF_CHECKED = 0x8;
        private const uint MF_DISABLED = 0x2;
        private const uint MF_GRAYED = 0x1;

        private const uint CMF_NORMAL = 0x0;
        private const uint CMF_EXPLORE = 0x4;
        private const uint CMF_EXTENDEDVERBS = 0x100;

        private const int WM_INITMENUPOPUP = 0x117;

        private const uint CMIC_UNICODE = 0x4000;
        private const uint CMIC_PTINVOKE = 0x20000000;
        private const int SW_SHOWNORMAL = 1;

        private static readonly Guid IID_IShellFolder = new Guid("000214E6-0000-0000-C000-000000000046");
        private static readonly Guid IID_IContextMenu = new Guid("000214e4-0000-0000-c000-000000000046");

        #endregion

        #region 对外入口

        /// <summary>
        /// 为给定路径绑定 IContextMenu。所有路径必须位于同一父目录
        /// （与 ShellContextMenu 的限制一致）。
        /// </summary>
        public static IContextMenu BindContextMenu(string[] paths)
        {
            if (paths == null || paths.Length == 0)
                throw new ArgumentException("No paths given");

            string directory = Path.GetDirectoryName(paths[0]);
            if (string.IsNullOrEmpty(directory))
                throw new ArgumentException("Paths must be absolute");

            foreach (string path in paths)
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.Equals(dir, directory, StringComparison.OrdinalIgnoreCase))
                    throw new NotSupportedException("Shell menus only support items in the same directory");
            }

            IShellFolder desktop = null;
            IShellFolder parent = null;
            IntPtr folderPidl = IntPtr.Zero;
            IntPtr[] pidls = null;
            try
            {
                desktop = GetDesktopFolder();

                uint eaten = 0;
                uint attributes = 0;
                Marshal.ThrowExceptionForHR(desktop.ParseDisplayName(IntPtr.Zero, IntPtr.Zero, directory, ref eaten, out folderPidl, ref attributes));

                IntPtr parentPtr;
                Guid iidShellFolder = IID_IShellFolder;
                Marshal.ThrowExceptionForHR(desktop.BindToObject(folderPidl, IntPtr.Zero, ref iidShellFolder, out parentPtr));
                parent = (IShellFolder)Marshal.GetObjectForIUnknown(parentPtr);
                Marshal.Release(parentPtr);

                pidls = new IntPtr[paths.Length];
                for (int i = 0; i < paths.Length; i++)
                {
                    string name = Path.GetFileName(paths[i]);
                    if (string.IsNullOrEmpty(name))
                        name = paths[i];

                    eaten = 0;
                    attributes = 0;
                    IntPtr pidl;
                    int hr = parent.ParseDisplayName(IntPtr.Zero, IntPtr.Zero, name, ref eaten, out pidl, ref attributes);
                    if (hr != 0)
                    {
                        // 某些目录只接受完整路径形式的名称
                        eaten = 0;
                        attributes = 0;
                        hr = parent.ParseDisplayName(IntPtr.Zero, IntPtr.Zero, paths[i], ref eaten, out pidl, ref attributes);
                    }
                    Marshal.ThrowExceptionForHR(hr);
                    pidls[i] = pidl;
                }

                Guid iidContextMenu = IID_IContextMenu;
                IntPtr menuPtr;
                Marshal.ThrowExceptionForHR(parent.GetUIObjectOf(IntPtr.Zero, (uint)pidls.Length, pidls, ref iidContextMenu, IntPtr.Zero, out menuPtr));
                IContextMenu menu = (IContextMenu)Marshal.GetObjectForIUnknown(menuPtr);
                Marshal.Release(menuPtr);
                return menu;
            }
            finally
            {
                if (pidls != null)
                    FreePidls(pidls);
                if (folderPidl != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(folderPidl);
                ReleaseComObject(parent);
                ReleaseComObject(desktop);
            }
        }

        /// <summary>
        /// 把 Shell 菜单查询进 HMENU 并遍历为纯数据模型。当菜单无法被忠实渲染
        /// （自绘或位图项需要 IContextMenu2/3 的绘制支持）时返回 null。
        /// </summary>
        public static ShellMenuItemModel[] QueryMenuItems(IContextMenu contextMenu, string[] paths, bool extendedVerbs)
        {
            IntPtr hMenu = IntPtr.Zero;
            try
            {
                hMenu = CreatePopupMenu();
                uint flags = CMF_NORMAL | CMF_EXPLORE | (extendedVerbs ? CMF_EXTENDEDVERBS : 0);
                contextMenu.QueryContextMenu(hMenu, 0, CMD_FIRST, 0x7FFF, flags);

                List<ShellMenuItemModel> items = new List<ShellMenuItemModel>();
                if (!EnumMenuItems(contextMenu, hMenu, items))
                    return null;
                return items.ToArray();
            }
            finally
            {
                if (hMenu != IntPtr.Zero)
                    DestroyMenu(hMenu);
            }
        }

        /// <summary>按菜单项 ID 偏移（wID - CMD_FIRST）调用命令。</summary>
        public static void InvokeMenuCommand(IContextMenu contextMenu, uint idOffset, Point invokePoint, string workingDirectory)
        {
            CMINVOKECOMMANDINFOEX invoke = new CMINVOKECOMMANDINFOEX();
            invoke.cbSize = Marshal.SizeOf(typeof(CMINVOKECOMMANDINFOEX));
            invoke.lpVerb = (IntPtr)idOffset;
            invoke.lpVerbW = (IntPtr)idOffset;
            invoke.lpDirectory = workingDirectory;
            invoke.lpDirectoryW = workingDirectory;
            invoke.fMask = (int)(CMIC_UNICODE | CMIC_PTINVOKE);
            invoke.ptInvoke = new POINT(invokePoint.X, invokePoint.Y);
            invoke.nShow = SW_SHOWNORMAL;

            contextMenu.InvokeCommand(ref invoke);
        }

        /// <summary>把 MENUITEMINFO.hbmpItem 交付的 HBITMAP 转换为 Bitmap。</summary>
        public static Bitmap GetMenuBitmap(IntPtr hbmpItem)
        {
            if ((long)hbmpItem <= 10)   // HBMMENU_* 特殊值，不是真实位图
                return null;

            try
            {
                Bitmap bitmap = Bitmap.FromHbitmap(hbmpItem);
                bitmap.MakeTransparent();
                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        #endregion

        #region 菜单遍历

        private static bool EnumMenuItems(IContextMenu contextMenu, IntPtr hMenu, List<ShellMenuItemModel> result)
        {
            int count = GetMenuItemCount(hMenu);
            if (count <= 0)
                return true;

            for (uint index = 0; index < count; index++)
            {
                const int bufferChars = 512;
                IntPtr buffer = Marshal.AllocCoTaskMem(bufferChars * 2);
                try
                {
                    MENUITEMINFO info = new MENUITEMINFO();
                    info.cbSize = Marshal.SizeOf(typeof(MENUITEMINFO));
                    info.fMask = MIIM_BITMAP | MIIM_FTYPE | MIIM_ID | MIIM_STATE | MIIM_STRING | MIIM_SUBMENU;
                    info.dwTypeData = buffer;
                    info.cch = (uint)(bufferChars - 1);

                    if (!GetMenuItemInfo(hMenu, index, true, ref info))
                        continue;

                    if ((info.fType & MFT_OWNERDRAW) != 0 || (info.fType & MFT_BITMAP) != 0)
                        return false;   // 脱离 IContextMenu2/3 的绘制支持无法忠实渲染

                    if ((info.fType & MFT_SEPARATOR) != 0)
                    {
                        result.Add(ShellMenuItemModel.CreateSeparator());
                        continue;
                    }

                    ShellMenuItemModel item = new ShellMenuItemModel();
                    item.IdOffset = info.wID - CMD_FIRST;
                    item.Label = Marshal.PtrToStringUni(buffer);
                    item.Enabled = (info.fState & (MF_GRAYED | MF_DISABLED)) == 0;
                    item.Checked = (info.fState & MF_CHECKED) != 0;
                    item.Icon = GetMenuBitmap(info.hbmpItem);

                    if (info.hSubMenu != IntPtr.Zero)
                    {
                        item.SubItems = new List<ShellMenuItemModel>();
                        // “发送到”等子菜单是惰性填充的；遍历前按 TrackPopupMenu 的方式通知 Shell 填充
                        IContextMenu2 contextMenu2 = contextMenu as IContextMenu2;
                        if (contextMenu2 != null)
                        {
                            try
                            {
                                contextMenu2.HandleMenuMsg(WM_INITMENUPOPUP, info.hSubMenu, (IntPtr)index);
                            }
                            catch
                            {
                                // 某些处理器不支持消息转发
                            }
                        }

                        if (!EnumMenuItems(contextMenu, info.hSubMenu, item.SubItems))
                            return false;
                    }

                    result.Add(item);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(buffer);
                }
            }

            return true;
        }

        #endregion

        #region 辅助方法

        private static IShellFolder GetDesktopFolder()
        {
            IntPtr desktopPtr;
            Marshal.ThrowExceptionForHR(SHGetDesktopFolder(out desktopPtr));
            IShellFolder desktop = (IShellFolder)Marshal.GetObjectForIUnknown(desktopPtr);
            Marshal.Release(desktopPtr);
            return desktop;
        }

        private static void FreePidls(IntPtr[] pidls)
        {
            foreach (IntPtr pidl in pidls)
                if (pidl != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(pidl);
        }

        private static void ReleaseComObject(object comObject)
        {
            if (comObject != null && Marshal.IsComObject(comObject))
                Marshal.ReleaseComObject(comObject);
        }

        #endregion

        #region 菜单项模型

        public class ShellMenuItemModel
        {
            public uint IdOffset;
            public string Label;
            public Image Icon;
            public bool Enabled = true;
            public bool Checked;
            public bool Separator;
            public List<ShellMenuItemModel> SubItems;

            public static ShellMenuItemModel CreateSeparator()
            {
                ShellMenuItemModel model = new ShellMenuItemModel();
                model.Separator = true;
                return model;
            }
        }

        #endregion

        #region Win32 声明

        [DllImport("shell32.dll")]
        private static extern int SHGetDesktopFolder(out IntPtr ppshf);

        [DllImport("user32.dll")]
        private static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll")]
        private static extern bool DestroyMenu(IntPtr hMenu);

        [DllImport("user32.dll")]
        private static extern int GetMenuItemCount(IntPtr hMenu);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMenuItemInfo(IntPtr hMenu, uint uItem, bool fByPosition, ref MENUITEMINFO lpmii);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MENUITEMINFO
        {
            public int cbSize;
            public uint fMask;
            public uint fType;
            public uint fState;
            public uint wID;
            public IntPtr hSubMenu;
            public IntPtr hbmpChecked;
            public IntPtr hbmpUnchecked;
            public IntPtr dwItemData;
            public IntPtr dwTypeData;
            public uint cch;
            public IntPtr hbmpItem;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT
        {
            public POINT(int x, int y)
            {
                this.x = x;
                this.y = y;
            }

            public int x;
            public int y;
        }

        #endregion

        #region Shell COM 接口

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214E6-0000-0000-C000-000000000046")]
        private interface IShellFolder
        {
            [PreserveSig]
            int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, ref uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);

            [PreserveSig]
            int EnumObjects(IntPtr hwnd, uint grfFlags, out IntPtr enumIDList);

            [PreserveSig]
            int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);

            [PreserveSig]
            int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);

            [PreserveSig]
            int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);

            [PreserveSig]
            int CreateViewObject(IntPtr hwndOwner, Guid riid, out IntPtr ppv);

            [PreserveSig]
            int GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref uint rgfInOut);

            [PreserveSig]
            int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);

            [PreserveSig]
            int GetDisplayNameOf(IntPtr pidl, uint uFlags, IntPtr lpName);

            [PreserveSig]
            int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName, uint uFlags, out IntPtr ppidlOut);
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214e4-0000-0000-c000-000000000046")]
        public interface IContextMenu
        {
            [PreserveSig]
            int QueryContextMenu(IntPtr hmenu, uint iMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);

            [PreserveSig]
            int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);

            [PreserveSig]
            int GetCommandString(uint idcmd, uint uflags, uint reserved, IntPtr commandstring, int cch);
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214f4-0000-0000-c000-000000000046")]
        public interface IContextMenu2
        {
            [PreserveSig]
            int QueryContextMenu(IntPtr hmenu, uint iMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);

            [PreserveSig]
            int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);

            [PreserveSig]
            int GetCommandString(uint idcmd, uint uflags, uint reserved, IntPtr commandstring, int cch);

            [PreserveSig]
            int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct CMINVOKECOMMANDINFOEX
        {
            public int cbSize;
            public int fMask;
            public IntPtr hwnd;
            public IntPtr lpVerb;
            [MarshalAs(UnmanagedType.LPStr)]
            public string lpParameters;
            [MarshalAs(UnmanagedType.LPStr)]
            public string lpDirectory;
            public int nShow;
            public int dwHotKey;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.LPStr)]
            public string lpTitle;
            public IntPtr lpVerbW;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpParametersW;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpDirectoryW;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpTitleW;
            public POINT ptInvoke;
        }

        #endregion
    }
}
