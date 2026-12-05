using System;
using System.Windows;

namespace VidLingo
{
    public partial class App : Application
    {
        public static string StartFile;
        // Set before anything can fail: on a CI machine a message box has nobody to click it,
        // so a headless run must never open one - it would hang until the job is killed.
        public static bool Headless;
        protected override void OnStartup(StartupEventArgs e)
        {
            // A hard failure before the window exists leaves no trace on a CI machine, so the first
            // thing we do is put a crash file next to the self-test report.
            try { OnStartupCore(e); }
            catch (Exception ex)
            {
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vidlingo-startup-error.txt"), ex.ToString()); } catch { }
                foreach (var a in e.Args)
                    try { System.IO.File.WriteAllText(a + ".error.txt", ex.ToString()); } catch { }
                if (!Headless) { try { MessageBox.Show("VidLingo could not start: " + ex.Message, "VidLingo"); } catch { } }
                Shutdown(2);
            }
        }

        void OnStartupCore(StartupEventArgs e)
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
            foreach (var a0 in e.Args) if (a0 == "--selftest" || a0 == "--render") Headless = true;
            for (int i = 0; i < e.Args.Length; i++)
            {
                string a = e.Args[i];
                if (a == "--selftest")
                {
                    StartupUri = null;
                    string rep = i + 1 < e.Args.Length ? e.Args[i + 1] : "selftest.txt";
                    int code = Selftest.Run(rep);
                    Environment.Exit(code);
                    return;
                }
                if (a == "--render")
                {
                    StartupUri = null;
                    string dir = i + 1 < e.Args.Length ? e.Args[i + 1] : "render";
                    int code = Selftest.Render(dir);
                    Environment.Exit(code);
                    return;
                }
            }
            if (e.Args.Length > 0) StartFile = e.Args[0];
            base.OnStartup(e);
            DispatcherUnhandledException += (s, ex) =>
            {
                AppPaths.Log("UNHANDLED: " + ex.Exception);
                MessageBox.Show("Unexpected error: " + ex.Exception.Message + "\n\nDetails saved to " + AppPaths.LogFile, "VidLingo");
                ex.Handled = true;
            };
        }
    }
}
