using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;
using Microsoft.Win32;

namespace VidLingo
{
    // Player features: keyboard, seeking, speed, loops, playlist, resume, menus, drag and drop, previews.
    public partial class MainWindow
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int StrCmpLogicalW(string a, string b);

        static readonly string[] VideoExts = { ".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v", ".ts", ".m2ts", ".wmv", ".flv", ".mpg", ".mpeg", ".3gp", ".ogv" };
        static readonly string[] SubExts = { ".srt", ".ass", ".ssa", ".vtt", ".sub" };
        static readonly double[] Speeds = { 0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0 };

        Window _ow;                       // the transparent window LibVLCSharp puts over the video
        bool _subsVisible = true;
        double _speed = 1.0;
        double _abA = -1, _abB = -1;
        int _loopCue = -1;
        int _apDone = -1;
        long _pendingSeekMs = -1;
        int _resumeTick;
        List<string> _playlist = new List<string>();
        int _plIdx = -1;
        bool _sideWasVisible = true;
        DispatcherTimer _fsTimer;
        bool _trSync;
        int _trCount = -1;
        List<Cue> _trFor;

        // ------------------------------------------------------------ setup
        void InitPlayer()
        {
            SpeedBox.ItemsSource = Speeds.Select(s => s.ToString("0.##", CultureInfo.InvariantCulture) + "x").ToList();
            SpeedBox.SelectedIndex = Array.IndexOf(Speeds, 1.0);
            SpeedBox.SelectionChanged += (s, a) => { if (SpeedBox.SelectedIndex >= 0) SetSpeed(Speeds[SpeedBox.SelectedIndex], false); };

            BtnB30.Click += (s, a) => SeekRel(-30); BtnB10.Click += (s, a) => SeekRel(-10); BtnB5.Click += (s, a) => SeekRel(-5);
            BtnF5.Click += (s, a) => SeekRel(5); BtnF10.Click += (s, a) => SeekRel(10); BtnF30.Click += (s, a) => SeekRel(30);
            BtnPrevFile.Click += (s, a) => PlayAt(_plIdx - 1);
            BtnNextFile.Click += (s, a) => PlayAt(_plIdx + 1);
            BtnMute.Click += (s, a) => ToggleMute();
            BtnRecent.Click += (s, a) => ShowRecentMenu();
            BtnSubMenu.Click += (s, a) => ShowSubMenu();
            BtnMore.Click += (s, a) => ShowMoreMenu();
            ChkLoop.Click += (s, a) => SetLoopLine(ChkLoop.IsChecked == true);
            ChkKaraoke.Click += (s, a) =>
            {
                _set.Karaoke = ChkKaraoke.IsChecked == true;
                _set.Save();
                Toast(_set.Karaoke ? "Word highlight on" : "Word highlight off", 1400);
            };
            var colour = new ContextMenu();
            foreach (var pair in new[]
            {
                new[] { "#7734C759", "Green" }, new[] { "#77FFD54F", "Yellow" }, new[] { "#773FA9F5", "Blue" },
                new[] { "#77FF8A65", "Orange" }, new[] { "#77B15CF2", "Purple" }, new[] { "#77FF5252", "Red" }
            })
            {
                var hex = pair[0]; var name = pair[1];
                var mi = new MenuItem { Header = name };
                mi.Click += (s, a) => { _set.KaraokeColor = hex; _set.Karaoke = true; ChkKaraoke.IsChecked = true; _set.Save(); Toast("Highlight colour: " + name, 1400); };
                colour.Items.Add(mi);
            }
            ChkKaraoke.ContextMenu = colour;
            ChkAutoPause.Click += (s, a) => { _apDone = -1; Toast(ChkAutoPause.IsChecked == true ? "Pause after each line: on" : "Pause after each line: off", 1500); };
            NavPlay.Click += (s, a) => { _view = "play"; RefreshPanel(); };
            NavTr.Click += (s, a) => { _view = "tr"; RefreshPanel(); };
            PlAdd.Click += (s, a) => AddVideosDialog();
            PlClear.Click += (s, a) => { _playlist.Clear(); _plIdx = -1; FillPlaylist(); };
            PlayList.MouseDoubleClick += (s, a) => { if (PlayList.SelectedIndex >= 0) PlayAt(PlayList.SelectedIndex); };
            TrList.SelectionChanged += (s, a) =>
            {
                if (_trSync || TrList.SelectedIndex < 0 || _en.Count == 0 || _mp == null) return;
                int i = TrList.SelectedIndex;
                if (i < _en.Count) { SeekMs((long)((_en[i].Start - _offset) * 1000) + 30); if (_loopCue >= 0) _loopCue = i; }
            };

            // seek bar: hover preview
            Seek.MouseMove += (s, a) => ShowPreview(a.GetPosition(Seek).X);
            Seek.MouseLeave += (s, a) => { PrevPop.IsOpen = false; };

            // mouse on the video
            Overlay.PreviewMouseWheel += OnVideoWheel;
            Overlay.MouseMove += (s, a) => { if (_fullscreen) ShowBarTemporarily(); };
            _fsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
            _fsTimer.Tick += (s, a) => { _fsTimer.Stop(); if (_fullscreen) ControlsBar.Visibility = Visibility.Collapsed; };

            // key handling that works no matter which window has focus
            ComponentDispatcher.ThreadPreprocessMessage += OnPreprocess;
            Closing += (s, a) => { ComponentDispatcher.ThreadPreprocessMessage -= OnPreprocess; };

            // drag and drop on the main window and on the video overlay window
            AllowDrop = true; Video.AllowDrop = true;
            DragEnter += OnDragOverFiles; DragOver += OnDragOverFiles; Drop += OnDropFiles;
            Dispatcher.BeginInvoke(new Action(HookOverlayWindow), DispatcherPriority.ApplicationIdle);
            Overlay.Loaded += (s, a) => HookOverlayWindow();

            if (_mp != null) _mp.EndReached += (s, a) => Dispatcher.BeginInvoke(new Action(OnEnded));
            ApplySubStyle();
            FillPlaylist();
        }

