using System;
using System.Drawing;
using System.IO;
using System.Xml.Serialization;

namespace NoFences.Model
{
    public class FenceManager
    {
        public static FenceManager Instance { get; } = new FenceManager();

        public const string MetaFileName = "__fence_metadata.xml";

        private readonly string basePath;

        public FenceManager()
        {
            // 数据目录支持自定义（命令行 /datapath 或 exe 旁 NoFences.data.ini），见 AppSettings
            basePath = AppSettings.DataDirectory;
            EnsureDirectoryExists(basePath);
        }

        public void LoadFences()
        {
            foreach (var dir in Directory.EnumerateDirectories(basePath))
            {
                var metaFile = Path.Combine(dir, MetaFileName);
                var serializer = new XmlSerializer(typeof(FenceInfo));
                var reader = new StreamReader(metaFile);
                var fence = serializer.Deserialize(reader) as FenceInfo;
                reader.Close();

                new FenceWindow(fence).Show();
            }
        }

        public void CreateFence(string name)
        {
            CreateFence(name, new Rectangle(100, 250, 300, 300));
        }

        // 在指定位置/尺寸创建围栏（桌面拖拽框选建栏）
        public void CreateFence(string name, Rectangle bounds)
        {
            var fenceInfo = new FenceInfo(Guid.NewGuid())
            {
                Name = name,
                PosX = bounds.X,
                PosY = bounds.Y,
                Height = bounds.Height,
                Width = bounds.Width
            };

            UpdateFence(fenceInfo);
            new FenceWindow(fenceInfo).Show();
        }

        public void RemoveFence(FenceInfo info)
        {
            Directory.Delete(GetFolderPath(info), true);
        }

        public void UpdateFence(FenceInfo fenceInfo)
        {
            var path = GetFolderPath(fenceInfo);
            EnsureDirectoryExists(path);

            var metaFile = Path.Combine(path, MetaFileName);
            var serializer = new XmlSerializer(typeof(FenceInfo));
            var writer = new StreamWriter(metaFile);
            serializer.Serialize(writer, fenceInfo);
            writer.Close();
        }

        private void EnsureDirectoryExists(string dir)
        {
            var di = new DirectoryInfo(dir);
            if (!di.Exists)
                di.Create();
        }

        private string GetFolderPath(FenceInfo fenceInfo)
        {
            return Path.Combine(basePath, fenceInfo.Id.ToString());
        }
    }
}
