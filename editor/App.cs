using System;
using System.IO;
using System.Windows;

namespace Lunarion
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var smoke = e.Args.Length == 2 && e.Args[0] == "--smoke" &&
                        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
            DispatcherUnhandledException += (s,args) =>
            {
                if (smoke) File.WriteAllText(Path.Combine(e.Args[1],"editor-error.txt"),args.Exception.ToString());
                else MessageBox.Show(args.Exception.Message,"Lunarion · Редактор",MessageBoxButton.OK,MessageBoxImage.Error);
                args.Handled = true;
                Shutdown(1);
            };
            var window = new Studio();
            MainWindow = window;
            window.Loaded += async (s,args) =>
            {
                await window.Start(!smoke && e.Args.Length != 0 ? e.Args[0] : null);
                if (smoke) await window.Smoke(e.Args[1]);
            };
            window.Show();
        }
    }
}
