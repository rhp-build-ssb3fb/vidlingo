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
        // When set, the asset is taken from this release tag instead of the running version.
        public string Tag;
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
        // Exact word timing (Whisper). Kept out of All until its release asset exists, so the app
        // never offers a download that is not there yet.
        public static readonly PackDef Words = new PackDef
        {
            Id = "words", Title = "Exact word timing (Whisper, English)", Asset = "vidlingo-pack-words.zip", Check = "whisper-cli.exe", SizeMb = 69, Tag = "v1.3.3",
            Purpose = "Measures when each word is really spoken, so the green highlight follows the voice exactly instead of estimating."
        };

        public static readonly PackDef[] All = { Dict, Ffmpeg, Words };

        // Packs live outside the install folder, so an app update or reinstall never wipes them,
        // and in the same folder VidLingo Dictionary and HoverDict read.
        public static string SharedRoot
        {
            get
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VidLingoDictionaries", "packs");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        /// <summary>Set from the settings at startup; empty means the shared root.</summary>
        public static string CustomRoot = "";

        public static string Root
        {
            get
            {
                var d = string.IsNullOrWhiteSpace(CustomRoot) ? SharedRoot : CustomRoot;
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        static string LegacyRoot { get { return Path.Combine(AppPaths.DataDir, "packs"); } }

        public static string Dir(PackDef p) { return Path.Combine(Root, p.Id); }
        public static string PackFile(string id, string file) { return Path.Combine(Root, id, file); }

        /// <summary>Moves packs downloaded by an older version into the shared folder, once.</summary>
        public static void MigrateLegacy()
        {
            try
            {
                var old = LegacyRoot;
                if (!Directory.Exists(old)) return;
                foreach (var p in All)
                {
                    var from = Path.Combine(old, p.Id);
                    var to = Path.Combine(Root, p.Id);
                    if (!Directory.Exists(from) || File.Exists(Path.Combine(to, p.Check))) continue;
                    try { Directory.CreateDirectory(to); } catch { }
                    foreach (var f in Directory.GetFiles(from))
                    {
                        try { File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true); } catch { }
                    }
                    foreach (var d in Directory.GetDirectories(from))
                    {
                        var sub = Path.Combine(to, Path.GetFileName(d));
                        try { Directory.CreateDirectory(sub); } catch { }
                        foreach (var f in Directory.GetFiles(d)) { try { File.Copy(f, Path.Combine(sub, Path.GetFileName(f)), true); } catch { } }
                    }
                    try { Directory.Delete(from, true); } catch { }
                }
            }
            catch (Exception ex) { AppPaths.Log("pack migrate: " + ex.Message); }
        }

        public static bool Installed(PackDef p)
        {
            if (File.Exists(Path.Combine(Dir(p), p.Check))) return true;
            // an older download that has not been moved yet
            if (File.Exists(Path.Combine(LegacyRoot, p.Id, p.Check))) return true;
            // portable / offline bundles next to the exe
            return p.Id == "dict" ? File.Exists(Path.Combine(AppPaths.BaseDir, "data", "dict.db")) : File.Exists(Path.Combine(AppPaths.BaseDir, "ffmpeg", "ffmpeg.exe"));
        }

        /// <summary>One-off deep search of every drive for pack files (zips, dict.db, ffmpeg.exe).</summary>
        public static List<string> DeepScan(IProgress<string> prog, CancellationToken ct)
        {
            var hits = new List<string>();
            var skip = new[] { "windows", "$recycle.bin", "winsxs", "package cache", "node_modules", ".git", "installer", "temp", "tmp" };
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (ct.IsCancellationRequested) break;
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    try { Walk(d.RootDirectory.FullName, 0, 5, skip, hits, prog, ct); } catch { }
                }
            }
            catch (Exception ex) { AppPaths.Log("deep scan: " + ex.Message); }
            return hits;
        }

        static void Walk(string dir, int depth, int max, string[] skip, List<string> hits, IProgress<string> prog, CancellationToken ct)
        {
            if (depth > max || ct.IsCancellationRequested) return;
            try { prog?.Report(dir); } catch { }
            string[] files = null, subs = null;
            try { files = Directory.GetFiles(dir); } catch { }
            try { subs = Directory.GetDirectories(dir); } catch { }
            if (files != null)
            {
                foreach (var f in files)
                {
                    var n = Path.GetFileName(f).ToLowerInvariant();
                    if (n.EndsWith(".zip") && n.Contains("vidlingo") && n.Contains("pack")) hits.Add(f);
                    else if (n == "dict.db") hits.Add(f);
                    else if (n == "ffmpeg.exe") hits.Add(f);
                }
            }
            if (subs == null) return;
            foreach (var s in subs)
            {
                var name = Path.GetFileName(s).ToLowerInvariant();
                if (Array.IndexOf(skip, name) >= 0) continue;
                Walk(s, depth + 1, max, skip, hits, prog, ct);
            }
        }

        /// <summary>Adds a file found on the PC to the packs folder, so it is used from then on.</summary>
        public static string Register(string path)
        {
            try
            {
                var name = Path.GetFileName(path).ToLowerInvariant();
                if (name.EndsWith(".zip"))
                {
                    PackDef hit = null;
                    foreach (var p in All) if (name.Contains(p.Id)) { hit = p; break; }
                    if (hit == null) return null;
                    InstallZip(hit, path);
                    return hit.Title;
                }
                if (name == "dict.db")
                {
                    Directory.CreateDirectory(Dir(Dict));
                    File.Copy(path, Path.Combine(Dir(Dict), "dict.db"), true);
                    return Dict.Title;
                }
                if (name == "ffmpeg.exe")
                {
                    var src = Path.GetDirectoryName(path);
                    Directory.CreateDirectory(Dir(Ffmpeg));
                    foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(Dir(Ffmpeg), Path.GetFileName(f)), true);
                    return Ffmpeg.Title;
                }
            }
            catch (Exception ex) { AppPaths.Log("pack register: " + ex.Message); }
            return null;
        }

        /// <summary>Pack zips sitting in Downloads or on the Desktop that are not installed yet.</summary>
        public static List<string> FoundInDownloads()
        {
            var found = new List<string>();
            try
            {
                var folders = new List<string>();
                try { folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")); } catch { }
                try { folders.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); } catch { }
                foreach (var dir in folders)
                {
                    if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                    foreach (var f in Directory.GetFiles(dir, "*.zip"))
                    {
                        var name = Path.GetFileName(f).ToLowerInvariant();
                        if (!name.Contains("vidlingo")) continue;
                        PackDef hit = null;
                        foreach (var p in All) if (name.Contains(p.Id)) { hit = p; break; }
                        if (hit == null || Installed(hit)) continue;
                        found.Add(f);
                    }
                }
            }
            catch (Exception ex) { AppPaths.Log("pack scan: " + ex.Message); }
            return found;
        }

        public static string Version
        {
            get { var v = typeof(Packs).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }
        public static string Url(PackDef p) { return "https://github.com/rhp-build-ssb3fb/vidlingo/releases/download/" + (string.IsNullOrEmpty(p.Tag) ? "v" + Version : p.Tag) + "/" + p.Asset; }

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
            var bWhere = new Button { Content = "Packs folder...", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
            var bClose = new Button { Content = firstRun ? "Later" : "Close", Padding = new Thickness(12, 5, 12, 5) };
            var bScan = new Button { Content = "Search the whole PC...", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0), ToolTip = "One-off deep search of every drive for pack files, so packs you already downloaded elsewhere are picked up" };
            var btns = new WrapPanel(); btns.Children.Add(bDownload); btns.Children.Add(bFile); btns.Children.Add(bWhere); btns.Children.Add(bScan); btns.Children.Add(bClose);
            var where = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 6, 0, 0), Text = "Packs are kept in " + Packs.Root + " (outside the program folder, so updates never delete them)." };
            panel.Children.Add(where);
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
            bWhere.Click += (s, a) =>
            {
                var dlg = new OpenFileDialog { Title = "Pick a folder to keep packs in", CheckFileExists = false, FileName = "Pick this folder" };
                if (dlg.ShowDialog() != true) return;
                var dir = System.IO.Path.GetDirectoryName(dlg.FileName);
                if (string.IsNullOrEmpty(dir)) return;
                var set = Settings.Load();
                set.PacksDir = string.Equals(dir, Packs.SharedRoot, StringComparison.OrdinalIgnoreCase) ? "" : dir;
                set.Save();
                Packs.CustomRoot = set.PacksDir;
                where.Text = "Packs are kept in " + Packs.Root + ".";
                status.Text = "Packs folder changed. Download or install packs again if the new folder is empty.";
                refresh();
            };

            // Zips he downloaded by hand: offer to install them straight away.
            try
            {
                var found = Packs.FoundInDownloads();
                if (found.Count > 0 && !busy)
                {
                    var names = string.Join("\n", found.Select(Path.GetFileName));
                    if (MessageBox.Show(owner, "These pack files are in your Downloads folder:\n\n" + names + "\n\nInstall them now?", "VidLingo components", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    {
                        foreach (var f in found)
                        {
                            var name = System.IO.Path.GetFileName(f).ToLowerInvariant();
                            PackDef hit = null;
                            foreach (var p in Packs.All) if (name.Contains(p.Id)) { hit = p; break; }
                            if (hit == null) continue;
                            try { Packs.InstallZip(hit, f); changed = true; } catch { }
                        }
                        refresh();
                    }
                }
            }
            catch { }

            bScan.Click += async (s, a) =>
            {
                if (busy) return;
                busy = true; bScan.IsEnabled = false; refresh();
                status.Text = "Searching this PC for packs...";
                cts = new CancellationTokenSource();
                var found = await Task.Run(() => Packs.DeepScan(new Progress<string>(p => { try { status.Text = "Looking in " + p; } catch { } }), cts.Token));
                var added = new List<string>();
                foreach (var f in found)
                {
                    var r = Packs.Register(f);
                    if (r != null) added.Add(r + "  <-  " + f);
                }
                if (added.Count > 0) changed = true;
                status.Text = added.Count == 0 ? "The search finished. No pack files were found on this PC." : "Found and added:\n" + string.Join("\n", added);
                busy = false; bScan.IsEnabled = true; refresh();
            };

            bClose.Click += (s, a) => w.Close();
            w.Closing += (s, a) => { if (busy) { cts?.Cancel(); } };
            w.ShowDialog();
            if (changed) onChanged?.Invoke();
        }
    }
}
