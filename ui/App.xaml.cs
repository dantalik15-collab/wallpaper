using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace Lunarion
{
    public partial class App : Application
    {
        Mutex guard;
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool smoke = e.Args.Length == 2 && e.Args[0] == "--smoke" &&
                         Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
            try
            {
                if (!smoke)
                {
                    guard = new Mutex(true, @"Local\Lunarion.Library", out bool first);
                    if (!first)
                    {
                        foreach (var process in Process.GetProcessesByName("Lunarion"))
                        using (process)
                        {
                            var hwnd = process.MainWindowHandle;
                            if (hwnd == IntPtr.Zero) continue;
                            if (IsIconic(hwnd)) ShowWindowAsync(hwnd, 9);
                            SetForegroundWindow(hwnd);
                            break;
                        }
                        Shutdown();
                        return;
                    }
                    Core.Start();
                }
                string directory = smoke ? e.Args[1] : Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData), "Lunarion");
                var window = new Library(new Catalog(directory), smoke);
                MainWindow = window;
                if (smoke)
                {
                    DispatcherUnhandledException += (s, args) =>
                    {
                        File.WriteAllText(Path.Combine(directory, "failure.txt"), args.Exception.ToString());
                        args.Handled = true;
                        Shutdown(1);
                    };
                    window.Loaded += async (s, args) => await window.Smoke(directory);
                }
                window.Show();
            }
            catch (Exception ex)
            {
                if (smoke) File.WriteAllText(Path.Combine(e.Args[1], "failure.txt"), ex.ToString());
                else MessageBox.Show("Не удалось открыть библиотеку. Проверьте файлы приложения.\n" +
                                     ex.Message, "Lunarion", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        protected override void OnExit(ExitEventArgs e) { guard?.Dispose(); base.OnExit(e); }
    }
}
