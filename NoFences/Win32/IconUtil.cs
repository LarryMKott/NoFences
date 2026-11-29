using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NoFences.Win32
{
    // From https://stackoverflow.com/a/59129804/7702748

    public static class IconUtil
    {
        private static Icon folderIcon;

        public static Icon FolderLarge => folderIcon ?? (folderIcon = GetStockIcon(SHSIID_FOLDER, SHGSI_LARGEICON));

        private static Icon GetStockIcon(uint type, uint size)
        {
            var info = new SHSTOCKICONINFO();
            info.cbSize = (uint)Marshal.SizeOf(info);

            SHGetStockIconInfo(type, SHGSI_ICON | size, ref info);

            var icon = (Icon)Icon.FromHandle(info.hIcon).Clone(); // Get a copy that doesn't use the original handle
            DestroyIcon(info.hIcon); // Clean up native icon to prevent resource leak

            return icon;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHSTOCKICONINFO
        {
            public uint cbSize;
            public IntPtr hIcon;
            public int iSysIconIndex;
            public int iIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szPath;
        }

        [DllImport("shell32.dll")]
        public static extern int SHGetStockIconInfo(uint siid, uint uFlags, ref SHSTOCKICONINFO psii);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr handle);

        private const uint SHSIID_FOLDER = 0x3;
        private const uint SHGSI_ICON = 0x100;
        private const uint SHGSI_LARGEICON = 0x0;
        private const uint SHGSI_SMALLICON = 0x1;

        #region 按 DPI 获取 Shell 图标

        private const uint SIIGBF_BIGGERSIZEOK = 0x1;
        private const uint SIIGBF_ICONONLY = 0x4;

        // Shell 图标缓存：绘制每帧都会取图标，必须避免重复走 Shell 查询
        private static readonly Dictionary<string, Icon> shellIconCache = new Dictionary<string, Icon>();
        private const int ShellIconCacheCap = 512;

        /// <summary>
        /// 经 Shell 获取文件或文件夹的 DPI 尺寸图标（解析快捷方式并保持主题正确）。
        /// 结果按 路径+尺寸 缓存；Shell 无法提供时返回 null，由调用方回退。
        /// </summary>
        public static Icon GetShellItemIcon(string path, int sizePx)
        {
            string key = path.ToLowerInvariant() + "#" + sizePx;
            lock (shellIconCache)
            {
                Icon cached;
                if (shellIconCache.TryGetValue(key, out cached))
                    return cached;
            }

            Icon created = CreateShellItemIcon(path, sizePx);
            if (created != null)
            {
                lock (shellIconCache)
                {
                    if (shellIconCache.Count >= ShellIconCacheCap)
                        shellIconCache.Clear();
                    shellIconCache[key] = created;
                }
            }
            return created;
        }

        private static Icon CreateShellItemIcon(string path, int sizePx)
        {
            try
            {
                Guid iid = new Guid("BCC18B9E-BF06-4C93-BE49-1EE2B3BF3BE2");   // IShellItemImageFactory
                IntPtr factoryPtr;
                int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factoryPtr);
                if (hr != 0 || factoryPtr == IntPtr.Zero)
                    return null;

                IShellItemImageFactory factory = (IShellItemImageFactory)Marshal.GetObjectForIUnknown(factoryPtr);
                Marshal.Release(factoryPtr);

                IntPtr hbitmap;
                hr = factory.GetImage(new Size(sizePx, sizePx), SIIGBF_BIGGERSIZEOK | SIIGBF_ICONONLY, out hbitmap);
                if (hr != 0 || hbitmap == IntPtr.Zero)
                    return null;

                try
                {
                    return IconFromHbitmap(hbitmap);
                }
                finally
                {
                    DeleteObject(hbitmap);
                }
            }
            catch
            {
                return null;
            }
        }

        // 把 32bpp HBITMAP 转换为 Icon 并保留 alpha 通道
        private static Icon IconFromHbitmap(IntPtr hbitmap)
        {
            BITMAP bitmap;
            if (GetObject(hbitmap, Marshal.SizeOf(typeof(BITMAP)), out bitmap) == 0)
                return null;

            int width = bitmap.bmWidth;
            int height = Math.Abs(bitmap.bmHeight);
            if (width <= 0 || height <= 0)
                return null;

            int[] pixels = new int[width * height];
            BITMAPINFOHEADER header = new BITMAPINFOHEADER();
            header.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            header.biWidth = width;
            header.biHeight = -height;   // 负值 = 自顶向下的扫描行
            header.biPlanes = 1;
            header.biBitCount = 32;
            header.biCompression = 0;    // BI_RGB

            IntPtr hdc = GetDC(IntPtr.Zero);
            try
            {
                if (GetDIBits(hdc, hbitmap, 0, (uint)height, pixels, ref header, 0) == 0)
                    return null;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }

            bool hasAlpha = false;
            for (int i = 0; i < pixels.Length; i++)
            {
                if ((pixels[i] & unchecked((int)0xFF000000)) != 0)
                {
                    hasAlpha = true;
                    break;
                }
            }

            Bitmap copy = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            BitmapData data = copy.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            copy.UnlockBits(data);

            if (!hasAlpha)
                copy.MakeTransparent(Color.Black);

            IntPtr hicon = copy.GetHicon();
            try
            {
                return (Icon)Icon.FromHandle(hicon).Clone();
            }
            finally
            {
                DestroyIcon(hicon);
                copy.Dispose();
            }
        }

        [ComImport]
        [Guid("BCC18B9E-BF06-4C93-BE49-1EE2B3BF3BE2")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(Size size, uint flags, out IntPtr phbm);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IntPtr ppv);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern int GetObject(IntPtr hObject, int cb, out BITMAP bitmap);

        [DllImport("gdi32.dll")]
        private static extern int GetDIBits(IntPtr hdc, IntPtr hbitmap, uint startScan, uint scanLines, int[] bits, ref BITMAPINFOHEADER bmi, uint usage);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAP
        {
            public int bmType;
            public int bmWidth;
            public int bmHeight;
            public int bmWidthBytes;
            public short bmPlanes;
            public short bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        #endregion
    }
}