        void HookOverlayWindow()
        {
            try
            {
                var w = Window.GetWindow(Overlay);
                if (w == null || w == this || w == _ow) return;
                _ow = w;
                w.AllowDrop = true;
                w.DragEnter += OnDragOverFiles; w.DragOver += OnDragOverFiles; w.Drop += OnDropFiles;
            }
            catch (Exception ex) { AppPaths.Log("hook overlay: " + ex.Message); }
        }

        // ------------------------------------------------------------ keyboard
        void OnPreprocess(ref MSG msg, ref bool handled)
        {
            if (msg.message != 0x0100 || handled) return;     // WM_KEYDOWN
            if (!(IsActive || (_ow != null && _ow.IsActive))) return;
            var fe0 = Keyboard.FocusedElement;
            if (fe0 is TextBox || fe0 is MenuItem || fe0 is ContextMenu) return;
            var key = KeyInterop.KeyFromVirtualKey((int)msg.wParam);
            if (HandleKey(key, Keyboard.Modifiers)) handled = true;
        }

        bool HandleKey(Key k, ModifierKeys m)
        {
            bool ctrl = (m & ModifierKeys.Control) != 0, shift = (m & ModifierKeys.Shift) != 0, alt = (m & ModifierKeys.Alt) != 0;
            if (alt) return false;
            if (ctrl)
            {
                switch (k)
                {
                    case Key.Left: SeekRel(-30); return true;
                    case Key.Right: SeekRel(30); return true;
                    case Key.O: OpenDialog(); return true;
                    case Key.G: GoToTimeDialog(); return true;
                    case Key.L: ToggleListeningMode(); return true;
                    case Key.C: CopyLine(); return true;
                    case Key.PageUp: if (_mp != null) { _mp.PreviousChapter(); Toast("Previous chapter", 1000); } return true;
                    case Key.PageDown: if (_mp != null) { _mp.NextChapter(); Toast("Next chapter", 1000); } return true;
                    case Key.OemPlus: case Key.Add: AudioDelay(100); return true;
                    case Key.OemMinus: case Key.Subtract: AudioDelay(-100); return true;
                    default: return false;
                }
            }
            if (k >= Key.D0 && k <= Key.D9)
            {
                if (_mp != null && _mp.Length > 0) SeekMs((long)((k - Key.D0) / 10.0 * _mp.Length));
                return true;
            }
            switch (k)
            {
                case Key.Space: TogglePlay(); return true;
                case Key.Left: SeekRel(shift ? -10 : -5); return true;
                case Key.Right: SeekRel(shift ? 10 : 5); return true;
                case Key.Up: if (shift) MoveSub(8); else ChangeVolume(5); return true;
                case Key.Down: if (shift) MoveSub(-8); else ChangeVolume(-5); return true;
                case Key.Home: SeekMs(0); return true;
                case Key.A: JumpCue(-1); return true;
                case Key.D: JumpCue(1); return true;
                case Key.R: ReplayCue(); return true;
                case Key.C: SetLoopLine(_loopCue < 0); return true;
                case Key.B: ChkAutoPause.IsChecked = ChkAutoPause.IsChecked != true; _apDone = -1; Toast(ChkAutoPause.IsChecked == true ? "Pause after each line: on" : "Pause after each line: off", 1500); return true;
                case Key.L: if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { OpenLearn(); return true; } CycleAB(); return true;
                case Key.F: case Key.F11: case Key.Enter: ToggleFullscreen(); return true;
                case Key.Escape:
                    if (PopupHost.Visibility == Visibility.Visible) ClosePopup();
                    else if (_fullscreen) ToggleFullscreen();
                    return true;
                case Key.M: ToggleMute(); return true;
                case Key.OemOpenBrackets: StepSpeed(-1); return true;
                case Key.OemCloseBrackets: StepSpeed(1); return true;
                case Key.Oem5: case Key.Back: SetSpeed(1.0, true); return true;
                case Key.OemPeriod: FrameStep(1); return true;
                case Key.OemComma: FrameStep(-1); return true;
                case Key.S: Screenshot(); return true;
                case Key.T: ToggleTopmost(); return true;
                case Key.W: ToggleWand(); return true;
                case Key.V: _subsVisible = !_subsVisible; _curEn = -2; Toast(_subsVisible ? "Subtitles shown" : "Subtitles hidden", 1200); return true;
                case Key.H: _set.ShowAr = !_set.ShowAr; _curEn = -2; Toast(_set.ShowAr ? "Arabic line shown" : "Arabic line hidden", 1200); return true;
                case Key.J: CycleBox(EnBox, "English subtitles"); return true;
                case Key.U: CycleBox(ArBox, "Arabic subtitles"); return true;
                case Key.K: CycleBox(AudioBox, "Audio track"); return true;
                case Key.Z: ChangeOffset(-0.1); return true;
                case Key.X: ChangeOffset(0.1); return true;
                case Key.OemPlus: case Key.Add: ChangeFont(2); return true;
                case Key.OemMinus: case Key.Subtract: ChangeFont(-2); return true;
                case Key.PageUp: PlayAt(_plIdx - 1); return true;
                case Key.PageDown: PlayAt(_plIdx + 1); return true;
                case Key.Tab: ToggleSide(); return true;
                case Key.F2: ToggleBookmark(); return true;
                case Key.F3: JumpBookmark(1); return true;
                case Key.F4: JumpBookmark(-1); return true;
                case Key.F1: ShowShortcuts(); return true;
                case Key.OemQuestion: ShowShortcuts(); return true;
            }
            return false;
        }

