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

            var mode = e.Args.Length == 1 ? e.Args[0] : null;
            if (mode == Setup.TrustCertificateArgument)
            {
                try
                {
                    Setup.InstallEmbeddedCertificate();
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    Setup.Log("Certificate import failed: " + ex);
                    Shutdown(1);
                }
                return;
            }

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
