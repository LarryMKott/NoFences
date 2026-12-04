using System;
using System.IO;
using System.Runtime.InteropServices;

namespace NoFences.Win32
{
    /// <summary>
    /// 经 SHFileOperation 执行与资源管理器语义一致的文件操作：
    /// 同卷移动、跨卷复制，保留系统确认与进度界面。
    /// </summary>
    public static class ShellFileOps
    {
        private const uint FO_MOVE = 1;
        private const uint FO_COPY = 2;
        private const ushort FOF_ALLOWUNDO = 0x40;
        private const ushort FOF_NOCONFIRMMKDIR = 0x200;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public IntPtr pFrom;
            public IntPtr pTo;
            public ushort fFlags;
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public IntPtr lpszProgressTitle;
        }

        /// <summary>把单个文件或目录移入/复制到目标目录（同卷移动、跨卷复制）。</summary>
        public static void MoveOrCopy(string source, string destDirectory)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(destDirectory))
                return;

            string sourceRoot = Path.GetPathRoot(Path.GetFullPath(source));
            string destRoot = Path.GetPathRoot(Path.GetFullPath(destDirectory));
            bool sameVolume = string.Equals(sourceRoot, destRoot, StringComparison.OrdinalIgnoreCase);

            // SHFileOperation 要求以双空字符结尾的路径列表；字符串封送会在第一个 \0 截断，
            // 因此用 IntPtr 手工分配
            IntPtr fromPtr = Marshal.StringToHGlobalUni(source + "\0");
            IntPtr toPtr = Marshal.StringToHGlobalUni(destDirectory + "\0");
            try
            {
                SHFILEOPSTRUCT op = new SHFILEOPSTRUCT();
                op.wFunc = sameVolume ? FO_MOVE : FO_COPY;
                op.pFrom = fromPtr;
                op.pTo = toPtr;
                op.fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR;
                SHFileOperationW(ref op);
            }
            finally
            {
                Marshal.FreeHGlobal(fromPtr);
                Marshal.FreeHGlobal(toPtr);
            }
        }
    }
}