        // ------------------------------------------------------------ seeking
        void SeekMs(long ms)
        {
            if (_mp == null || _media == null) return;
            long len = _mp.Length;
            if (ms < 0) ms = 0;
            if (len > 0 && ms > len - 200) ms = Math.Max(0, len - 200);
            if (_mp.State == VLCState.Ended || _mp.State == VLCState.Stopped) { _pendingSeekMs = ms; _mp.Play(_media); }
            else _mp.Time = ms;
            _curEn = -2; _apDone = -1;
        }

        void SeekRel(double sec)
        {
            if (_mp == null || _media == null) return;
            if (_loopCue >= 0) SetLoopLine(false);
            long target = _mp.Time + (long)(sec * 1000);
            SeekMs(target);
            Toast((sec > 0 ? ">> +" : "<< ") + sec.ToString("0.#", CultureInfo.InvariantCulture) + " s    " + Util.FmtTime(Math.Max(0, target) / 1000.0) + " / " + Util.FmtTime(_mp.Length / 1000.0), 1200);
        }

        void FrameStep(int dir)
        {
            if (_mp == null || _media == null) return;
            if (_mp.IsPlaying) _mp.Pause();
            if (dir > 0) _mp.NextFrame();
            else
            {
                float fps = _mp.Fps; if (fps < 1 || fps > 240) fps = 25;
                _mp.Time = Math.Max(0, _mp.Time - (long)Math.Round(1000.0 / fps) - 1);
            }
            _curEn = -2;
            Toast(dir > 0 ? "Next frame" : "Previous frame", 700);
        }

        void GoToTimeDialog()
        {
            var tb = new TextBox { Margin = new Thickness(0, 8, 0, 8), FontSize = 16, Text = Util.FmtTime((_mp?.Time ?? 0) / 1000.0) };
            var ok = new Button { Content = "Go", IsDefault = true, Width = 70, Padding = new Thickness(0, 4, 0, 4) };
            var panel = new StackPanel { Margin = new Thickness(14) };
            panel.Children.Add(new TextBlock { Text = "Go to time (mm:ss, h:mm:ss or seconds)" });
            panel.Children.Add(tb); panel.Children.Add(ok);
            var w = new Window { Title = "Go to time", Content = panel, Width = 320, SizeToContent = SizeToContent.Height, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
            ok.Click += (s, a) =>
            {
                var parts = tb.Text.Trim().Split(':');
                double sec = 0; bool good = true;
                foreach (var p in parts)
                {
                    if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) { good = false; break; }
                    sec = sec * 60 + v;
                }
                if (good) { SeekMs((long)(sec * 1000)); w.Close(); } else tb.SelectAll();
            };
            w.Loaded += (s, a) => { tb.Focus(); tb.SelectAll(); };
            w.ShowDialog();
        }

        // seek bar preview with thumbnail
        readonly Dictionary<int, BitmapImage> _thumbs = new Dictionary<int, BitmapImage>();
        DispatcherTimer _thumbTimer;
        double _prevSec;
        string _thumbVideo = "";

        void ShowPreview(double x)
        {
            if (_mp == null || _mp.Length <= 0 || string.IsNullOrEmpty(_videoPath)) return;
            double w = Math.Max(1, Seek.ActualWidth);
            double frac = Math.Min(1, Math.Max(0, x / w));
            _prevSec = frac * _mp.Length / 1000.0;
            PrevTime.Text = Util.FmtTime(_prevSec);
            int ci = _en.Count > 0 ? FindCue(_en, _prevSec + _offset) : -1;
            PrevCue.Text = ci >= 0 ? _en[ci].Text : "";
            PrevPop.HorizontalOffset = Math.Max(-20, Math.Min(w - 180, x - 100));
            PrevPop.VerticalOffset = -(PrevPop.Child is FrameworkElement fe && fe.ActualHeight > 10 ? fe.ActualHeight + 6 : 160);
            if (_thumbVideo != _videoPath) { _thumbs.Clear(); _thumbVideo = _videoPath; }
            int bucket = (int)(_prevSec / 4);
            if (_thumbs.TryGetValue(bucket, out var img)) PrevImg.Source = img;
            PrevPop.IsOpen = true;
            if (!_thumbs.ContainsKey(bucket))
            {
                if (_thumbTimer == null)
                {
                    _thumbTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
                    _thumbTimer.Tick += async (s, a) => { _thumbTimer.Stop(); await LoadThumb(_prevSec); };
                }
                _thumbTimer.Stop(); _thumbTimer.Start();
            }
        }

