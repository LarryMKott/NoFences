using System;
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

        private static string SettingsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "NoFences",
                    "settings.xml");
            }
        }

        /// <summary>应用数据目录（围栏元数据与设置所在目录）。</summary>
        public static string DataDirectory
        {
            get { return Path.GetDirectoryName(SettingsPath); }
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
                    Instance = new AppSettings();
            }
            catch
            {
                // 损坏的设置绝不能阻塞启动
                Instance = new AppSettings();
            }
            if (Instance.Language == null)
                Instance.Language = "auto";
            if (Instance.ShowHideHotkey == null)
                Instance.ShowHideHotkey = "Ctrl+Alt+F";
            if (Instance.PeekHotkey == null)
                Instance.PeekHotkey = "Ctrl+Alt+Space";
            if (Instance.Backdrop == null)
                Instance.Backdrop = "blur";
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
    }
}
