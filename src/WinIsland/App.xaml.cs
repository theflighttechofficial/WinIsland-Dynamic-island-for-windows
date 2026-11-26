using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using WinIsland.Core;

namespace WinIsland
{
    public partial class App : Application
    {
        private Mutex _singleInstance;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _singleInstance = new Mutex(true, IslandIpc.MutexName, out bool createdNew);
            if (!createdNew)
            {
                // Already running: forward the request (default: expand) and quit.
                IslandIpc.Send(e.Args.Length > 0 ? e.Args[0] : "expand");
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (s, ex) =>
            {
                AppPaths.Log("UI exception: " + ex.Exception);
                ex.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (s, ex) => AppPaths.Log("Fatal: " + ex.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (s, ex) =>
            {
                AppPaths.Log("Task exception: " + ex.Exception?.GetBaseException().Message);
                ex.SetObserved();
            };

            var window = new IslandWindow();
            MainWindow = window;
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _singleInstance?.ReleaseMutex(); } catch { }
            _singleInstance?.Dispose();
            base.OnExit(e);
        }
    }
}
