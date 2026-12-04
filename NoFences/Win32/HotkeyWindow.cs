using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NoFences.Win32
{
    /// <summary>
    /// 全局热键消息窗口：RegisterHotKey 需要一个窗口句柄接收 WM_HOTKEY。
    /// </summary>
    public class HotkeyWindow : NativeWindow
    {
        public const int WM_HOTKEY = 0x0312;
        public const int WM_APP_COMMAND = 0x8000;   // WM_APP：DesktopInteraction 投递的命令
        public const int ShowHideHotkeyId = 1;      // 显示/隐藏全部围栏
        public const int PeekHotkeyId = 2;          // Peek 置顶预览
        public const int PageNextHotkeyId = 3;      // 下一桌面分页（固定 Ctrl+Alt+Right）
        public const int PagePrevHotkeyId = 4;      // 上一桌面分页（固定 Ctrl+Alt+Left）

        private const uint MOD_ALT = 0x1;
        private const uint MOD_CONTROL = 0x2;
        private const uint MOD_SHIFT = 0x4;
        private const uint MOD_WIN = 0x8;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public event EventHandler HotkeyPressed;

        public event EventHandler PeekPressed;

        public event EventHandler PageNextPressed;

        public event EventHandler PagePrevPressed;

        /// <summary>UI 线程命令（1=切换围栏，2=框选建栏），由 DesktopInteraction 投递。</summary>
        public event Action<int> CommandReceived;

        public HotkeyWindow()
        {
            CreateHandle(new CreateParams());
        }

        /// <summary>
        /// 注册 "Ctrl+Alt+F" 形式的全局热键；被占用等失败情形返回 false。
        /// id 取 ShowHideHotkeyId / PeekHotkeyId。
        /// </summary>
        public bool Register(int id, string hotkey)
        {
            uint modifiers;
            uint key;
            if (!TryParse(hotkey, out modifiers, out key))
                return false;
            return RegisterHotKey(Handle, id, modifiers, key);
        }

        public void Unregister()
        {
            UnregisterHotKey(Handle, ShowHideHotkeyId);
            UnregisterHotKey(Handle, PeekHotkeyId);
            UnregisterHotKey(Handle, PageNextHotkeyId);
            UnregisterHotKey(Handle, PagePrevHotkeyId);
        }

        /// <summary>向消息窗口投递一条命令（UI 线程稍后处理）。</summary>
        public void PostCommand(int command)
        {
            PostMessage(Handle, WM_APP_COMMAND, (IntPtr)command, IntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                if (m.WParam.ToInt32() == ShowHideHotkeyId && HotkeyPressed != null)
                    HotkeyPressed(this, EventArgs.Empty);
                else if (m.WParam.ToInt32() == PeekHotkeyId && PeekPressed != null)
                    PeekPressed(this, EventArgs.Empty);
                else if (m.WParam.ToInt32() == PageNextHotkeyId && PageNextPressed != null)
                    PageNextPressed(this, EventArgs.Empty);
                else if (m.WParam.ToInt32() == PagePrevHotkeyId && PagePrevPressed != null)
                    PagePrevPressed(this, EventArgs.Empty);
                return;
            }
            if (m.Msg == WM_APP_COMMAND)
            {
                if (CommandReceived != null)
                    CommandReceived(m.WParam.ToInt32());
                return;
            }
            base.WndProc(ref m);
        }

        // 解析 "Ctrl+Alt+F" 形式的热键描述（修饰键 + 单个字母/数字键）
        private static bool TryParse(string hotkey, out uint modifiers, out uint key)
        {
            modifiers = 0;
            key = 0;
            if (string.IsNullOrEmpty(hotkey))
                return false;

            string[] parts = hotkey.Split('+');
            if (parts.Length < 2)
                return false;

            for (int i = 0; i < parts.Length - 1; i++)
            {
                string part = parts[i].Trim().ToUpperInvariant();
                if (part == "CTRL" || part == "CONTROL")
                    modifiers |= MOD_CONTROL;
                else if (part == "ALT")
                    modifiers |= MOD_ALT;
                else if (part == "SHIFT")
                    modifiers |= MOD_SHIFT;
                else if (part == "WIN")
                    modifiers |= MOD_WIN;
                else
                    return false;
            }

            string last = parts[parts.Length - 1].Trim();
            if (last.Length == 1 && char.IsLetterOrDigit(last[0]))
            {
                key = (uint)char.ToUpper(last[0]);
            }
            else
            {
                // 扩展键名：方向键、翻页、编辑键与功能键（分页热键 Ctrl+Alt+Left/Right 依赖）
                uint extended;
                if (!TryMapExtendedKey(last, out extended))
                    return false;
                key = extended;
            }
            return true;
        }

        private static bool TryMapExtendedKey(string name, out uint vk)
        {
            vk = 0;
            switch (name.ToUpperInvariant())
            {
                case "LEFT": vk = 0x25; return true;
                case "UP": vk = 0x26; return true;
                case "RIGHT": vk = 0x27; return true;
                case "DOWN": vk = 0x28; return true;
                case "PRIOR": case "PGUP": vk = 0x21; return true;
                case "NEXT": case "PGDN": vk = 0x22; return true;
                case "END": vk = 0x23; return true;
                case "HOME": vk = 0x24; return true;
                case "INSERT": vk = 0x2D; return true;
                case "DELETE": case "DEL": vk = 0x2E; return true;
            }
            if (name.Length >= 2 && (name[0] == 'F' || name[0] == 'f'))
            {
                int fn;
                if (int.TryParse(name.Substring(1), out fn) && fn >= 1 && fn <= 12)
                {
                    vk = (uint)(0x70 + fn - 1);
                    return true;
                }
            }
            return false;
        }
    }
}
