using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SnapShot
{
    internal static class Program
    {
        private static Mutex _mutex;

        private static void LogException(Exception ex)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnapShot");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + ex.ToString() + "\r\n\r\n";
                File.AppendAllText(Path.Combine(dir, "error.log"), line);
            }
            catch
            {
            }
        }

        [STAThread]
        static void Main()
        {
            NativeMethods.EnableDpiAwareness();

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                LogException(e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Exception ex = e.ExceptionObject as Exception;
                if (ex != null) LogException(ex);
            };

            bool createdNew;
            _mutex = new Mutex(true, "Local\\SnapShotTool_SingleInstance_Mutex", out createdNew);
            if (!createdNew)
            {
                AppConfig cfg = ConfigManager.Load();
                Lang.Set(cfg.Language);
                MessageBox.Show(
                    Lang.T("截图工具已在后台托盘运行。\r\n请查看任务栏右下角图标或直接使用快捷键。",
                           "Cool Snapshot is already running in the system tray.\r\nCheck the tray icon or use the hotkey."),
                    Lang.T("截图工具", "Cool Snapshot"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayApplicationContext());

            GC.KeepAlive(_mutex);
        }
    }
}