        async Task LoadThumb(double sec)
        {
            string video = _videoPath;
            int bucket = (int)(sec / 4);
            string tmp = Path.Combine(AppPaths.CacheDir, "thumb_" + Guid.NewGuid().ToString("N") + ".jpg");
            try
            {
                var r = await FF.Run(FF.Exe("ffmpeg"), new[] { "-y", "-v", "error", "-nostdin", "-ss", (bucket * 4.0).ToString("0.###", CultureInfo.InvariantCulture), "-i", video, "-an", "-sn", "-frames:v", "1", "-vf", "scale=192:-2", "-q:v", "6", tmp });
                if (r.code != 0 || !File.Exists(tmp) || video != _videoPath) return;
                var bytes = File.ReadAllBytes(tmp);
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = new MemoryStream(bytes); bi.EndInit(); bi.Freeze();
                _thumbs[bucket] = bi;
                if ((int)(_prevSec / 4) == bucket) PrevImg.Source = bi;
            }
            catch (Exception ex) { AppPaths.Log("thumb: " + ex.Message); }
            finally { try { File.Delete(tmp); } catch { } }
        }

        // ------------------------------------------------------------ volume, speed
        void ChangeVolume(int d)
        {
            if (_mp == null) return;
            int v = (int)Math.Max(0, Math.Min(150, Vol.Value + d));
            Vol.Value = v; _mp.Volume = v;
            if (_mp.Mute && d > 0) { _mp.Mute = false; }
            Toast("Volume " + v + "%", 900);
        }

