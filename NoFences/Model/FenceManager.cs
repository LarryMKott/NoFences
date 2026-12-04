using System;
using System.Collections.Generic;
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

        // 已加载围栏的内存列表（自动归位引擎等需要遍历围栏配置的场景使用）
        private readonly List<FenceInfo> loadedFences = new List<FenceInfo>();

        public FenceManager()
        {
            // 数据目录支持自定义（命令行 /datapath 或 exe 旁 NoFences.data.ini），见 AppSettings。
            // 自定义位置不可用时（盘符不存在/无权限/网络未就绪）回退默认位置，
            // 绝不能在构造器抛异常——静态构造器失败会缓存为 TypeInitializationException，
            // 进程每次启动都死在 Main 之前（安装版启动不了的根因）
            string requested = AppSettings.DataDirectory;
            if (TryEnsureDirectoryExists(requested))
            {
                basePath = requested;
            }
            else
            {
                string fallback = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NoFences");
                EnsureDirectoryExists(fallback);
                basePath = fallback;
                System.Windows.Forms.MessageBox.Show(
                    "数据保存位置不可用，已回退到默认位置：" + Environment.NewLine + fallback +
                    Environment.NewLine + Environment.NewLine + "原位置：" + requested,
                    "NoFences", System.Windows.Forms.MessageBoxButtons.OK,
                    System.Windows.Forms.MessageBoxIcon.Warning);
            }
        }

        // 目录可创建/已存在时返回 true；失败返回 false 而不抛异常
        private bool TryEnsureDirectoryExists(string dir)
        {
            try
            {
                EnsureDirectoryExists(dir);
                // 再验证可写（CreateDirectory 对不可访问路径也可能抛不同异常）
                string probe = Path.Combine(dir, "__write_probe__");
                using (var fs = new FileStream(probe, FileMode.Create, FileAccess.Write))
                    fs.WriteByte(0x20);
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void LoadFences()
        {
            loadedFences.Clear();
            foreach (var dir in Directory.EnumerateDirectories(basePath))
            {
                var metaFile = Path.Combine(dir, MetaFileName);
                var serializer = new XmlSerializer(typeof(FenceInfo));
                var reader = new StreamReader(metaFile);
                var fence = serializer.Deserialize(reader) as FenceInfo;
                reader.Close();

                loadedFences.Add(fence);
                new FenceWindow(fence).Show();
            }
        }

        /// <summary>已加载的全部围栏配置（只读遍历）。</summary>
        public IEnumerable<FenceInfo> GetFenceInfos()
        {
            return loadedFences;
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
                Width = bounds.Width,
                Page = AppSettings.Instance.ActivePage   // 新围栏归入当前桌面分页
            };

            loadedFences.Add(fenceInfo);
            UpdateFence(fenceInfo);
            new FenceWindow(fenceInfo).Show();
        }

        public void RemoveFence(FenceInfo info)
        {
            loadedFences.RemoveAll(f => f.Id == info.Id);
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
