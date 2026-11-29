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
                        // A restarting instance releases the mutex on exit; wait briefly for it
                        if (mutex.WaitOne(TimeSpan.FromSeconds(5)))
                            createdNew = true;
                    }
                    catch (AbandonedMutexException)
                    {
                        createdNew = true;   // previous owner died; the mutex is ours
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
