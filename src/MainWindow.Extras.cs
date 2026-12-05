using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VidLingo
{
    // Window memory, session counters, diagnostics and small quality-of-life actions.
    public partial class MainWindow
    {
        // ------------------------------------------------------------ window geometry
        void SaveGeometry()
        {
            try
            {
                var b = RestoreBounds;
                _set.WinMax = WindowState == WindowState.Maximized;
                if (!_set.WinMax && WindowState == WindowState.Normal)
                {
                    _set.WinX = (int)b.X; _set.WinY = (int)b.Y;
                    _set.WinW = (int)b.Width; _set.WinH = (int)b.Height;
                }
                else if (_set.WinW == 0)
                {
                    _set.WinX = (int)b.X; _set.WinY = (int)b.Y;
                    _set.WinW = (int)b.Width; _set.WinH = (int)b.Height;
                }
                _set.SideOpen = SidePanel.Visibility == Visibility.Visible;
                _set.ControlsHidden = CtrlRow1.Visibility != Visibility.Visible;
            }
            catch (Exception ex) { AppPaths.Log("save geometry: " + ex.Message); }
        }

        void RestoreGeometry()
        {
            try
            {
                if (_set.WinW >= 400 && _set.WinH >= 300)
                {
                    double x = _set.WinX, y = _set.WinY;
                    bool onScreen = x > -10000 && y > -10000 &&
                        x < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80 &&
                        y < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;
                    if (onScreen)
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual;
                        Left = x; Top = y;
                    }
                    Width = Math.Max(MinWidth, _set.WinW);
                    Height = Math.Max(MinHeight, _set.WinH);
                }
                if (_set.WinMax) WindowState = WindowState.Maximized;
                if (!_set.SideOpen) { SidePanel.Visibility = Visibility.Collapsed; SideCol.Width = new GridLength(0); }
                if (_set.ControlsHidden && CtrlRow1 != null)
                {
                    CtrlRow1.Visibility = Visibility.Collapsed;
                    CtrlRow2.Visibility = Visibility.Collapsed;
                    BtnCollapse.Content = "\u25B4";
                    BtnCollapse.ToolTip = "Show the control buttons";
                }
            }
            catch (Exception ex) { AppPaths.Log("restore geometry: " + ex.Message); }
        }

        // ------------------------------------------------------------ session counters
        void SessionRoll()
        {
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            if (_set.SessionDay != today)
            {
                _set.SessionDay = today;
                _set.SessionSeconds = 0;
                _set.SessionWords = 0;
                _set.SessionReplays = 0;
                _set.SessionVideos = 0;
            }
        }

        void SessionAddSeconds(double s)
        {
            SessionRoll();
            _set.SessionSeconds += s;
        }

        void SessionCountVideo()
        {
            SessionRoll();
            _set.SessionVideos++;
        }

        void SessionCountWord()
        {
            SessionRoll();
            _set.SessionWords++;
        }

        void SessionCountReplay()
        {
            SessionRoll();
            _set.SessionReplays++;
        }

        void ShowSessionStats()
        {
            SessionRoll();
            double mins = _set.SessionSeconds / 60.0;
            var lines = new List<string>
            {
                "Today (" + _set.SessionDay + ")",
                "",
                "Watched:        " + (mins >= 60 ? (mins / 60.0).ToString("0.0", CultureInfo.InvariantCulture) + " hours" : mins.ToString("0", CultureInfo.InvariantCulture) + " minutes"),
                "Videos opened:  " + _set.SessionVideos,
                "Words saved:    " + _set.SessionWords,
                "Lines replayed: " + _set.SessionReplays
            };
            if (_set.SessionWords > 0 && mins > 0.5)
                lines.Add("");
            if (_set.SessionWords > 0 && mins > 0.5)
                lines.Add("That is " + (_set.SessionWords / mins).ToString("0.0", CultureInfo.InvariantCulture) + " new words per minute of video.");
            lines.Add("");
            lines.Add("Counters start again each day. Saved words stay in your list.");
            var tb = new TextBox
            {
                Text = string.Join("\n", lines), IsReadOnly = true, BorderThickness = new Thickness(0),
                Margin = new Thickness(16), FontFamily = new FontFamily("Consolas"), FontSize = 14,
                Background = Brushes.Transparent, TextWrapping = TextWrapping.NoWrap
            };
            var w = new Window
            {
                Title = "Session", Content = tb, Width = 430, SizeToContent = SizeToContent.Height,
                Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
            };
            w.PreviewKeyDown += (s, a) => { if (a.Key == System.Windows.Input.Key.Escape) w.Close(); };
            w.ShowDialog();
        }

        // ------------------------------------------------------------ small actions
        void OpenVideoFolder()
        {
            try
            {
                if (string.IsNullOrEmpty(_videoPath) || !File.Exists(_videoPath)) { Toast("Open a video first", 1600); return; }
                Process.Start("explorer.exe", "/select,\"" + _videoPath + "\"");
            }
            catch (Exception ex) { Toast("Could not open the folder: " + ex.Message, 3000); }
        }

        void OpenLogFile()
        {
            try
            {
                if (!File.Exists(AppPaths.LogFile)) { Toast("The log is empty - nothing has gone wrong yet.", 2200); return; }
                Process.Start("notepad.exe", "\"" + AppPaths.LogFile + "\"");
            }
            catch (Exception ex) { Toast("Could not open the log: " + ex.Message, 3000); }
        }

        void CopyDiagnostics()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("VidLingo " + Packs.Version);
                sb.AppendLine("Windows " + Environment.OSVersion.VersionString);
                sb.AppendLine("64-bit process: " + Environment.Is64BitProcess);
                sb.AppendLine("Packs folder: " + Packs.Root);
                foreach (var p in Packs.All) sb.AppendLine("  " + p.Id + ": " + (Packs.Installed(p) ? "installed" : "missing"));
                sb.AppendLine("Dictionary: " + (_dict != null && _dict.Available ? "ok" : "missing"));
                sb.AppendLine("Video tools: " + (File.Exists(FF.Exe("ffmpeg")) ? "ok" : "missing"));
                sb.AppendLine("Exact word timing: " + (WordTiming.Ready() ? "ok" : "missing"));
                sb.AppendLine("Current video: " + (_videoPath ?? ""));
                sb.AppendLine();
                sb.AppendLine("Last log lines:");
                try
                {
                    var tail = File.Exists(AppPaths.LogFile) ? File.ReadAllLines(AppPaths.LogFile) : new string[0];
                    foreach (var l in tail.Skip(Math.Max(0, tail.Length - 40))) sb.AppendLine(l);
                }
                catch { }
                Clipboard.SetText(sb.ToString());
                Toast("Diagnostics copied to the clipboard", 2200);
            }
            catch (Exception ex) { Toast("Could not copy diagnostics: " + ex.Message, 3000); }
        }

        void CopyFrameToClipboard()
        {
            if (string.IsNullOrEmpty(_videoPath) || !File.Exists(_videoPath)) { Toast("Open a video first", 1600); return; }
            string tmp = Path.Combine(AppPaths.CacheDir, "frame_" + Guid.NewGuid().ToString("N") + ".jpg");
            string video = _videoPath;
            double sec = (_mp?.Time ?? 0) / 1000.0;
            Task.Run(async () =>
            {
                try
                {
                    var r = await FF.Run(FF.Exe("ffmpeg"), new[] { "-y", "-v", "error", "-nostdin", "-ss", sec.ToString("0.###", CultureInfo.InvariantCulture), "-i", video, "-an", "-sn", "-frames:v", "1", "-q:v", "2", tmp });
                    if (r.code != 0 || !File.Exists(tmp)) throw new Exception("the video tools could not read this frame");
                    var bytes = File.ReadAllBytes(tmp);
                    Dispatcher.Invoke(() =>
                    {
                        var bi = new BitmapImage();
                        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = new MemoryStream(bytes); bi.EndInit(); bi.Freeze();
                        Clipboard.SetImage(bi);
                        Toast("Frame copied to the clipboard", 1800);
                    });
                }
                catch (Exception ex) { Dispatcher.Invoke(() => Toast("Could not copy the frame: " + ex.Message, 3000)); }
                finally { try { File.Delete(tmp); } catch { } }
            });
        }


        // ------------------------------------------------------------ update check
        string _updateUrl = "";
        public static string LatestReleasePage = "https://github.com/rhp-build-ssb3fb/vidlingo/releases/latest";

        async void CheckUpdateIfDue()
        {
            try
            {
                var today = DateTime.Now.ToString("yyyy-MM-dd");
                if (_set.UpdateCheckedDay == today) return;
                _set.UpdateCheckedDay = today; _set.Save();
                await Task.Delay(4000);
                using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("VidLingo");
                    var json = await http.GetStringAsync("https://api.github.com/repos/rhp-build-ssb3fb/vidlingo/releases/latest");
                    var m = System.Text.RegularExpressions.Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                    if (!m.Success) return;
                    var tag = m.Groups[1].Value.TrimStart('v');
                    if (!IsNewer(tag, Packs.Version)) return;
                    _updateUrl = LatestReleasePage;
                    Toast("Version " + tag + " is available (you have " + Packs.Version + "). More > Check for updates opens the download page.", 9000);
                }
            }
            catch (Exception ex) { AppPaths.Log("update check: " + ex.Message); }
        }

        static bool IsNewer(string remote, string local)
        {
            try
            {
                var a = remote.Split('.'); var b = local.Split('.');
                for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
                {
                    int x = 0, y = 0;
                    if (i < a.Length) int.TryParse(a[i], out x);
                    if (i < b.Length) int.TryParse(b[i], out y);
                    if (x != y) return x > y;
                }
            }
            catch { }
            return false;
        }

        void CheckUpdateNow()
        {
            try { Process.Start(LatestReleasePage); } catch (Exception ex) { Toast("Could not open the browser: " + ex.Message, 3000); }
        }

        // ------------------------------------------------------------ bilingual SRT
        void ExportBilingualSrt()
        {
            if (_en == null || _en.Count == 0) { Toast("Load English subtitles first", 2000); return; }
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Subtitle file|*.srt",
                FileName = (string.IsNullOrEmpty(_videoPath) ? "subtitles" : Path.GetFileNameWithoutExtension(_videoPath)) + ".bilingual.srt"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                var sb = new System.Text.StringBuilder();
                int n = 0;
                foreach (var c in _en)
                {
                    n++;
                    var ar = ArabicFor(c);
                    sb.AppendLine(n.ToString());
                    sb.AppendLine(SrtTime(c.Start) + " --> " + SrtTime(c.End));
                    sb.AppendLine((c.Text ?? "").Trim());
                    if (!string.IsNullOrWhiteSpace(ar)) sb.AppendLine(ar.Trim());
                    sb.AppendLine();
                }
                File.WriteAllText(dlg.FileName, sb.ToString(), new System.Text.UTF8Encoding(true));
                Toast("Saved " + n + " lines with the Arabic under each: " + Path.GetFileName(dlg.FileName), 4000);
            }
            catch (Exception ex) { Toast("Could not save: " + ex.Message, 3500); }
        }

        static string SrtTime(double sec)
        {
            if (sec < 0) sec = 0;
            var t = TimeSpan.FromSeconds(sec);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}", (int)t.TotalHours, t.Minutes, t.Seconds, t.Milliseconds);
        }

        // ------------------------------------------------------------ line bookmarks
        readonly List<double> _bookmarks = new List<double>();

        void ToggleBookmark()
        {
            if (_en.Count == 0 || _mp == null) { Toast("Load English subtitles first", 1800); return; }
            double t = _mp.Time / 1000.0 + _offset;
            int idx = FindCue(_en, t);
            double at = idx >= 0 ? _en[idx].Start : t;
            var hit = _bookmarks.FirstOrDefault(b => Math.Abs(b - at) < 0.5);
            if (hit > 0 || _bookmarks.Any(b => Math.Abs(b - at) < 0.5))
            {
                _bookmarks.RemoveAll(b => Math.Abs(b - at) < 0.5);
                Toast("Bookmark removed (" + _bookmarks.Count + " left)", 1500);
            }
            else
            {
                _bookmarks.Add(at);
                _bookmarks.Sort();
                Toast("Bookmarked at " + Util.FmtTime(at) + " (" + _bookmarks.Count + " total)", 1800);
            }
        }

        void JumpBookmark(int dir)
        {
            if (_bookmarks.Count == 0) { Toast("No bookmarks yet - press F2 on a line", 2000); return; }
            double now = (_mp?.Time ?? 0) / 1000.0 + _offset;
            double target = double.NaN;
            if (dir > 0) { foreach (var b in _bookmarks) if (b > now + 0.4) { target = b; break; } }
            else { for (int i = _bookmarks.Count - 1; i >= 0; i--) if (_bookmarks[i] < now - 0.4) { target = _bookmarks[i]; break; } }
            if (double.IsNaN(target)) { Toast(dir > 0 ? "No bookmark after this point" : "No bookmark before this point", 1800); return; }
            SeekMs((long)((target - _offset) * 1000) + 30);
            Toast("Bookmark " + Util.FmtTime(target), 1200);
        }

        // ------------------------------------------------------------ listening mode
        bool _listenMode;
        void ToggleListeningMode()
        {
            _listenMode = !_listenMode;
            ApplyListeningMode();
            Toast(_listenMode ? "Listening mode: English hidden, Arabic kept. Try to hear the line first." : "Listening mode off", 2400);
        }

        void ApplyListeningMode()
        {
            try
            {
                SubEn.Visibility = _listenMode ? Visibility.Collapsed : Visibility.Visible;
                SubAr.Visibility = _listenMode && !_set.ShowAr ? Visibility.Collapsed : Visibility.Visible;
            }
            catch { }
        }

        // ------------------------------------------------------------ last video on startup
        void OpenLastVideoIfWanted()
        {
            try
            {
                if (!_set.ResumeEnabled) return;
                if (!string.IsNullOrEmpty(App.StartFile)) return;
                if (_set.Recent == null || _set.Recent.Count == 0) return;
                var last = _set.Recent[0];
                if (File.Exists(last) && MessageBox.Show("Continue with " + Path.GetFileName(last) + "?", "VidLingo", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    OpenFromUser(last);
            }
            catch (Exception ex) { AppPaths.Log("open last: " + ex.Message); }
        }


        // ------------------------------------------------------------ Open With
        // Writes the per-user registration Windows reads for the "Open with" list, so the player
        // shows up when he right-clicks a video. No admin rights and nothing else on the machine changes.
        void RegisterOpenWith()
        {
            try
            {
                string exe = System.Reflection.Assembly.GetEntryAssembly().Location;
                using (var apps = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + Path.GetFileName(exe)))
                {
                    apps.SetValue("FriendlyAppName", "VidLingo - learn English from videos");
                    using (var types = apps.CreateSubKey("SupportedTypes"))
                        foreach (var ext in new[] { ".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v", ".ts", ".wmv" })
                            types.SetValue(ext, "");
                    using (var cmd = apps.CreateSubKey(@"shell\open\command"))
                        cmd.SetValue("", "\"" + exe + "\" \"%1\"");
                }
                Toast("Added to the Open With list. Right-click a video and choose Open with > VidLingo.", 5000);
            }
            catch (Exception ex) { Toast("Could not add it to Open With: " + ex.Message, 4000); }
        }

        void UnregisterOpenWith()
        {
            try
            {
                string exe = System.Reflection.Assembly.GetEntryAssembly().Location;
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\" + Path.GetFileName(exe), false);
                Toast("Removed from the Open With list", 2500);
            }
            catch (Exception ex) { Toast("Could not remove it: " + ex.Message, 3000); }
        }

        // Copies the word card as plain text, ready to paste into a chat or a note.
        void CopyWordCard(string head, DictResult r, string onlineAr)
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine(head);
                if (!string.IsNullOrEmpty(r.Ipa)) sb.AppendLine("/" + r.Ipa.Trim('/') + "/");
                string ar = r.Found ? r.ArabicSummary(4) : (onlineAr ?? "");
                if (!string.IsNullOrEmpty(ar)) sb.AppendLine(ar);
                if (r.Found)
                {
                    foreach (var b in r.Blocks.Take(3))
                    {
                        foreach (var g in b.Glosses.Take(2))
                            sb.AppendLine("- " + (string.IsNullOrEmpty(b.Pos) ? "" : "(" + b.Pos + ") ") + g);
                    }
                }
                var text = sb.ToString().TrimEnd();
                if (text.Length == 0) { Toast("Nothing to copy yet", 1500); return; }
                Clipboard.SetText(text);
                Toast("Copied: " + head, 1600);
            }
            catch (Exception ex) { Toast("Could not copy: " + ex.Message, 3000); }
        }

        void ShowChapters()
        {
            var cm = NewMenu(BtnMore);
            int n = 0;
            try { n = _mp?.ChapterCount ?? 0; } catch { n = 0; }
            if (n <= 0) { Toast("This video has no chapters.", 2000); return; }
            int cur = -1;
            try { cur = _mp.Chapter; } catch { }
            for (int i = 0; i < n; i++)
            {
                int idx = i;
                cm.Items.Add(Mi("Chapter " + (i + 1), () => { try { _mp.Chapter = idx; _curEn = -2; } catch { } Toast("Chapter " + (idx + 1), 1200); }, i == cur));
            }
            cm.IsOpen = true;
        }
    }
}
