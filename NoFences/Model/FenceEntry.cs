using System.Drawing;
using System.Threading.Tasks;
using System.Diagnostics;
using System;
using System.IO;
using NoFences.Win32;
using NoFences.Util;

namespace NoFences.Model
{
    public class FenceEntry
    {
        public string Path { get; }

        public EntryType Type { get; }

        /// <summary>最后修改时间（UTC），用于按日期排序。</summary>
        public DateTime ModifiedTime { get; }

        public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

        private FenceEntry(string path, EntryType type, DateTime modifiedTime)
        {
            Path = path;
            Type = type;
            ModifiedTime = modifiedTime;
        }

        public static FenceEntry FromPath(string path)
        {
            var info = new FileInfo(path);
            if (info.Exists)
                return new FenceEntry(path, EntryType.File, info.LastWriteTimeUtc);
            var dirInfo = new DirectoryInfo(path);
            if (dirInfo.Exists)
                return new FenceEntry(path, EntryType.Folder, dirInfo.LastWriteTimeUtc);
            return null;
        }

        public Icon ExtractIcon(ThumbnailProvider thumbnailProvider, int size)
        {
            if (Type == EntryType.File)
            {
                if (thumbnailProvider.IsSupported(Path))
                    return thumbnailProvider.GenerateThumbnail(Path, size);
                else
                    return IconUtil.GetShellItemIcon(Path, size) ?? Icon.ExtractAssociatedIcon(Path);
            }
            else
            {
                return IconUtil.GetShellItemIcon(Path, size) ?? IconUtil.FolderLarge;
            }
        }

        public void Open()
        {
            Task.Run(() =>
            {
                // start asynchronously
                try
                {
                    if (Type == EntryType.File)
                        Process.Start(Path);
                    else if (Type == EntryType.Folder)
                        Process.Start("explorer.exe", Path);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"Failed to start: {e}");
                }
            });
        }
    }
}
