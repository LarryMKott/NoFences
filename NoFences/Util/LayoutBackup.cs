using NoFences.Model;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace NoFences.Util
{
    /// <summary>
    /// 布局备份：打包数据目录中的 settings.xml 与各围栏元数据，恢复时覆盖回去。
    /// </summary>
    public static class LayoutBackup
    {
        /// <summary>把当前布局导出为 zip 文件。</summary>
        public static void Export(string zipPath)
        {
            string dataDir = AppSettings.DataDirectory;
            using (FileStream stream = new FileStream(zipPath, FileMode.Create))
            using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                string settingsPath = Path.Combine(dataDir, "settings.xml");
                if (File.Exists(settingsPath))
                    archive.CreateEntryFromFile(settingsPath, "settings.xml");

                foreach (string dir in Directory.EnumerateDirectories(dataDir))
                {
                    string meta = Path.Combine(dir, FenceManager.MetaFileName);
                    if (File.Exists(meta))
                        archive.CreateEntryFromFile(meta, Path.GetFileName(dir) + "/" + FenceManager.MetaFileName);
                }
            }
        }

        /// <summary>
        /// 从 zip 恢复布局（覆盖数据目录内容）。返回 false 表示文件不含有效布局。
        /// </summary>
        public static bool Import(string zipPath)
        {
            string dataDir = AppSettings.DataDirectory;
            using (FileStream stream = File.OpenRead(zipPath))
            using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var targets = new List<KeyValuePair<string, string>>();
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (name.Contains("..") || Path.IsPathRooted(name))   // 防路径穿越
                        continue;
                    if (name == "settings.xml" || name.EndsWith("/" + FenceManager.MetaFileName, System.StringComparison.OrdinalIgnoreCase))
                        targets.Add(new KeyValuePair<string, string>(name, Path.Combine(dataDir, name.Replace('/', Path.DirectorySeparatorChar))));
                }
                if (targets.Count == 0)
                    return false;

                foreach (KeyValuePair<string, string> pair in targets)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(pair.Value));
                    archive.GetEntry(pair.Key).ExtractToFile(pair.Value, true);
                }
                return true;
            }
        }
    }
}
