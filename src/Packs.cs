using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace VidLingo
{
    // Optional downloadable components ("packs"). They live in %APPDATA%\VidLingo\packs\<id>\.
    public class PackDef
    {
        public string Id, Title, Purpose, Asset, Check;
        public int SizeMb;
    }

    public static class Packs
    {
        public static readonly PackDef Dict = new PackDef
        {
            Id = "dict", Title = "Offline dictionary (English-Arabic)", Asset = "vidlingo-pack-dict.zip", Check = "dict.db", SizeMb = 24,
            Purpose = "Word meanings, definitions, examples, synonyms, antonyms, forms, English and Arabic search."
        };
        public static readonly PackDef Ffmpeg = new PackDef
        {
            Id = "ffmpeg", Title = "Video tools (ffmpeg)", Asset = "vidlingo-pack-ffmpeg.zip", Check = "ffmpeg.exe", SizeMb = 12,
            Purpose = "Reads embedded subtitle tracks, OCR for image subtitles, timeline thumbnails."
        };
        public static readonly PackDef[] All = { Dict, Ffmpeg };

        public static string Root { get { var d = Path.Combine(AppPaths.DataDir, "packs"); Directory.CreateDirectory(d); return d; } }
        public static string Dir(PackDef p) { return Path.Combine(Root, p.Id); }
        public static string PackFile(string id, string file) { return Path.Combine(AppPaths.DataDir, "packs", id, file); }
        public static bool Installed(PackDef p)
        {
            if (File.Exists(Path.Combine(Dir(p), p.Check))) return true;
            // portable / offline bundles next to the exe
            return p.Id == "dict" ? File.Exists(Path.Combine(AppPaths.BaseDir, "data", "dict.db")) : File.Exists(Path.Combine(AppPaths.BaseDir, "ffmpeg", "ffmpeg.exe"));
        }

        public static string Version
        {
            get { var v = typeof(Packs).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }
        public static string Url(PackDef p) { return "https://github.com/rhp-build-ssb3fb/vidlingo/releases/download/v" + Version + "/" + p.Asset; }

        public static async Task Download(PackDef p, IProgress<double> progress, CancellationToken ct)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; } catch { }
            string zip = Path.Combine(Root, p.Id + ".download.zip");
            try
            {
                using (var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("VidLingo/" + Version);
                    using (var resp = await http.GetAsync(Url(p), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) throw new Exception("The server answered " + (int)resp.StatusCode + " " + resp.ReasonPhrase + " for " + Url(p));
                        long total = resp.Content.Headers.ContentLength ?? (p.SizeMb * 1048576L);
                        using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var dst = File.Create(zip))
                        {
                            var buf = new byte[81920]; long got = 0; int n;
                            while ((n = await src.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                            {
                                dst.Write(buf, 0, n); got += n;
                                progress?.Report(Math.Min(0.95, (double)got / Math.Max(1, total) * 0.95));
                            }
                        }
                    }
                }
                InstallZip(p, zip);
                progress?.Report(1.0);
            }
            finally { try { File.Delete(zip); } catch { } }
        }

        public static void InstallZip(PackDef p, string zipPath)
        {
            string dir = Dir(p), tmp = dir + ".tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            ZipFile.ExtractToDirectory(zipPath, tmp);
            if (!File.Exists(Path.Combine(tmp, p.Check)))
            {
                // some zips contain one top folder
                var sub = Directory.GetDirectories(tmp);
                if (sub.Length == 1 && File.Exists(Path.Combine(sub[0], p.Check))) { var t2 = dir + ".tmp2"; if (Directory.Exists(t2)) Directory.Delete(t2, true); Directory.Move(sub[0], t2); Directory.Delete(tmp, true); tmp = t2; }
                else { Directory.Delete(tmp, true); throw new Exception("That zip does not contain " + p.Check + "."); }
            }
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.Move(tmp, dir);
        }
    }

    public static class ComponentsDialog
    {
        // Shows the components window. Returns when closed. onChanged runs after something was installed.
        public static void Show(Window owner, Action onChanged, bool firstRun)
        {
            var rows = new Dictionary<PackDef, TextBlock>();
            var status = new TextBlock { Margin = new Thickness(0, 10, 0, 4), TextWrapping = TextWrapping.Wrap };
            var bar = new ProgressBar { Height = 14, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 0, 0, 8) };
            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock { Text = firstRun ? "Welcome to VidLingo. The app itself is small. These optional components are downloaded once and then work offline:" : "Optional components", TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 0, 0, 10) });
            foreach (var p in Packs.All)
            {
                var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
                rows[p] = t; panel.Children.Add(t);
            }
            panel.Children.Add(bar); panel.Children.Add(status);
            var bDownload = new Button { Content = "Download missing components", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
            var bFile = new Button { Content = "Install from a zip file...", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
            var bClose = new Button { Content = firstRun ? "Later" : "Close", Padding = new Thickness(12, 5, 12, 5) };
            var btns = new WrapPanel(); btns.Children.Add(bDownload); btns.Children.Add(bFile); btns.Children.Add(bClose);
            panel.Children.Add(btns);
            var w = new Window { Title = "VidLingo components", Content = panel, Width = 560, SizeToContent = SizeToContent.Height, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
            CancellationTokenSource cts = null;
            bool busy = false, changed = false;

            Action refresh = () =>
            {
                foreach (var p in Packs.All)
                    rows[p].Text = p.Title + " (about " + p.SizeMb + " MB) - " + (Packs.Installed(p) ? "installed" : "not installed") + "\n" + p.Purpose;
                bDownload.IsEnabled = !busy && Packs.All.Any(x => !Packs.Installed(x));
            };
            refresh();

            bDownload.Click += async (s, a) =>
            {
                busy = true; refresh(); bFile.IsEnabled = false;
                cts = new CancellationTokenSource();
                try
                {
                    foreach (var p in Packs.All)
                    {
                        if (Packs.Installed(p)) continue;
                        status.Foreground = System.Windows.Media.Brushes.Black;
                        status.Text = "Downloading " + p.Title + "...";
                        var prog = new Progress<double>(v => { bar.Value = v; status.Text = "Downloading " + p.Title + "... " + (int)(v * 100) + "%"; });
                        await Packs.Download(p, prog, cts.Token);
                        changed = true; refresh();
                    }
                    status.Text = "Done. Everything is installed."; bar.Value = 1;
                }
                catch (OperationCanceledException) { status.Text = "Cancelled."; }
                catch (Exception ex)
                {
                    AppPaths.Log("pack download: " + ex);
                    status.Foreground = System.Windows.Media.Brushes.Firebrick;
                    status.Text = "Download failed: " + ex.Message + "\nCheck your internet connection and press the button again. Or download the zip files yourself from the VidLingo release page (" + Packs.Url(Packs.Dict).Replace(Packs.Dict.Asset, "") + ") and use \"Install from a zip file\".";
                }
                busy = false; bFile.IsEnabled = true; refresh();
            };
            bFile.Click += (s, a) =>
            {
                var dlg = new OpenFileDialog { Filter = "Component zip|*.zip", Title = "Pick vidlingo-pack-dict.zip or vidlingo-pack-ffmpeg.zip" };
                if (dlg.ShowDialog() != true) return;
                try
                {
                    string name = System.IO.Path.GetFileName(dlg.FileName).ToLowerInvariant();
                    var p = name.Contains("ffmpeg") ? Packs.Ffmpeg : Packs.Dict;
                    Packs.InstallZip(p, dlg.FileName);
                    changed = true; status.Foreground = System.Windows.Media.Brushes.Black; status.Text = "Installed " + p.Title + "."; refresh();
                }
                catch (Exception ex) { status.Foreground = System.Windows.Media.Brushes.Firebrick; status.Text = "Could not install that file: " + ex.Message; }
            };
            bClose.Click += (s, a) => w.Close();
            w.Closing += (s, a) => { if (busy) { cts?.Cancel(); } };
            w.ShowDialog();
            if (changed) onChanged?.Invoke();
        }
    }
}
