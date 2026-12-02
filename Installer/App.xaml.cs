using System;
using System.Windows;
using System.Windows.Threading;

namespace ScarlettSetup
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += OnCrash;
            base.OnStartup(e);

            if (e.Args.Length == 5 && e.Args[0] == Setup.ElevatedArgument)
            {
                Shutdown(Setup.RunElevatedHelper(e.Args));
                return;
            }
            var mode = e.Args.Length == 1 ? e.Args[0] : null;

            MainWindow = new MainWindow(mode == "--update");
            MainWindow.Show();
        }

        private static void OnCrash(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Setup.Log("CRASH: " + e.Exception);
            MessageBox.Show("Scarlett Setup ran into a problem and has to close.\n\n" + e.Exception.Message + "\n\nDetails: " + Setup.LogPath,
                "Scarlett Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
            Current.Shutdown(1);
        }
    }
}
