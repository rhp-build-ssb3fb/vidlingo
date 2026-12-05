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
            // --selftest <report> and --render <dir> run without the window: CI uses them to prove
            // the real code paths work and to look at the layout offscreen.
            for (int i = 0; i < e.Args.Length; i++)
            {
                string a = e.Args[i];
                if (a == "--selftest")
                {
                    StartupUri = null;
                    string rep = i + 1 < e.Args.Length ? e.Args[i + 1] : "selftest.txt";
                    int code = Selftest.Run(rep);
                    Shutdown(code);
                    return;
                }
                if (a == "--render")
                {
                    StartupUri = null;
                    string dir = i + 1 < e.Args.Length ? e.Args[i + 1] : "render";
                    int code = Selftest.Render(dir);
                    Shutdown(code);
                    return;
                }
            }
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
