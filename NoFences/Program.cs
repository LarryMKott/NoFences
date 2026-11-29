using NoFences.Model;
using NoFences.Properties;
using System;
using System.Threading;
using System.Windows.Forms;
using NoFences.Win32;

namespace NoFences
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            //allows the context menu to be in dark mode
            //inherits from the system settings
            WindowUtil.SetPreferredAppMode(1);

            AppSettings.Load();
            AppSettings.ApplyCulture();

            using (var mutex = new Mutex(true, "No_fences", out var createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        // 重启中的实例退出时会释放互斥体；稍等片刻
                        if (mutex.WaitOne(TimeSpan.FromSeconds(5)))
                            createdNew = true;
                    }
                    catch (AbandonedMutexException)
                    {
                        createdNew = true;   // 前任属主已死亡，互斥体归我们所有
                    }
                }

                if (createdNew)
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);

                    FenceManager.Instance.LoadFences();
                    if (Application.OpenForms.Count == 0)
                        FenceManager.Instance.CreateFence(Resources.FirstFenceName);

                    Application.Run();
                }
            }
        }

    }
}
