using Microsoft.Win32;
using System;
using System.Windows.Forms;

namespace NoFences.Util
{
    /// <summary>
    /// 开机自启动（HKCU Run 注册表项），无需管理员权限。
    /// </summary>
    public static class AutoStartUtil
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "NoFences";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                    return key != null && key.GetValue(ValueName) != null;
            }
            catch
            {
                return false;
            }
        }

        public static void SetEnabled(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null)
                        return;
                    if (enabled)
                        key.SetValue(ValueName, "\"" + Application.ExecutablePath + "\"");
                    else
                        key.DeleteValue(ValueName, false);
                }
            }
            catch
            {
                // 注册表不可写时静默失败，勾选态由实际注册表状态决定
            }
        }
    }
}
