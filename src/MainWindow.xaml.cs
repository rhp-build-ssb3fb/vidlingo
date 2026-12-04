using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;
using Microsoft.Win32;

namespace VidLingo
{
    public partial class MainWindow : Window
    {
        LibVLC _lib;
        MediaPlayer _mp;
        MediaPlayer _sfx;
        Media _media;
        readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        readonly Settings _set = Settings.Load();
        DictDb _dict;
        VocabStore _vocab;

        string _videoPath = "";
        ProbeInfo _probe;
        List<Cue> _en = new List<Cue>();
        List<Cue> _ar = new List<Cue>();
        List<SubChoice> _enChoices = new List<SubChoice>();
        List<SubChoice> _arChoices = new List<SubChoice>();
        double _offset;
        int _curEn = -2;
        string _curArText = "";
        bool _seeking, _audioFilled, _fullscreen, _loadingChoice;
        bool _pausedByPopup;
        CancellationTokenSource _loadCts;
        CancellationTokenSource _trCts;

        public MainWindow()
        {
            Core.Initialize();
            InitializeComponent();
            Loaded += OnLoaded;
            Closing += (s, e) =>
            {
                _set.FontSize = SubEn.FontSize; _set.AutoPause = ChkPause.IsChecked == true; _set.Volume = Vol.Value; _set.Save();
                try { _mp?.Stop(); _mp?.Dispose(); _sfx?.Dispose(); _lib?.Dispose(); } catch { }
            };
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _lib = new LibVLC("--no-spu", "--no-osd", "--quiet");
                _mp = new MediaPlayer(_lib);
                _sfx = new MediaPlayer(_lib);
                _sfx.EncounteredError += (s, a) => Dispatcher.BeginInvoke(new Action(() => { if (!string.IsNullOrEmpty(_sfxWord)) Tts.Speak(_sfxWord); }));
                Video.MediaPlayer = _mp;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not start the video engine (LibVLC): " + ex.Message, "VidLingo");
            }
            _dict = new DictDb(AppPaths.DictDb);
            try { _vocab = new VocabStore(); } catch (Exception ex) { AppPaths.Log("vocab: " + ex); MessageBox.Show("Could not open the vocabulary database: " + ex.Message); }
            if (!_dict.Available) Toast("Offline dictionary not found (data\\dict.db). Online fallback only.", 6000);

            SubEn.FontSize = _set.FontSize; SubAr.FontSize = Math.Round(_set.FontSize * 0.8);
            ChkPause.IsChecked = _set.AutoPause;
            Vol.Value = _set.Volume;
            if (_mp != null) _mp.Volume = (int)_set.Volume;

            BtnOpen.Click += (s, a) => OpenDialog();
            BtnPlay.Click += (s, a) => TogglePlay();
            BtnPrev.Click += (s, a) => JumpCue(-1);
            BtnNext.Click += (s, a) => JumpCue(1);
            BtnReplay.Click += (s, a) => ReplayCue();
            BtnFull.Click += (s, a) => ToggleFullscreen();
            BtnSide.Click += (s, a) => ToggleSide();
            BtnCloseSide.Click += (s, a) => ToggleSide();
            BtnDelayM.Click += (s, a) => { _offset -= 0.5; _curEn = -2; Toast("Subtitle offset " + _offset.ToString("+0.0;-0.0;0.0") + "s", 1500); };
            BtnDelayP.Click += (s, a) => { _offset += 0.5; _curEn = -2; Toast("Subtitle offset " + _offset.ToString("+0.0;-0.0;0.0") + "s", 1500); };
            BtnFontM.Click += (s, a) => { SubEn.FontSize = Math.Max(14, SubEn.FontSize - 2); SubAr.FontSize = Math.Round(SubEn.FontSize * 0.8); };
            BtnFontP.Click += (s, a) => { SubEn.FontSize = Math.Min(72, SubEn.FontSize + 2); SubAr.FontSize = Math.Round(SubEn.FontSize * 0.8); };
            BtnLoadSub.Click += (s, a) => LoadExternalDialog();
            Vol.ValueChanged += (s, a) => { if (_mp != null) _mp.Volume = (int)Vol.Value; };
            Seek.PreviewMouseDown += (s, a) => _seeking = true;
            Seek.PreviewMouseUp += (s, a) =>
            {
                _seeking = false;
                if (_mp != null && _mp.Length > 0) _mp.Time = (long)(Seek.Value / 1000.0 * _mp.Length);
                _curEn = -2;
            };
            AudioBox.SelectionChanged += (s, a) => { if (AudioBox.SelectedItem is TrackDescription td && _mp != null) _mp.SetAudioTrack(td.Id); };
            EnBox.SelectionChanged += async (s, a) => { if (!_loadingChoice && EnBox.SelectedItem is SubChoice c) await ApplyChoice(c, true); };
            ArBox.SelectionChanged += async (s, a) => { if (!_loadingChoice && ArBox.SelectedItem is SubChoice c) await ApplyChoice(c, false); };
            Overlay.MouseLeftButtonDown += (s, a) =>
            {
                if (a.OriginalSource == Overlay)
                {
                    if (PopupHost.Visibility == Visibility.Visible) ClosePopup();
                    else TogglePlay();
                }
            };
            PreviewKeyDown += OnKey;
            Overlay.PreviewKeyDown += OnKey;
            Drop += (s, a) =>
            {
                if (a.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) OpenVideo(f[0]);
            };
            InitPanel();
            _timer.Tick += (s, a) => Tick();
            _timer.Start();
            if (!string.IsNullOrEmpty(App.StartFile) && File.Exists(App.StartFile)) OpenVideo(App.StartFile);
        }