        void OnVideoWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.OriginalSource is DependencyObject d)
            {
                for (var p = d; p != null; p = (p is Visual || p is System.Windows.Media.Media3D.Visual3D) ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
                    if (p == PopupHost) return;
            }
            ChangeVolume(e.Delta > 0 ? 5 : -5);
            e.Handled = true;
        }

        void ToggleMute()
        {
            if (_mp == null) return;
            _mp.Mute = !_mp.Mute;
            Toast(_mp.Mute ? "Muted" : "Sound on", 900);
        }

        void SetSpeed(double sp, bool updateBox)
        {
            _speed = sp;
            try
            {
                if (!string.IsNullOrEmpty(_videoPath))
                {
                    if (_set.SpeedPerVideo == null) _set.SpeedPerVideo = new Dictionary<string, double>();
                    _set.SpeedPerVideo[_videoPath.ToLowerInvariant()] = sp;
                }
            }
            catch { }
            if (_mp != null) _mp.SetRate((float)sp);
            int i = Array.FindIndex(Speeds, x => Math.Abs(x - sp) < 0.001);
            if (i >= 0 && SpeedBox.SelectedIndex != i) SpeedBox.SelectedIndex = i;
            Toast("Speed " + sp.ToString("0.##", CultureInfo.InvariantCulture) + "x", 900);
        }

        void StepSpeed(int dir)
        {
            int i = Array.FindIndex(Speeds, x => Math.Abs(x - _speed) < 0.001);
            if (i < 0) i = Array.IndexOf(Speeds, 1.0);
            i = Math.Max(0, Math.Min(Speeds.Length - 1, i + dir));
            SetSpeed(Speeds[i], true);
        }

        void AudioDelay(int ms)
        {
            if (_mp == null) return;
            long cur = _mp.AudioDelay + ms * 1000L;
            _mp.SetAudioDelay(cur);
            Toast("Audio delay " + (cur / 1000) + " ms", 1200);
        }

        // ------------------------------------------------------------ loops
        void CycleAB()
        {
            if (_mp == null || _media == null) return;
            double now = _mp.Time / 1000.0;
            if (_abA < 0) { _abA = now; Toast("A-B loop: A set at " + Util.FmtTime(now), 1800); }
            else if (_abB < 0) { _abB = now; if (_abB <= _abA + 0.2) { _abA = _abB = -1; Toast("A-B loop cleared", 1200); } else Toast("A-B loop on: " + Util.FmtTime(_abA) + " - " + Util.FmtTime(_abB), 2000); }
            else { _abA = _abB = -1; Toast("A-B loop cleared", 1200); }
        }

        void SetLoopLine(bool on)
        {
            ChkLoop.IsChecked = on;
            if (on)
            {
                if (_en.Count == 0 || _mp == null) { ChkLoop.IsChecked = false; Toast("Load English subtitles first.", 2000); return; }
                double t = _mp.Time / 1000.0 + _offset;
                int idx = FindCue(_en, t);
                if (idx < 0) idx = Math.Max(0, _en.FindLastIndex(c => c.End <= t));
                _loopCue = idx; Toast("Looping this line (C to stop)", 1800);
            }
            else if (_loopCue >= 0) { _loopCue = -1; Toast("Line loop off", 1200); }
        }

        void TickLoops(double now)
        {
            if (_mp == null) return;
            if (_abA >= 0 && _abB > _abA && now >= _abB) { _mp.Time = (long)(_abA * 1000); return; }
            double t = now + _offset;
            if (_loopCue >= 0 && _loopCue < _en.Count && _mp.IsPlaying && t >= _en[_loopCue].End - 0.03)
            {
                _mp.Time = (long)((_en[_loopCue].Start - _offset) * 1000) + 20; _curEn = -2; return;
            }
            if (ChkAutoPause.IsChecked == true && _en.Count > 0 && _mp.IsPlaying)
            {
                int idx = FindCue(_en, t);
                if (idx >= 0 && idx != _apDone && t >= _en[idx].End - 0.15 && _loopCue < 0)
                {
                    _apDone = idx; _mp.SetPause(true);
                }
            }
        }

        // ------------------------------------------------------------ misc actions
        void ChangeOffset(double d) { _offset += d; _curEn = -2; Toast("Subtitle offset " + _offset.ToString("+0.0#;-0.0#;0.0", CultureInfo.InvariantCulture) + " s", 1500); }

        void ChangeFont(double d)
        {
            SubEn.FontSize = Math.Max(14, Math.Min(80, SubEn.FontSize + d));
            SubAr.FontSize = Math.Round(SubEn.FontSize * 0.8);
            Toast("Subtitle size " + SubEn.FontSize, 900);
        }

        void MoveSub(double d)
        {
            _set.SubBottom = Math.Max(0, Math.Min(400, _set.SubBottom + d)); ApplySubStyle();
        }

        void ApplySubStyle()
        {
            try
            {
                var ff = new FontFamily(string.IsNullOrEmpty(_set.SubFont) ? "Segoe UI" : _set.SubFont);
                SubEn.FontFamily = ff; SubAr.FontFamily = ff;
                SubEn.FontWeight = _set.SubBold ? FontWeights.Bold : FontWeights.Normal;
                SubAr.FontWeight = _set.SubBold ? FontWeights.Bold : FontWeights.Normal;
                SubBox.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Max(0, Math.Min(255, _set.SubBg)), 0, 0, 0));
                SubBox.Margin = new Thickness(40, 0, 40, _set.SubBottom);
            }
            catch (Exception ex) { AppPaths.Log("substyle: " + ex.Message); }
        }

        void CycleBox(ComboBox box, string what)
        {
            int n = box.Items.Count;
            if (n == 0) { Toast("No " + what.ToLowerInvariant() + " available", 1500); return; }
            box.SelectedIndex = (box.SelectedIndex + 1) % n;
            Toast(what + ": " + (box.SelectedItem is TrackDescription td ? td.Name : box.SelectedItem?.ToString()), 2000);
        }

        void Screenshot()
        {
            if (_mp == null || _media == null) return;
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "VidLingo");
                Directory.CreateDirectory(dir);
                var f = Path.Combine(dir, Path.GetFileNameWithoutExtension(_videoPath) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                bool ok = _mp.TakeSnapshot(0, f, 0, 0);
                Toast(ok ? "Screenshot saved: " + f : "Screenshot failed", 3500);
            }
            catch (Exception ex) { Toast("Screenshot failed: " + ex.Message, 3500); }
        }

        void ToggleTopmost()
        {
            Topmost = !Topmost;
            if (_ow != null) _ow.Topmost = Topmost;
            Toast(Topmost ? "Always on top: on" : "Always on top: off", 1500);
        }

        void CopyLine()
        {
            string t = CurrentEnglish();
            if (t.Length == 0) return;
            if (_curArText.Length > 0) t += "\n" + _curArText;
            try { Clipboard.SetText(t); Toast("Subtitle copied", 1200); } catch { }
        }

        void ShowBarTemporarily()
        {
            if (ControlsBar.Visibility != Visibility.Visible) ControlsBar.Visibility = Visibility.Visible;
            _fsTimer.Stop(); _fsTimer.Start();
        }

        // ------------------------------------------------------------ playlist, recent, resume
        void OpenFromUser(string path)
        {
            _playlist = new List<string> { path };
            try
            {
                var dir = Path.GetDirectoryName(path);
                var list = Directory.GetFiles(dir).Where(f => VideoExts.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
                list.Sort((a, b) => StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b)));
                if (list.Count > 1 && list.Count <= 500 && list.Any(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase)))
                    _playlist = list;
            }
            catch { }
            _plIdx = _playlist.FindIndex(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
            if (_plIdx < 0) { _playlist.Add(path); _plIdx = _playlist.Count - 1; }
            FillPlaylist();
            OpenVideo(path);
        }

        void OpenMany(string[] files)
        {
            var vids = files.Where(f => !SubExts.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
            if (vids.Count == 0) return;
            if (vids.Count == 1) { OpenFromUser(vids[0]); return; }
            _playlist = vids; _plIdx = 0;
            FillPlaylist(); OpenVideo(vids[0]);
        }

        void PlayAt(int idx)
        {
            if (_playlist.Count == 0) { Toast("No playlist. Open a video first.", 2000); return; }
            if (idx < 0 || idx >= _playlist.Count) { Toast(idx < 0 ? "This is the first video" : "This is the last video", 1500); return; }
            _plIdx = idx; FillPlaylist(); OpenVideo(_playlist[idx]);
        }

        void OnEnded()
        {
            if (!string.IsNullOrEmpty(_videoPath)) { _set.Resume.Remove(_videoPath.ToLowerInvariant()); }
            if (_set.AutoNext && _plIdx >= 0 && _plIdx + 1 < _playlist.Count) PlayAt(_plIdx + 1);
        }

        void FillPlaylist()
        {
            PlayList.Items.Clear();
            for (int i = 0; i < _playlist.Count; i++)
                PlayList.Items.Add((i == _plIdx ? "\u25B6 " : "    ") + Path.GetFileName(_playlist[i]));
            if (_plIdx >= 0 && _plIdx < PlayList.Items.Count) PlayList.SelectedIndex = _plIdx;
            BtnPrevFile.IsEnabled = _plIdx > 0;
            BtnNextFile.IsEnabled = _plIdx >= 0 && _plIdx + 1 < _playlist.Count;
        }

        void AddVideosDialog()
        {
            var dlg = new OpenFileDialog { Multiselect = true, Filter = "Video files|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.m4v;*.ts;*.m2ts;*.wmv;*.flv;*.mpg;*.mpeg|All files|*.*" };
            if (dlg.ShowDialog() != true) return;
            bool first = _playlist.Count == 0;
            _playlist.AddRange(dlg.FileNames);
            if (first) { _plIdx = 0; OpenVideo(_playlist[0]); }
            FillPlaylist();
        }

        void AddRecent(string path)
        {
            _set.Recent.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
            _set.Recent.Insert(0, path);
            if (_set.Recent.Count > 12) _set.Recent.RemoveRange(12, _set.Recent.Count - 12);
            _set.Save();
        }

        // Full history window: open one again, delete a single entry, or clear the whole list.
        void ShowRecentMenu()
        {
            try
            {
                var f = new RecentForm(_set, OpenFromUser) { Owner = this };
                f.ShowDialog();
            }
            catch (Exception ex) { AppPaths.Log("recent: " + ex.Message); }
        }

        void SaveResume(bool force)
        {
            try
            {
                if (_mp == null || string.IsNullOrEmpty(_videoPath) || !_set.ResumeEnabled) return;
                double len = _mp.Length / 1000.0, now = _mp.Time / 1000.0;
                if (len < 60) return;
                string key = _videoPath.ToLowerInvariant();
                if (now > 10 && now < len - 20) _set.Resume[key] = now; else _set.Resume.Remove(key);
                if (_set.Resume.Count > 300) _set.Resume.Remove(_set.Resume.Keys.First());
                if (force) _set.Save();
            }
            catch { }
        }

        void TickExtra(double now)
        {
            if (_pendingSeekMs >= 0 && _mp != null && _mp.IsPlaying && _mp.Length > 0)
            {
                long ms = _pendingSeekMs; _pendingSeekMs = -1;
                _mp.Time = ms; _curEn = -2;
                if (ms > 10000) Toast("Resumed at " + Util.FmtTime(ms / 1000.0), 2500);
            }
            if (++_resumeTick % 60 == 0) SaveResume(false);
            BtnMute.Content = _mp != null && _mp.Mute ? "Muted" : "Vol";
            TickLoops(now);
            if (_view == "tr") SyncTranscript();
        }

        // ------------------------------------------------------------ transcript
        void FillTranscript()
        {
            _trSync = true;
            TrList.Items.Clear();
            for (int i = 0; i < _en.Count; i++)
            {
                var c = _en[i];
                var sp = new StackPanel { Margin = new Thickness(2, 3, 2, 3) };
                sp.Children.Add(new TextBlock { Text = Util.FmtTime(c.Start) + "   " + c.Text, TextWrapping = TextWrapping.Wrap });
                string ar = ArabicFor(c);
                if (ar.Length > 0) sp.Children.Add(new TextBlock { Text = ar, TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.RightToLeft, Foreground = B("#8A5A00"), Margin = new Thickness(0, 2, 0, 0) });
                TrList.Items.Add(sp);
            }
            _trFor = _en; _trCount = _en.Count;
            _trSync = false;
        }

        void SyncTranscript()
        {
            if (!ReferenceEquals(_trFor, _en) || _trCount != _en.Count) FillTranscript();
            if (_curEn >= 0 && _curEn < TrList.Items.Count && TrList.SelectedIndex != _curEn)
            {
                _trSync = true; TrList.SelectedIndex = _curEn; TrList.ScrollIntoView(TrList.SelectedItem); _trSync = false;
            }
        }

        // ------------------------------------------------------------ drag and drop
        void OnDragOverFiles(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        async void OnDropFiles(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] files) || files.Length == 0) return;
            var subs = files.Where(f => SubExts.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
            var vids = files.Where(f => !subs.Contains(f)).ToList();
            if (vids.Count > 0) { OpenMany(vids.ToArray()); }
            else if (string.IsNullOrEmpty(_videoPath)) { Toast("Drop a video first, then the subtitle file.", 3500); return; }
            if (subs.Count > 0)
            {
                if (vids.Count > 0) await Task.Delay(1500);   // let the new video's own tracks load first
                foreach (var s in subs) await AddSubtitleFile(s);
            }
        }

        // ------------------------------------------------------------ menus
        MenuItem Mi(string header, Action click, bool? check = null, string gesture = null)
        {
            var mi = new MenuItem { Header = header };
            if (gesture != null) mi.InputGestureText = gesture;
            if (check.HasValue) { mi.IsCheckable = true; mi.IsChecked = check.Value; }
            mi.Click += (s, a) => click();
            return mi;
        }

        ContextMenu NewMenu(FrameworkElement target)
        {
            return new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        }

        void ShowSubMenu()
        {
            var cm = NewMenu(BtnSubMenu);
            cm.Items.Add(Mi("Subtitles earlier 0.1 s", () => ChangeOffset(-0.1), null, "Z"));
            cm.Items.Add(Mi("Subtitles later 0.1 s", () => ChangeOffset(0.1), null, "X"));
            cm.Items.Add(Mi("Subtitles earlier 0.5 s", () => ChangeOffset(-0.5)));
            cm.Items.Add(Mi("Subtitles later 0.5 s", () => ChangeOffset(0.5)));
            cm.Items.Add(Mi("Reset delay (now " + _offset.ToString("+0.0#;-0.0#;0.0", CultureInfo.InvariantCulture) + " s)", () => { _offset = 0; _curEn = -2; Toast("Subtitle offset reset", 1200); }));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Bigger text", () => ChangeFont(2), null, "+"));
            cm.Items.Add(Mi("Smaller text", () => ChangeFont(-2), null, "-"));
            var fonts = new MenuItem { Header = "Font" };
            foreach (var f in new[] { "Segoe UI", "Arial", "Tahoma", "Calibri", "Verdana", "Trebuchet MS", "Georgia", "Times New Roman", "Consolas", "Comic Sans MS" })
            {
                var name = f;
                var fi = Mi(f, () => { _set.SubFont = name; ApplySubStyle(); }, _set.SubFont == f);
                fonts.Items.Add(fi);
            }
            cm.Items.Add(fonts);
            cm.Items.Add(Mi("Bold", () => { _set.SubBold = !_set.SubBold; ApplySubStyle(); }, _set.SubBold));
            var bg = new MenuItem { Header = "Background" };
            foreach (var (label, val) in new[] { ("None", 0), ("Light", 90), ("Medium", 176), ("Dark", 235) })
            {
                int v = val;
                bg.Items.Add(Mi(label, () => { _set.SubBg = v; ApplySubStyle(); }, _set.SubBg == v));
            }
            cm.Items.Add(bg);
            cm.Items.Add(Mi("Move up", () => MoveSub(12), null, "Shift+Up"));
            cm.Items.Add(Mi("Move down", () => MoveSub(-12), null, "Shift+Down"));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Show subtitles", () => { _subsVisible = !_subsVisible; _curEn = -2; }, _subsVisible, "V"));
            cm.Items.Add(Mi("Show Arabic line", () => { _set.ShowAr = !_set.ShowAr; _curEn = -2; }, _set.ShowAr, "H"));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Load subtitle file...", () => LoadExternalDialog()));
            cm.IsOpen = true;
        }

        // Measures when each word is really spoken, once per video, and caches it next to the video.
        async void ComputeWordTiming()
        {
            if (string.IsNullOrEmpty(_videoPath) || !File.Exists(_videoPath)) { Toast("Open a video first", 1800); return; }
            if (!WordTiming.Ready())
            {
                Toast("Install the word timing pack first: More > Components", 2600);
                ShowComponents(false);
                return;
            }
            var cache = WordTiming.CacheFor(_videoPath);
            if (cache != null && File.Exists(cache))
            {
                if (MessageBox.Show("Word timings already exist for this video.\r\n\r\nMeasure them again?", "Exact word timing", MessageBoxButton.YesNo) != MessageBoxResult.Yes) { LoadExactWords(); return; }
            }
            try
            {
                Toast("Measuring word timing, this takes about as long as the video...", 4000);
                var prog = new Progress<string>(p => { try { Toast(p, 2200); } catch { } });
                var n = await WordTiming.Compute(_videoPath, prog, System.Threading.CancellationToken.None);
                LoadExactWords();
                Toast(n + " words timed exactly", 2400);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Exact word timing"); }
        }

        void LoadExactWords()
        {
            try { _exactWords = string.IsNullOrEmpty(_videoPath) ? null : WordTiming.Load(_videoPath); }
            catch { _exactWords = null; }
            if (_exactWords != null && _exactWords.Count > 0) Toast(_exactWords.Count + " exact word timings loaded", 1800);
        }

        void ShowMoreMenu()
        {
            var cm = NewMenu(BtnMore);
            cm.Items.Add(Mi("Open video...", () => OpenDialog(), null, "Ctrl+O"));
            cm.Items.Add(Mi("Go to time...", GoToTimeDialog, null, "Ctrl+G"));
            cm.Items.Add(Mi("Screenshot", Screenshot, null, "S"));
            cm.Items.Add(Mi("Copy current frame to clipboard", CopyFrameToClipboard));
            cm.Items.Add(Mi("Chapters", ShowChapters));
            cm.Items.Add(Mi("Bookmark this line", ToggleBookmark, null, "F2"));
            cm.Items.Add(Mi("Next bookmark", () => JumpBookmark(1), null, "F3"));
            cm.Items.Add(Mi("Previous bookmark", () => JumpBookmark(-1), null, "F4"));
            cm.Items.Add(Mi("Listening mode (hide English, keep Arabic)", ToggleListeningMode, _listenMode, "Ctrl+L"));
            cm.Items.Add(Mi("Export bilingual subtitles (English + Arabic)...", ExportBilingualSrt));
            cm.Items.Add(Mi("Copy subtitle text", CopyLine, null, "Ctrl+C"));
            cm.Items.Add(Mi("Always on top", ToggleTopmost, Topmost, "T"));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("A-B loop: " + (_abA < 0 ? "set A" : (_abB < 0 ? "set B" : "clear")), CycleAB, null, "L"));
            cm.Items.Add(Mi("Frame step forward", () => FrameStep(1), null, "."));
            cm.Items.Add(Mi("Frame step back", () => FrameStep(-1), null, ","));
            var ar = new MenuItem { Header = "Aspect ratio" };
            foreach (var a in new[] { "Default", "16:9", "4:3", "21:9", "1:1", "16:10" })
            {
                string v = a;
                ar.Items.Add(Mi(a, () => { if (_mp != null) { _mp.AspectRatio = v == "Default" ? null : v; Toast("Aspect ratio: " + v, 1200); } }));
            }
            cm.Items.Add(ar);
            var ad = new MenuItem { Header = "Audio delay" };
            ad.Items.Add(Mi("Audio earlier 100 ms", () => AudioDelay(-100), null, "Ctrl+-"));
            ad.Items.Add(Mi("Audio later 100 ms", () => AudioDelay(100), null, "Ctrl++"));
            ad.Items.Add(Mi("Reset", () => { _mp?.SetAudioDelay(0); Toast("Audio delay reset", 1200); }));
            cm.Items.Add(ad);
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Resume where I left off", () => { _set.ResumeEnabled = !_set.ResumeEnabled; }, _set.ResumeEnabled));
            cm.Items.Add(Mi("Play next video automatically", () => { _set.AutoNext = !_set.AutoNext; }, _set.AutoNext));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Exact word timing for this video...", ComputeWordTiming));
            cm.Items.Add(Mi("Session today...", ShowSessionStats));
            cm.Items.Add(Mi("Check for updates", CheckUpdateNow));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Open the video's folder", OpenVideoFolder));
            cm.Items.Add(Mi("Add to the Windows Open With list", RegisterOpenWith));
            cm.Items.Add(Mi("Remove from the Open With list", UnregisterOpenWith));
            cm.Items.Add(Mi("Open log file", OpenLogFile));
            cm.Items.Add(Mi("Copy diagnostics", CopyDiagnostics));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Components (dictionary, video tools)...", () => ShowComponents(false)));
            cm.Items.Add(Mi("Keyboard shortcuts", ShowShortcuts, null, "F1"));
            cm.IsOpen = true;
        }

        const string ShortcutText =
