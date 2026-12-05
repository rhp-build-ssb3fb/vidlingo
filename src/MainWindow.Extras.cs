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
