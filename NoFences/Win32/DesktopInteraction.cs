using NoFences.Model;
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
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

        [DllImport("gdi32.dll")]
        private static extern bool DrawFocusRect(IntPtr hDC, ref RECT rect);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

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

        /// <summary>安装低级鼠标钩子；命令经 UI 消息窗口投递（1=切换围栏，2=框选建栏）。</summary>
        public static void Install(IntPtr uiMessageWindow)
        {
            uiWindowHandle = uiMessageWindow;
            hookHandle = SetWindowsHookEx(WH_MOUSE_LL, HookProc, IntPtr.Zero, 0);
        }

        public static void Uninstall()
        {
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

        private static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                MSLLHOOKSTRUCT info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                if (HandleMouse(wParam.ToInt32(), info))
                    return (IntPtr)1;   // 吞掉消息：框选建栏期间屏蔽桌面自身的框选
            }
            return CallNextHookEx(hookHandle, nCode, wParam, lParam);
        }

        // 返回 true 表示吞掉该鼠标消息
        private static bool HandleMouse(int msg, MSLLHOOKSTRUCT info)
        {
            var pt = new Point(info.pt.x, info.pt.y);
            switch (msg)
            {
                case WM_LBUTTONDOWN:
                    {
                        bool blank = IsBlankDesktopPoint(pt);
                        bool doubleClick = blank && lastDownBlank &&
                            (DateTime.Now - lastDownTime).TotalMilliseconds <= SystemInformation.DoubleClickTime &&
                            Math.Abs(pt.X - lastDownPoint.X) <= SystemInformation.DoubleClickSize.Width &&
                            Math.Abs(pt.Y - lastDownPoint.Y) <= SystemInformation.DoubleClickSize.Height;
                        lastDownTime = DateTime.Now;
                        lastDownPoint = pt;
                        lastDownBlank = blank;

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
                            return true;    // 拦截按下，避免桌面图标自身的框选
                        }
                        return false;
                    }
                case WM_MOUSEMOVE:
                    if (dragSelecting && LeftButtonPressed())
                    {
                        EraseRubberBand();
                        dragCurrent = pt;
                        DrawRubberBand();
                        return true;
                    }
                    dragSelecting = false;
                    return false;
                case WM_LBUTTONUP:
                    if (dragSelecting)
                    {
                        EraseRubberBand();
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

        // 判定该点是否为桌面空白处（落在桌面窗口类且未命中任何图标）
        private static bool IsBlankDesktopPoint(Point pt)
        {
            var nativePoint = new POINT { x = pt.X, y = pt.Y };
            string className = GetClassName(WindowFromPoint(nativePoint));
            if (className != "Progman" && className != "WorkerW" &&
                className != "SHELLDLL_DefView" && className != "SysListView32")
                return false;

            IntPtr listView = FindDesktopListView();
            if (listView == IntPtr.Zero)
                return className == "Progman" || className == "WorkerW";   // 找不到图标列表时退化为仅限壁纸窗口
            return HitTestDesktopIcon(listView, pt) < 0;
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

        // 跨进程命中测试：返回命中的图标索引，-1 表示空白处
        private static int HitTestDesktopIcon(IntPtr listView, Point pt)
        {
            uint processId;
            GetWindowThreadProcessId(listView, out processId);
            IntPtr process = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, processId);
            if (process == IntPtr.Zero)
                return 0;   // 打不开进程时保守处理：视为命中图标，避免误建围栏

            IntPtr remote = VirtualAllocEx(process, IntPtr.Zero, (uint)Marshal.SizeOf(typeof(LVHITTESTINFO)), MEM_COMMIT_RESERVE, PAGE_READWRITE);
            if (remote == IntPtr.Zero)
            {
                CloseHandle(process);
                return 0;
            }

            try
            {
                var info = new LVHITTESTINFO();
                Point client = ScreenToClientLocal(listView, pt);
                info.pt.x = client.X;
                info.pt.y = client.Y;

                IntPtr localBuffer = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(LVHITTESTINFO)));
                try
                {
                    Marshal.StructureToPtr(info, localBuffer, false);
                    uint written;
                    WriteProcessMemory(process, remote, localBuffer, (uint)Marshal.SizeOf(typeof(LVHITTESTINFO)), out written);
                    SendMessage(listView, LVM_HITTEST, IntPtr.Zero, remote);
                    uint read;
                    ReadProcessMemory(process, remote, localBuffer, (uint)Marshal.SizeOf(typeof(LVHITTESTINFO)), out read);
                    var result = (LVHITTESTINFO)Marshal.PtrToStructure(localBuffer, typeof(LVHITTESTINFO));
                    return result.iItem;
                }
                finally
                {
                    Marshal.FreeHGlobal(localBuffer);
                }
            }
            finally
            {
                VirtualFreeEx(process, remote, 0, MEM_RELEASE);
                CloseHandle(process);
            }
        }

        private static Point ScreenToClientLocal(IntPtr hWnd, Point pt)
        {
            var p = new POINT { x = pt.X, y = pt.Y };
            ScreenToClient(hWnd, ref p);
            return new Point(p.x, p.y);
        }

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

        private static void DrawRubberBand()
        {
            Rectangle rect = Normalize(dragOrigin, dragCurrent);
            RECT native = ToRect(rect);
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                DrawFocusRect(dc, ref native);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, dc);
            }
            rubberBand = rect;
        }

        private static void EraseRubberBand()
        {
            if (rubberBand.HasValue)
            {
                Rectangle rect = rubberBand.Value;
                RECT native = ToRect(rect);
                IntPtr dc = GetDC(IntPtr.Zero);
                try
                {
                    DrawFocusRect(dc, ref native);   // XOR 绘制第二次即擦除
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, dc);
                }
                rubberBand = null;
            }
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
