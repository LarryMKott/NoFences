using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Xml.Serialization;

namespace NoFences.Model
{
    public class AppSettings
    {
        /*
         * 请勿重命名属性：XML 序列化依赖属性名。
         */

        public static AppSettings Instance { get; private set; }

        /// <summary>界面语言："auto"（跟随系统）、"en" 或 "zh-CN"。</summary>
        public string Language { get; set; }

        /// <summary>显示/隐藏全部围栏的全局热键，如 "Ctrl+Alt+F"。</summary>
        public string ShowHideHotkey { get; set; }

        /// <summary>Peek 热键（临时置顶显示围栏），如 "Ctrl+Alt+Space"。</summary>
        public string PeekHotkey { get; set; }

        /// <summary>双击桌面空白处切换围栏显示。</summary>
        public bool QuickHideOnDesktopDoubleClick { get; set; } = true;

        /// <summary>桌面双击检测间隔（毫秒）；0 表示跟随系统双击时间。</summary>
        public int QuickHideDoubleClickIntervalMs { get; set; } = 300;

        /// <summary>桌面空白处拖拽矩形创建围栏。</summary>
        public bool DragCreateFenceOnDesktop { get; set; }

        /// <summary>隐私模式：桌面未激活时遮罩围栏内容。</summary>
        public bool PrivacyMode { get; set; }

        /// <summary>背景材质："blur"（默认）或 "mica"。</summary>
        public string Backdrop { get; set; }

        /// <summary>桌面分页页名列表；至少一页（Load 时兜底）。</summary>
        public List<string> Pages { get; set; } = new List<string>();

        /// <summary>当前激活的桌面分页索引。</summary>
        public int ActivePage { get; set; }

        /// <summary>任务栏集成：围栏作为应用窗口出现在任务栏（带缩略图预览）。</summary>
        public bool FencesInTaskbar { get; set; }

        // ---------- 数据目录解析 ----------
        // 数据目录按以下优先级确定（解析结果缓存，进程内不变）：
        //   1. 命令行参数 /datapath:"目录"（安装器/快捷方式可传入）
        //   2. exe 同目录的 NoFences.data.ini（[Data] Path=目录）——便携版自定义方式
        //   3. 默认 %LOCALAPPDATA%\NoFences
        // 指定了自定义目录且默认目录已有数据时，首次启动自动迁移（复制，保留源目录）
        private static string resolvedDataDirectory;

        private const string BootstrapFileName = "NoFences.data.ini";