        // ------------------------------------------------------------ playback
        void OpenDialog()
        {
            var dlg = new OpenFileDialog
            {
                Filter = "Video files|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.m4v;*.ts;*.wmv|All files|*.*",
                InitialDirectory = Directory.Exists(_set.LastDir) ? _set.LastDir : null
            };
            if (dlg.ShowDialog() == true) OpenVideo(dlg.FileName);
        }

        async void OpenVideo(string path)
        {
            try
            {
                if (_mp == null) return;
                ClosePopup();
                _videoPath = path;
                _set.LastDir = Path.GetDirectoryName(path) ?? "";
                Hint.Visibility = Visibility.Collapsed;
                Title = Path.GetFileName(path) + " - VidLingo";
                _en = new List<Cue>(); _ar = new List<Cue>(); _curEn = -2; _audioFilled = false; _offset = 0;
                SubBox.Visibility = Visibility.Collapsed;
                _loadCts?.Cancel(); _trCts?.Cancel();
                _media = new Media(_lib, path, FromType.FromPath);
                _mp.Play(_media);
                _mp.Volume = (int)Vol.Value;
                Toast("Reading subtitle tracks...", 0);
                try { _probe = await FF.Probe(path); }
                catch (Exception ex)
                {
                    _probe = new ProbeInfo();
                    AppPaths.Log("probe: " + ex.Message);
                    Toast("ffprobe not available, embedded subtitles disabled. External .srt files still work.", 5000);
                }
                await BuildChoices();
            }
            catch (Exception ex)
            {
                AppPaths.Log("open: " + ex);
                Toast("Could not open video: " + ex.Message, 6000);
            }
        }

        void TogglePlay()
        {
            if (_mp == null || _media == null) return;
            if (_mp.State == VLCState.Ended || _mp.State == VLCState.Stopped) { _mp.Play(_media); return; }
            _mp.Pause();
        }

        void Tick()
        {
            if (_mp == null) return;
            double len = _mp.Length / 1000.0;
            double now = _mp.Time / 1000.0;
            if (!_seeking && len > 0) Seek.Value = now / len * 1000.0;
            TimeNow.Text = Util.FmtTime(now);
            TimeTotal.Text = Util.FmtTime(len);
            BtnPlay.Content = _mp.IsPlaying ? "\u23F8 Pause" : "\u25B6 Play";
            if (!_audioFilled && _mp.IsPlaying && _mp.AudioTrackCount > 0)
            {
                _audioFilled = true;
                try
                {
                    var tds = _mp.AudioTrackDescription;
                    AudioBox.ItemsSource = tds;
                    var cur = tds.FirstOrDefault(t => t.Id == _mp.AudioTrack);
                    AudioBox.SelectedItem = cur;
                }
                catch { }
            }
            UpdateSubtitle(now + _offset);
        }

        void JumpCue(int dir)
        {
            if (_en.Count == 0 || _mp == null) return;
            double t = _mp.Time / 1000.0 + _offset;
            int idx = FindCue(_en, t);
            int target;
            if (dir < 0) target = idx >= 0 ? idx - 1 : _en.FindLastIndex(c => c.End <= t);
            else target = idx >= 0 ? idx + 1 : _en.FindIndex(c => c.Start > t);
            if (target < 0 || target >= _en.Count) return;
            _mp.Time = (long)((_en[target].Start - _offset) * 1000) + 30;
            _curEn = -2;
        }

        void ReplayCue()
        {
            if (_en.Count == 0 || _mp == null) return;
            double t = _mp.Time / 1000.0 + _offset;
            int idx = FindCue(_en, t);
            if (idx < 0) idx = Math.Max(0, _en.FindLastIndex(c => c.End <= t));
            _mp.Time = (long)((_en[idx].Start - _offset) * 1000);
            if (!_mp.IsPlaying) _mp.Play();
            ClosePopup();
        }

