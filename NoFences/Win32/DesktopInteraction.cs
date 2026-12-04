using NoFences.Model;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace NoFences.Win32
{
    /// <summary>
    /// 桌面交互检测：双击桌面空白处切换围栏显示、在桌面空白处拖拽矩形创建围栏。
    /// 通过 WH_MOUSE_LL 低级钩子实现；耗时动作经消息窗口投递回 UI 线程执行，
    /// 桌面图标命中测试用跨进程 LVM_HITTEST 判定，避免双击/拖拽误触图标。
    /// </summary>
    public static class DesktopInteraction
    {
        public const int CommandToggleFences = 1;
        public const int CommandCreateFence = 2;

        private const int WH_MOUSE_LL = 14;
        private const int WM_LBUTTONDOWN = 0x201;
        private const int WM_MOUSEMOVE = 0x200;
        private const int WM_LBUTTONUP = 0x202;
        private const int VK_LBUTTON = 0x01;

        private const int LVM_HITTEST = 0x1000 + 14;
        private const uint PROCESS_VM_OPERATION = 0x8;
        private const uint PROCESS_VM_READ = 0x10;
        private const uint PROCESS_VM_WRITE = 0x20;
        private const uint MEM_COMMIT_RESERVE = 0x3000;
        private const uint PAGE_READWRITE = 4;
        private const uint MEM_RELEASE = 0x8000;

        private static IntPtr hookHandle;
        private static IntPtr uiWindowHandle;

        // 框选建栏状态
        private static bool dragSelecting;
        private static Point dragOrigin;
        private static Point dragCurrent;
        private static Rectangle? rubberBand;
        private static Rectangle pendingRectangle;

        // 左键按住状态自跟踪：GetAsyncKeyState 对快速注入序列可能失真，
        // 自跟踪对物理与注入输入行为一致
        private static bool dragButtonHeld;

        // 双击检测状态
        private static Point lastDownPoint;
        private static DateTime lastDownTime = DateTime.MinValue;
        private static bool lastDownBlank;

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT point);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string className, string windowTitle);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, uint size, uint type, uint protect);

        [DllImport("kernel32.dll")]
        private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, uint size, uint type);

        [DllImport("kernel32.dll")]
        private static extern bool WriteProcessMemory(IntPtr process, IntPtr baseAddress, IntPtr buffer, uint size, out uint written);

        [DllImport("kernel32.dll")]
        private static extern bool ReadProcessMemory(IntPtr process, IntPtr baseAddress, IntPtr buffer, uint size, out uint read);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        // DrawFocusRect 在部分新版 Windows（如 Build 26300 内测版）已从 gdi32 导出中移除，
        // 改用 PatBlt DSTINVERT 逐边反色绘制等价的 XOR 橡皮筋边框
        [DllImport("gdi32.dll")]
        private static extern bool PatBlt(IntPtr hdc, int x, int y, int w, int h, uint rop);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeMessage
        {
            public IntPtr handle;
            public uint msg;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX, ptY;
        }

        [DllImport("user32.dll")]
        private static extern int GetMessage(out NativeMessage msg, IntPtr hWnd, uint min, uint max);
        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref NativeMessage msg);
        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref NativeMessage msg);
        [DllImport("user32.dll")]
        private static extern bool PostThreadMessage(int threadId, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LVHITTESTINFO
        {
            public POINT pt;
            public uint flags;
            public int iItem;
        }

        // 钩子回调委托必须常驻引用：若依赖调用点临时委托，GC 回收后钩子会静默失效
        private static readonly LowLevelMouseProc HookProcThunk = HookProc;

        // UI 线程调度器（Program 安装时注入，借 Application 主窗口的 BeginInvoke）。
        // 分层窗口的创建/更新/隐藏必须在 UI 线程执行：钩子线程无消息泵，
        // CreateWindowEx 会挂起直到 LowLevelHooksTimeout 超时，钩子被系统静默
        // 摘除（表现即拖拽移动全部丢失、框选建栏不生效）。
        private static Action<System.Windows.Forms.MethodInvoker> uiDispatcher;

        /// <summary>注入 UI 线程调度器（须在 Install 前调用）。</summary>
        public static void SetUiDispatcher(Action<System.Windows.Forms.MethodInvoker> dispatcher)
        {
            uiDispatcher = dispatcher;
        }

        // 钩子必须装在专用线程：LL 钩子回调跑在安装线程上且要求该线程持续泵
        // 消息。原实现装在 UI 主线程——UI 忙碌（窗口创建/大位图更新/模态）
        // 超过 LowLevelHooksTimeout 即被系统静默摘钩，拖拽框选随之失效。
        private static System.Threading.Thread hookThread;
        private static System.Threading.ManualResetEvent hookThreadReady;

        /// <summary>安装低级鼠标钩子；命令经 UI 消息窗口投递（1=切换围栏，2=框选建栏）。</summary>
        public static void Install(IntPtr uiMessageWindow)
        {
            uiWindowHandle = uiMessageWindow;
            hookThreadReady = new System.Threading.ManualResetEvent(false);
            hookThread = new System.Threading.Thread(HookThreadProc);
            hookThread.IsBackground = true;
            hookThread.Name = "NoFences.MouseHook";
            hookThread.Start();
            hookThreadReady.WaitOne(5000);

            // 图标矩形缓存在后台线程定时刷新：钩子回调与 UI 线程都只读快照。
            // 若在钩子线程或 UI 线程上刷新（几十次跨进程 SendMessage），一旦耗时
            // 超过 LowLevelHooksTimeout，Windows 会静默摘除钩子
            cacheTimer = new System.Threading.Timer(delegate
            {
                if (Interlocked.CompareExchange(ref refreshing, 1, 0) != 0)
                    return;
                try { RefreshIconCache(); }
                finally { Interlocked.Exchange(ref refreshing, 0); }
            }, null, 500, 2000);
        }

        public static void Uninstall()
        {
            // 先结束钩子线程（PostThreadMessage WM_QUIT），再摘钩
            if (hookThread != null)
            {
                PostThreadMessage(hookThread.ManagedThreadId, 0x0012, IntPtr.Zero, IntPtr.Zero);   // WM_QUIT
                hookThread.Join(2000);
                hookThread = null;
            }
            if (hookHandle != IntPtr.Zero)
                UnhookWindowsHookEx(hookHandle);
            hookHandle = IntPtr.Zero;
            if (rubberBandWindow != IntPtr.Zero)
            {
                DestroyWindow(rubberBandWindow);
                rubberBandWindow = IntPtr.Zero;
            }
            if (cacheTimer != null)
            {
                cacheTimer.Dispose();
                cacheTimer = null;
            }
            if (hookHandle != IntPtr.Zero)
                UnhookWindowsHookEx(hookHandle);
            hookHandle = IntPtr.Zero;
        }

        /// <summary>取出待创建围栏的矩形（UI 线程在收到 CommandCreateFence 后调用）。</summary>
        public static Rectangle TakePendingRectangle()
        {
            Rectangle rect = pendingRectangle;
            pendingRectangle = Rectangle.Empty;
            return rect;
        }

        // 钩子专用线程主体：创建钩子后持续泵消息
        private static void HookThreadProc()
        {
            hookHandle = SetWindowsHookEx(WH_MOUSE_LL, HookProcThunk, IntPtr.Zero, 0);
            hookThreadReady.Set();
            var msg = new NativeMessage();
            while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }

        private static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                MSLLHOOKSTRUCT info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                if (HandleMouse(wParam.ToInt32(), info))
                    return (IntPtr)1;
            }
            return CallNextHookEx(hookHandle, nCode, wParam, lParam);
        }

        private static bool HandleMouse(int msg, MSLLHOOKSTRUCT info)
        {
            var pt = new Point(info.pt.x, info.pt.y);
            switch (msg)
            {
                case WM_LBUTTONDOWN:
                    {
                        // 图标缓存持续失败时禁用桌面左键抢占（保护用户左键）
                        if (desktopGrabDisabled)
                            return false;
                        bool blank = IsBlankDesktopPoint(pt);
                        // 双击间隔可由设置调整（毫秒），0 表示跟随系统双击时间
                        int intervalMs = AppSettings.Instance.QuickHideDoubleClickIntervalMs;
                        if (intervalMs <= 0)
                            intervalMs = SystemInformation.DoubleClickTime;
                        bool doubleClick = blank && lastDownBlank &&
                            (DateTime.Now - lastDownTime).TotalMilliseconds <= intervalMs &&
                            Math.Abs(pt.X - lastDownPoint.X) <= SystemInformation.DoubleClickSize.Width &&
                            Math.Abs(pt.Y - lastDownPoint.Y) <= SystemInformation.DoubleClickSize.Height;
                        lastDownTime = DateTime.Now;
                        lastDownPoint = pt;
                        lastDownBlank = blank;
                        dragButtonHeld = true;

                        if (doubleClick && AppSettings.Instance.QuickHideOnDesktopDoubleClick)
                        {
                            PostCommand(CommandToggleFences);
                            return false;   // 放行，桌面正常处理空白处双击
                        }

                        if (blank && AppSettings.Instance.DragCreateFenceOnDesktop)
                        {
                            dragSelecting = true;
                            dragOrigin = pt;
                            dragCurrent = pt;
                            return false;   // 临时：放行 DOWN 以测试 MOVE 是否因此到达
                        }
                        return false;
                    }
                case WM_MOUSEMOVE:
                    if (dragSelecting && dragButtonHeld)
                    {
                        EraseRubberBand();
                        dragCurrent = pt;
                        DrawRubberBand();
                        return true;
                    }
                    dragSelecting = false;
                    return false;
                case WM_LBUTTONUP:
                    dragButtonHeld = false;
                    if (dragSelecting)
                    {
                        EraseRubberBand();
                        IntPtr win = rubberBandWindow;
                        rubberBandWindow = IntPtr.Zero;
                        if (win != IntPtr.Zero)
                            PostUI(delegate { DestroyWindow(win); });
                        dragSelecting = false;
                        Rectangle rect = Normalize(dragOrigin, dragCurrent);
                        if (rect.Width >= 80 && rect.Height >= 80)
                        {
                            pendingRectangle = rect;
                            PostCommand(CommandCreateFence);
                        }
                        return true;
                    }
                    return false;
                default:
                    return false;
            }
        }

        private static bool LeftButtonPressed()
        {
            return (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
        }

        private static void PostCommand(int command)
        {
            if (uiWindowHandle != IntPtr.Zero)
                PostMessage(uiWindowHandle, HotkeyWindow.WM_APP_COMMAND, (IntPtr)command, IntPtr.Zero);
        }

        // 判定该点是否为桌面空白处（落在桌面窗口类且未命中任何图标）。
        // 只读缓存快照，不做任何跨进程通信。
        private static bool IsBlankDesktopPoint(Point pt)
        {
            var nativePoint = new POINT { x = pt.X, y = pt.Y };
            string className = GetClassName(WindowFromPoint(nativePoint));
            if (className != "Progman" && className != "WorkerW" &&
                className != "SHELLDLL_DefView" && className != "SysListView32")
                return false;

            var snap = cacheSnapshot;
            // 缓存不可用（未就绪/刷新失败）时必须放行：此时无法区分图标与空白，
            // 若按空白处理会把桌面上全部左键吞掉，用户鼠标左键等于报废。
            // 宁可暂时放弃框选建栏与双击切换，也不能影响正常左键操作。
            if (!snap.Valid)
                return false;

            // 物理坐标 → 列表自身坐标空间（DPI 虚拟化时按比例缩小）
            int clientX = (int)Math.Round((pt.X - snap.ListViewLeft) / snap.ScaleX);
            int clientY = (int)Math.Round((pt.Y - snap.ListViewTop) / snap.ScaleY);

            foreach (var rect in snap.Rects)
            {
                if (clientX >= rect.Left && clientX < rect.Right && clientY >= rect.Top && clientY < rect.Bottom)
                    return false;   // 命中某个图标的矩形
            }
            return true;
        }

        // 桌面图标列表：Progman/WorkerW -> SHELLDLL_DefView -> SysListView32
        private static IntPtr FindDesktopListView()
        {
            IntPtr progman = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null);
            IntPtr defView = progman != IntPtr.Zero ? FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;

            // 新版 Windows 中 WorkerW 可能是 Progman 的子窗口（24H2+），也可能是顶级窗口
            if (defView == IntPtr.Zero && progman != IntPtr.Zero)
            {
                IntPtr worker = IntPtr.Zero;
                do
                {
                    worker = FindWindowEx(progman, worker, "WorkerW", null);
                    if (worker != IntPtr.Zero)
                        defView = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
                } while (worker != IntPtr.Zero && defView == IntPtr.Zero);
            }

            if (defView == IntPtr.Zero)
            {
                IntPtr worker = IntPtr.Zero;
                do
                {
                    worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null);
                    if (worker != IntPtr.Zero)
                        defView = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
                } while (worker != IntPtr.Zero && defView == IntPtr.Zero);
            }

            if (defView == IntPtr.Zero)
                return IntPtr.Zero;
            return FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        }

        // ---------- 桌面图标矩形缓存 ----------
        // 新版 Windows（24H2+）的桌面列表不再响应跨进程 LVM_HITTEST（返回值恒为我们写入
        // 的默认 0），改用 LVM_GETITEMRECT 枚举图标矩形缓存，命中测试改查缓存。
        // 列表窗口自身为 DPI 虚拟化（本机 2560 空间），坐标换算按窗口矩形与物理屏比例进行。

        private const int LVM_GETITEMCOUNT = 0x1004;
        private const int LVM_GETITEMRECT = 0x100E;

        // 图标矩形缓存快照：钩子回调只读此快照（引用原子替换），绝不跨进程通信，
        // 避免低级钩子回调超时被系统静默摘除；刷新由 UI 线程定时器负责
        private class IconCacheSnapshot
        {
            public bool Valid;
            public List<Rectangle> Rects = new List<Rectangle>();
            public double ListViewLeft, ListViewTop, ScaleX = 1.0, ScaleY = 1.0;
        }

        private static IconCacheSnapshot cacheSnapshot = new IconCacheSnapshot();
        private static System.Threading.Timer cacheTimer;
        private static int refreshing;

        // 连续刷新失败计数：达到阈值后本会话内禁用桌面左键抢占（框选建栏与
        // 双击切换的空白判定），防止误判吞掉用户的全部左键操作
        private const int IconCacheMaxFailures = 3;
        private static int iconCacheConsecutiveFailures;
        private static bool desktopGrabDisabled;

        private static void RefreshIconCache()
        {
            var snapshot = new IconCacheSnapshot();
            IntPtr listView = FindDesktopListView();
            if (listView == IntPtr.Zero)
            {
                NoteIconCacheFailure();
                cacheSnapshot = snapshot;
                return;
            }

            RECT lvRect;
            if (!GetWindowRect(listView, out lvRect))
            {
                NoteIconCacheFailure();
                cacheSnapshot = snapshot;
                return;
            }
            var monitor = SystemInformation.PrimaryMonitorSize;
            if (lvRect.right <= lvRect.left || lvRect.bottom <= lvRect.top || monitor.Width <= 0 || monitor.Height <= 0)
            {
                cacheSnapshot = snapshot;
                return;
            }
            // 列表自身坐标空间 → 物理屏幕的缩放比（DPI 虚拟化时为 2/3 这类比例）
            snapshot.ListViewLeft = lvRect.left;
            snapshot.ListViewTop = lvRect.top;
            snapshot.ScaleX = monitor.Width / (double)(lvRect.right - lvRect.left);
            snapshot.ScaleY = monitor.Height / (double)(lvRect.bottom - lvRect.top);

            int count = (int)SendMessage(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
            if (count < 0)
                count = 0;

            uint processId;
            GetWindowThreadProcessId(listView, out processId);
            IntPtr process = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, processId);
            if (process == IntPtr.Zero)
            {
                NoteIconCacheFailure();
                cacheSnapshot = snapshot;
                return;
            }

            var rects = new List<Rectangle>(count);
            IntPtr remote = VirtualAllocEx(process, IntPtr.Zero, (uint)Marshal.SizeOf(typeof(RECT)), MEM_COMMIT_RESERVE, PAGE_READWRITE);
            if (remote != IntPtr.Zero)
            {
                IntPtr local = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(RECT)));
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        SendMessage(listView, LVM_GETITEMRECT, (IntPtr)i, remote);
                        uint read;
                        if (!ReadProcessMemory(process, remote, local, (uint)Marshal.SizeOf(typeof(RECT)), out read))
                            break;
                        var rect = (RECT)Marshal.PtrToStructure(local, typeof(RECT));
                        rects.Add(new Rectangle(rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top));
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(local);
                    VirtualFreeEx(process, remote, 0, MEM_RELEASE);
                }
            }
            CloseHandle(process);
            snapshot.Rects = rects;
            snapshot.Valid = true;
            cacheSnapshot = snapshot;   // 原子替换，钩子线程下次读取即见新缓存
        }

        private static void NoteIconCacheFailure()
        {
            iconCacheConsecutiveFailures++;
            if (iconCacheConsecutiveFailures >= IconCacheMaxFailures)
                desktopGrabDisabled = true;
        }

        private static Point ScreenToClientLocal(IntPtr hWnd, Point pt)
        {
            var p = new POINT { x = pt.X, y = pt.Y };
            ScreenToClient(hWnd, ref p);
            return new Point(p.x, p.y);
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private static string GetClassName(IntPtr hWnd)
        {
            var sb = new StringBuilder(64);
            GetClassName(hWnd, sb, 64);
            return sb.ToString();
        }

        private static Rectangle Normalize(Point a, Point b)
        {
            return new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        // ---------- 橡皮筋：分层窗口方案 ----------
        // 原方案用 PatBlt DSTINVERT 在屏幕 DC 上擦旧+画新，两次绘制与 DWM
        // 合成不原子——拖动越快残影越多（视觉卡顿），且每帧 8 次 GDI P/Invoke
        // 开销大。改为独立分层窗口：每帧一次 UpdateLayeredWindow，无残影。
        private static IntPtr rubberBandWindow;
        private static bool rubberBandWindowShown;

        private static readonly IntPtr HWND_TOPMOST_RUBBER = new IntPtr(-1);
        private const int GWL_EXSTYLE_RUBBER = -20;
        private const int WS_EX_LAYERED_RUBBER = 0x80000;
        private const int WS_EX_TRANSPARENT_RUBBER = 0x20;
        private const int WS_EX_TOOLWINDOW_RUBBER = 0x80;
        private const int WS_EX_TOPMOST_RUBBER = 0x8;
        private const int WS_EX_NOACTIVATE_RUBBER = 0x8000000;
        private const uint ULW_ALPHA_RUBBER = 0x2;
        private const int WS_POPUP_RUBBER = unchecked((int)0x80000000);

        [DllImport("user32.dll")]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr extra);
        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr hWnd, IntPtr dstDc, ref POINT dstPos, ref SIZE size, IntPtr srcDc, ref POINT srcPos, uint key, ref BLENDFUNCTION blend, uint flags);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }

        private static void EnsureRubberBandWindow()
        {
            if (rubberBandWindow != IntPtr.Zero)
                return;
            rubberBandWindow = CreateWindowEx(
                WS_EX_LAYERED_RUBBER | WS_EX_TRANSPARENT_RUBBER | WS_EX_TOOLWINDOW_RUBBER |
                WS_EX_TOPMOST_RUBBER | WS_EX_NOACTIVATE_RUBBER,
                "Static", null, WS_POPUP_RUBBER, 0, 0, 1, 1,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }

        // 每帧一次调用：把边框位图整块提交给 DWM（无 XOR 残影）
        private static void DrawRubberBandFrame(Rectangle rect)
        {
            EnsureRubberBandWindow();
            if (rubberBandWindow == IntPtr.Zero)
                return;

            const int thickness = 2;
            int w = Math.Max(thickness * 2, rect.Width);
            int h = Math.Max(thickness * 2, rect.Height);

            var bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = w;
            bmi.bmiHeader.biHeight = -h;   // top-down
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = 0;   // BI_RGB

            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr bitsPtr;
            IntPtr bmp = CreateDIBSection(screenDc, ref bmi, 0, out bitsPtr, IntPtr.Zero, 0);
            IntPtr oldBmp = SelectObject(memDc, bmp);
            try
            {
                // 填充半透明青色边框（预乘 alpha）
                unsafe
                {
                    byte* px = (byte*)bitsPtr;
                    for (int y = 0; y < h; y++)
                    {
                        bool onBorder = y < thickness || y >= h - thickness;
                        byte* row = px + y * w * 4;
                        for (int x = 0; x < w; x++)
                        {
                            bool border = onBorder || x < thickness || x >= w - thickness;
                            if (border)
                            {
                                row[x * 4] = 0xFF;      // B
                                row[x * 4 + 1] = 0xD8;  // G
                                row[x * 4 + 2] = 0x50;  // R
                                row[x * 4 + 3] = 0xC0;  // A
                            }
                        }
                    }
                }

                var dstPos = new POINT { x = rect.Left, y = rect.Top };
                var size = new SIZE { cx = w, cy = h };
                var srcPos = new POINT { x = 0, y = 0 };
                var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                UpdateLayeredWindow(rubberBandWindow, screenDc, ref dstPos, ref size, memDc, ref srcPos, 0, ref blend, ULW_ALPHA_RUBBER);
                if (!rubberBandWindowShown)
                {
                    SetWindowPos(rubberBandWindow, HWND_TOPMOST_RUBBER, 0, 0, 0, 0,
                        0x1 | 0x2 | 0x40 | 0x10);   // NOSIZE|NOMOVE|SHOWWINDOW|NOACTIVATE
                    rubberBandWindowShown = true;
                }
            }
            finally
            {
                SelectObject(memDc, oldBmp);
                DeleteObject(bmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static void HideRubberBandWindow()
        {
            if (rubberBandWindow != IntPtr.Zero)
            {
                SetWindowPos(rubberBandWindow, IntPtr.Zero, 0, 0, 0, 0, 0x80);   // SWP_HIDEWINDOW
                rubberBandWindowShown = false;
            }
        }

        private static void DrawRubberBand()
        {
            Rectangle rect = Normalize(dragOrigin, dragCurrent);
            rubberBand = rect;
            // 分层窗口操作投递 UI 线程（钩子线程禁止创建/更新窗口）
            PostUI(delegate { DrawRubberBandFrame(rect); });
        }

        private static void EraseRubberBand()
        {
            if (rubberBand.HasValue)
            {
                rubberBand = null;
                PostUI(HideRubberBandWindow);
            }
        }

        // 把分层窗口操作投递到 UI 线程；失败（应用退出中）静默
        private static void PostUI(System.Windows.Forms.MethodInvoker action)
        {
            var dispatcher = uiDispatcher;
            if (dispatcher == null)
                return;
            try { dispatcher(action); }
            catch (System.ComponentModel.InvalidAsynchronousStateException) { }   // 句柄已失效（应用退出中）
            catch (ObjectDisposedException) { }
        }

        private static RECT ToRect(Rectangle rect)
        {
            var native = new RECT();
            native.left = rect.Left;
            native.top = rect.Top;
            native.right = rect.Right;
            native.bottom = rect.Bottom;
            return native;
        }
    }
}
