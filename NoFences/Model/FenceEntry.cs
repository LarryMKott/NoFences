using System.Drawing;
using System.Threading.Tasks;
using System.Diagnostics;
using System;
using System.Collections.Generic;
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

        // 条目状态缓存：绘制每帧都会解析路径，1 秒 TTL 避免对磁盘/网络路径反复 stat
        private class PathCacheEntry
        {
            public FenceEntry Entry;
            public DateTime TimeUtc;
        }

        private static readonly Dictionary<string, PathCacheEntry> pathCache = new Dictionary<string, PathCacheEntry>();
        private static readonly TimeSpan PathCacheTtl = TimeSpan.FromSeconds(1);
        private const int PathCacheCap = 1024;

        public static FenceEntry FromPath(string path)
        {
            DateTime now = DateTime.UtcNow;

            PathCacheEntry cached;
            lock (pathCache)
            {
                if (pathCache.TryGetValue(path, out cached) && now - cached.TimeUtc < PathCacheTtl)
                    return cached.Entry;
            }

            FenceEntry entry = Create(path);
            lock (pathCache)
            {
                if (pathCache.Count >= PathCacheCap)
                    pathCache.Clear();
                pathCache[path] = new PathCacheEntry { Entry = entry, TimeUtc = now };
            }
            return entry;
        }

        private static FenceEntry Create(string path)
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
            try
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
            catch (Exception)
            {
                // 文件可能在状态缓存窗口内被外部删除：回退到通用图标，绝不让重绘崩溃
                return IconUtil.FolderLarge;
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