        private static string DefaultDataDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "NoFences");
            }
        }

        /// <summary>读取 exe 旁 NoFences.default-language（zh-CN/en）作为首次默认语言。</summary>
        private static string ReadDefaultLanguage()
        {
            try
            {
                string flagPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NoFences.default-language");
                if (File.Exists(flagPath))
                {
                    string lang = File.ReadAllText(flagPath).Trim();
                    if (lang == "zh-CN" || lang == "en")
                        return lang;
                }
            }
            catch
            {
                // 读取失败按 auto 处理
            }
            return "auto";
        }

        /// <summary>从 exe 同目录的引导文件读取自定义数据目录；无则返回 null。</summary>
        private static string ReadBootstrapPath()
        {
            try
            {
                string iniPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, BootstrapFileName);
                if (!File.Exists(iniPath))
                    return null;
                foreach (string line in File.ReadAllLines(iniPath))
                {
                    string trimmed = line.Trim();
                    if (trimmed.StartsWith("Path=", StringComparison.OrdinalIgnoreCase))
                    {
                        string path = trimmed.Substring(5).Trim().Trim('"');
                        if (!string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path))
                            return path;
                    }
                }
            }
            catch
            {
                // 引导文件不可读时回退默认位置
            }
            return null;
        }

        /// <summary>把自定义数据目录写入引导文件（exe 同目录 NoFences.data.ini）。</summary>
        public static void WriteBootstrapPath(string dataDirectory)
        {
            string iniPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, BootstrapFileName);
            File.WriteAllText(iniPath, "[Data]" + Environment.NewLine +
                "Path=" + dataDirectory + Environment.NewLine);
        }

        private static string ResolveDataDirectory()
        {
            // 1) 命令行参数 /datapath:"..."
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                string trimmed = arg.TrimStart('/', '-');
                if (trimmed.StartsWith("datapath:", StringComparison.OrdinalIgnoreCase))
                {
                    string path = trimmed.Substring(9).Trim('"');
                    if (!string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path))
                        return FinalizeDataDirectory(path);
                }
            }

            // 2) 引导文件
            string bootstrap = ReadBootstrapPath();
            if (bootstrap != null)
                return FinalizeDataDirectory(bootstrap);

            // 3) 默认位置（不迁移）
            return DefaultDataDirectory;
        }

        // 确保目录存在；自定义目录与默认目录不同且默认目录有数据时执行一次性迁移
        private static string FinalizeDataDirectory(string customPath)
        {
            try
            {
                Directory.CreateDirectory(customPath);
                // 可写性探测：不可写位置（不存在盘符/无权限）回退默认目录
                string probe = Path.Combine(customPath, "__write_probe__");
                using (var fs = new FileStream(probe, FileMode.Create, FileAccess.Write))
                    fs.WriteByte(0x20);
                File.Delete(probe);
                string defaultDir = DefaultDataDirectory;
                bool isCustom = !string.Equals(Path.GetFullPath(customPath), Path.GetFullPath(defaultDir), StringComparison.OrdinalIgnoreCase);
                if (isCustom && Directory.Exists(defaultDir))
                {
                    bool defaultHasData = false;
                    foreach (var entry in Directory.EnumerateFileSystemEntries(defaultDir))
                    {
                        defaultHasData = true;
                        break;
                    }
                    bool customEmpty = !Directory.EnumerateFileSystemEntries(customPath).GetEnumerator().MoveNext();
                    if (defaultHasData && customEmpty)
                    {
                        // 首次指向新目录：把旧数据整体复制过去（保留源目录，成功后旧数据不删）
                        foreach (string sourcePath in Directory.EnumerateFileSystemEntries(defaultDir))
                        {
                            string destPath = Path.Combine(customPath, Path.GetFileName(sourcePath));
                            if (Directory.Exists(sourcePath))
                                CopyDirectory(sourcePath, destPath);
                            else
                                File.Copy(sourcePath, destPath, true);
                        }
                    }
                }
            }
            catch
            {
                // 迁移失败不阻塞启动：目录创建失败时后续保存会再报错
            }
            return customPath;
        }

        // 递归复制目录（数据迁移用）
        private static void CopyDirectory(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);
            foreach (string file in Directory.EnumerateFiles(sourceDir))
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
            foreach (string sub in Directory.EnumerateDirectories(sourceDir))
                CopyDirectory(sub, Path.Combine(destDir, Path.GetFileName(sub)));
        }

        private static string SettingsPath
        {
            get
            {
                return Path.Combine(DataDirectory, "settings.xml");
            }
        }

        /// <summary>应用数据目录（围栏元数据与设置所在目录）。</summary>
        public static string DataDirectory
        {
            get
            {
                if (resolvedDataDirectory == null)
                    resolvedDataDirectory = ResolveDataDirectory();
                return resolvedDataDirectory;
            }
        }

        public static void Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var serializer = new XmlSerializer(typeof(AppSettings));
                    using (var reader = new StreamReader(SettingsPath))
                        Instance = (AppSettings)serializer.Deserialize(reader) ?? new AppSettings();
                }
                else
                {
                    Instance = new AppSettings();
                    // 便携版语言包：exe 旁 NoFences.default-language 指定首次默认
                    // 界面语言（仅在用户数据尚无设置时生效，之后以 settings.xml 为准）
                    Instance.Language = ReadDefaultLanguage();
                }
            }
            catch
            {
                // 损坏的设置绝不能阻塞启动
                Instance = new AppSettings();
            }
            if (Instance.Language == null || Instance.Language == "")
                Instance.Language = ReadDefaultLanguage();
            if (Instance.ShowHideHotkey == null)
                Instance.ShowHideHotkey = "Ctrl+Alt+F";
            if (Instance.PeekHotkey == null)
                Instance.PeekHotkey = "Ctrl+Alt+Space";
            if (Instance.Backdrop == null)
                Instance.Backdrop = "blur";
            if (Instance.Pages == null || Instance.Pages.Count == 0)
                Instance.Pages = new List<string> { "Desktop" };
            if (Instance.ActivePage < 0 || Instance.ActivePage >= Instance.Pages.Count)
                Instance.ActivePage = 0;
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            var serializer = new XmlSerializer(typeof(AppSettings));
            using (var writer = new StreamWriter(SettingsPath))
                serializer.Serialize(writer, this);
        }

        // 应用已配置的界面语言；启动时、创建任何窗口之前调用一次
        public static void ApplyCulture()
        {
            switch (Instance.Language)
            {
                case "en":
                    Thread.CurrentThread.CurrentUICulture = new CultureInfo("en");
                    break;
                case "zh-CN":
                    Thread.CurrentThread.CurrentUICulture = new CultureInfo("zh-CN");
                    break;
            }
        }

        /// <summary>
        /// 语言确定后把内置默认页名本地化（只在页仍为 Load 兜底的 "Desktop" 时替换，
        /// 用户已改过的页名不动）。须在 ApplyCulture 之后调用。
        /// </summary>
        public static void EnsurePageNamesLocalized()
        {
            var pages = Instance.Pages;
            if (pages.Count == 1 && pages[0] == "Desktop")
                pages[0] = Properties.Resources.PageDefaultName;
        }
    }
}