        void ToggleFullscreen()
        {
            _fullscreen = !_fullscreen;
            if (_fullscreen)
            {
                WindowStyle = WindowStyle.None; WindowState = WindowState.Maximized;
                ControlsBar.Visibility = Visibility.Collapsed; SidePanel.Visibility = Visibility.Collapsed; SideCol.Width = new GridLength(0);
            }
            else
            {
                WindowStyle = WindowStyle.SingleBorderWindow; WindowState = WindowState.Normal;
                ControlsBar.Visibility = Visibility.Visible; SidePanel.Visibility = Visibility.Visible; SideCol.Width = new GridLength(380);
            }
        }

        void ToggleSide()
        {
            if (SidePanel.Visibility == Visibility.Visible) { SidePanel.Visibility = Visibility.Collapsed; SideCol.Width = new GridLength(0); }
            else { SidePanel.Visibility = Visibility.Visible; SideCol.Width = new GridLength(380); RefreshPanel(); }
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox) return;
            switch (e.Key)
            {
                case Key.Space: TogglePlay(); e.Handled = true; break;
                case Key.Left: if (_mp != null) _mp.Time = Math.Max(0, _mp.Time - 5000); _curEn = -2; e.Handled = true; break;
                case Key.Right: if (_mp != null) _mp.Time += 5000; _curEn = -2; e.Handled = true; break;
                case Key.A: JumpCue(-1); e.Handled = true; break;
                case Key.D: JumpCue(1); e.Handled = true; break;
                case Key.R: ReplayCue(); e.Handled = true; break;
                case Key.F: ToggleFullscreen(); e.Handled = true; break;
                case Key.Escape:
                    if (PopupHost.Visibility == Visibility.Visible) ClosePopup();
                    else if (_fullscreen) ToggleFullscreen();
                    e.Handled = true; break;
            }
        }

        // ------------------------------------------------------------ subtitles
        static int FindCue(List<Cue> cues, double t)
        {
            int lo = 0, hi = cues.Count - 1, best = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (cues[mid].Start <= t) { best = mid; lo = mid + 1; } else hi = mid - 1;
            }
            // overlapping cues: look back a few
            for (int i = best; i >= 0 && i > best - 4; i--)
                if (cues[i].Start <= t && t < cues[i].End) return i;
            return -1;
        }

        string ArabicFor(Cue en)
        {
            if (_ar.Count == 0) return "";
            var parts = new List<string>();
            int start = Math.Max(0, FindFirstAfter(_ar, en.Start - 3));
            for (int i = start; i < _ar.Count && _ar[i].Start < en.End; i++)
            {
                var a = _ar[i];
                double ov = Math.Min(a.End, en.End) - Math.Max(a.Start, en.Start);
                double dur = Math.Max(0.1, a.End - a.Start);
                if (ov > 0.25 || ov / dur > 0.4)
                    if (!string.IsNullOrWhiteSpace(a.Text) && !parts.Contains(a.Text)) parts.Add(a.Text);
            }
            return string.Join(" ", parts);
        }
        static int FindFirstAfter(List<Cue> cues, double t)
        {
            int lo = 0, hi = cues.Count;
            while (lo < hi) { int m = (lo + hi) / 2; if (cues[m].End < t) lo = m + 1; else hi = m; }
            return lo;
        }

        void UpdateSubtitle(double t)
        {
            int idx = _en.Count > 0 ? FindCue(_en, t) : -1;
            string ar = idx >= 0 ? ArabicFor(_en[idx]) : "";
            if (idx == _curEn && ar == _curArText) return;
            _curEn = idx; _curArText = ar;
            if (idx < 0) { SubBox.Visibility = Visibility.Collapsed; return; }
            RenderEnglish(_en[idx].Text);
            SubAr.Text = ar;
            SubAr.Visibility = ar.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            SubBox.Visibility = Visibility.Visible;
        }

        string CurrentEnglish() { return _curEn >= 0 && _curEn < _en.Count ? _en[_curEn].Text : ""; }

        void Toast(string msg, int ms)
        {
            Toast_(msg, ms);
        }
        DispatcherTimer _toastTimer;
        void Toast_(string msg, int ms)
        {
            ToastBlock().Text = msg;
            ToastBlock().Visibility = Visibility.Visible;
            _toastTimer?.Stop();
            if (ms > 0)
            {
                _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                _toastTimer.Tick += (s, a) => { ToastBlock().Visibility = Visibility.Collapsed; _toastTimer.Stop(); };
                _toastTimer.Start();
            }
        }
        TextBlock ToastBlock() { return ToastTb; }
    }
}
