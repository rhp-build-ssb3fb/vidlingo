using System;
using System.Windows;

namespace VidLingo
{
    public partial class App : Application
    {
        public static string StartFile;
        protected override void OnStartup(StartupEventArgs e)
        {
            if (e.Args.Length > 0) StartFile = e.Args[0];
            DispatcherUnhandledException += (s, ex) =>
            {
                AppPaths.Log("UNHANDLED: " + ex.Exception);
                MessageBox.Show("Unexpected error: " + ex.Exception.Message + "\n\nDetails saved to " + AppPaths.LogFile, "VidLingo");
                ex.Handled = true;
            };
            base.OnStartup(e);
        }
    }
}
