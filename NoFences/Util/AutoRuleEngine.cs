using NoFences.Model;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace NoFences.Util
{
    /// <summary>
    /// 规则自动归位引擎：监视用户桌面目录的新建文件，按各围栏配置的扩展名规则
    /// 自动把路径收进第一个命中的围栏（不移动文件本体，与围栏的"平行"语义一致）。
    /// 只监视新文件，不回溯历史桌面文件——历史文件被吞不是"归位"。
    /// 防抖定时器用 WinForms Timer 保证回调在 UI 线程，与围栏状态机串行。
    /// </summary>
    public static class AutoRuleEngine
    {
        private static FileSystemWatcher watcher;
        private static Timer debounceTimer;
        private static readonly object gate = new object();
        private static readonly Queue<string> pendingPaths = new Queue<string>();

        // 隐藏控件作为同步对象：FileSystemWatcher 事件回调改投到 UI 线程，
        // 避免线程池线程直接操作 WinForms Timer
        private static Control uiDispatcher;

        public static void Start()
        {
            string desktop;
            try
            {
                desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
            catch
            {
                return;
            }
            if (string.IsNullOrEmpty(desktop) || !Directory.Exists(desktop))
                return;

            uiDispatcher = new Control();
            _ = uiDispatcher.Handle;   // 强制创建句柄（SynchronizingObject 前置要求）

            debounceTimer = new Timer { Interval = 500 };
            debounceTimer.Tick += delegate
            {
                debounceTimer.Stop();
                ProcessPending();
            };

            watcher = new FileSystemWatcher(desktop)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime,
                SynchronizingObject = uiDispatcher
            };
            watcher.Created += delegate(object sender, FileSystemEventArgs e)
            {
                // 批量新建时防抖合并处理（SynchronizingObject 保证此处已在 UI 线程）
                lock (gate)
                    pendingPaths.Enqueue(e.FullPath);
                if (debounceTimer != null)
                    debounceTimer.Start();
            };
            watcher.EnableRaisingEvents = true;
        }

        public static void Stop()
        {
            if (watcher != null)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
                watcher = null;
            }
            if (debounceTimer != null)
            {
                debounceTimer.Stop();
                debounceTimer.Dispose();
                debounceTimer = null;
            }
            if (uiDispatcher != null)
            {
                uiDispatcher.Dispose();
                uiDispatcher = null;
            }
        }

        // 防抖到期（UI 线程）：逐个按规则归位
        private static void ProcessPending()
        {
            string[] paths;
            lock (gate)
            {
                paths = pendingPaths.ToArray();
                pendingPaths.Clear();
            }
            foreach (var path in paths)
                Assign(path);
        }

        private static void Assign(string path)
        {
            // 文件可能一闪而过（临时文件建了又删）
            if (!File.Exists(path) && !Directory.Exists(path))
                return;

            foreach (var fence in FenceManager.Instance.GetFenceInfos())
            {
                if (fence.AutoRule == null || !fence.AutoRule.Enabled || !fence.AutoRule.Matches(path))
                    continue;
                if (fence.Tabs.Count == 0)
                    fence.EnsureTabs();
                var files = fence.Tabs[0].Files;
                if (files.Contains(path))
                    return;   // 已在目标围栏（多规则围栏同命中时先到先得）
                files.Add(path);
                FenceManager.Instance.UpdateFence(fence);
                RefreshFence(fence.Id);
                return;
            }
        }

        // 让持有该围栏的窗口立即重绘（条目列表在 Paint 时按需加载）
        // ProcessPending 已由 SynchronizingObject 保证在 UI 线程执行
        private static void RefreshFence(Guid fenceId)
        {
            foreach (Form form in Application.OpenForms)
            {
                var fenceWindow = form as FenceWindow;
                if (fenceWindow != null && fenceWindow.FenceId == fenceId)
                {
                    fenceWindow.Refresh();
                    return;
                }
            }
        }
    }
}
