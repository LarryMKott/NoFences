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
         * DO NOT RENAME PROPERTIES. Used for XML serialization.
         */

        public static AppSettings Instance { get; private set; }

        /// <summary>UI language: "auto" (system), "en" or "zh-CN".</summary>
        public string Language { get; set; }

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
                // Corrupt settings must never block startup
                Instance = new AppSettings();
            }
            if (Instance.Language == null)
                Instance.Language = "auto";
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            var serializer = new XmlSerializer(typeof(AppSettings));
            using (var writer = new StreamWriter(SettingsPath))
                serializer.Serialize(writer, this);
        }

        // Applies the configured UI language; called once at startup before any window is created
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