@"PLAYBACK
Space                 play / pause
Left / Right          seek 5 s back / forward
Shift + Left / Right  seek 10 s
Ctrl + Left / Right   seek 30 s
0 - 9                 jump to 0% - 90% of the video
Home                  go to start
Ctrl + G              go to a time
[  and  ]             slower / faster
\  or Backspace       normal speed
.  and  ,             next frame / previous frame
L                     A-B loop: set A, set B, clear
PageUp / PageDown     previous / next video (Ctrl: chapter)

LEARNING
A / D                 previous / next subtitle line
R                     replay current line
C                     loop current line on / off
B                     pause after each line on / off
Click a word          dictionary popup (star to save)
Ctrl + C              copy the subtitle text
Tab                   show / hide the side panel

SUBTITLES AND AUDIO
J / U                 next English / Arabic subtitle track
K                     next audio track
V                     show / hide subtitles
H                     show / hide the Arabic line
Z / X                 subtitles 0.1 s earlier / later
+ / -                 subtitle text bigger / smaller
Shift + Up / Down     move subtitles up / down
Ctrl + + / Ctrl + -   audio delay +/- 100 ms

WINDOW AND OTHER
F / F11 / Enter       fullscreen (double-click the video too)
Esc                   close popup / leave fullscreen
Up / Down / mouse wheel   volume
M                     mute
S                     screenshot (Pictures\VidLingo)
T                     always on top
Ctrl + O              open a video
F1  or  ?             this list

Drag and drop video files (or several) onto the window to play them.
Drop .srt / .ass / .ssa / .vtt files to load subtitles.";

        void ShowComponents(bool firstRun)
        {
            ComponentsDialog.Show(this, () =>
            {
                _dict = new DictDb(AppPaths.DictDb);
                _curEn = -2;
                Toast("Components installed.", 2500);
                if (_dict.Available) RefreshPanel();
            }, firstRun);
        }

        void ShowShortcuts()
        {
            var tb = new TextBox { Text = ShortcutText, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 13, BorderThickness = new Thickness(0), Margin = new Thickness(12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap };
            var w = new Window { Title = "Keyboard shortcuts", Content = tb, Width = 560, Height = 640, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
            w.PreviewKeyDown += (s, a) => { if (a.Key == Key.Escape || a.Key == Key.F1) w.Close(); };
            w.Show();
        }
    }
}
