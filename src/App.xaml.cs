using System;
using System.Windows;

namespace VidLingo
{
    public partial class App : Application
    {
        public static string StartFile;
        protected override void OnStartup(StartupEventArgs e)
        {
            // Numbers, dates and sorting must not follow the machine's language.
            // On an Arabic Windows the culture is ar-EG, and culture-sensitive parsing of
            // file formats (subtitles, JSON, CSV) then behaves differently - or throws.
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = inv;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = inv;
            System.Threading.Thread.CurrentThread.CurrentCulture = inv;
            System.Threading.Thread.CurrentThread.CurrentUICulture = inv;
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
