using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;
using Microsoft.Win32;

namespace VidLingo
{
    public partial class MainWindow
    {
        static readonly Regex TokenRx = new Regex(@"\S+|\s+", RegexOptions.Compiled);
        static readonly Regex CoreRx = new Regex(@"^([^A-Za-z]*)([A-Za-z][A-Za-z'’\-]*)(.*)$", RegexOptions.Compiled);
        static Brush B(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        string _sfxWord = "";
        DictResult _popupResult;
        string _popupSurface = "";

        // ------------------------------------------------------------ subtitle words
        string _curEnRaw = "";

        // Karaoke highlighting: the words of the current subtitle line are timed by their length,
        // so the spoken word can be lit with no extra data and nothing downloaded.
        class WordSpan { public Run Run; public double A, B; }
        readonly List<WordSpan> _wordSpans = new List<WordSpan>();
        WordSpan _lit;
        double _cueStart, _cueEnd;

        // Exact timings from the optional Whisper pack, when this video has been measured.
        List<WordTiming.W> _exactWords;
        List<WordSpan> _exactSpans;

        void SetCueWindow(double start, double end)
        {
            _cueStart = start;
            _cueEnd = end;
            _exactSpans = null;
            Light(null);
            if (_exactWords == null || _exactWords.Count == 0 || _wordSpans.Count == 0) return;
            try
            {
                var inCue = new List<WordTiming.W>();
                foreach (var w in _exactWords) if (w.End > start - 0.3 && w.Start < end + 0.3) inCue.Add(w);
                if (inCue.Count == 0) return;
                var map = new List<WordSpan>();
                int si = 0;
                foreach (var w in inCue)
                {
                    var key = DictDb.Norm(w.Text);
                    for (int k = si; k < _wordSpans.Count; k++)
                    {
                        if (string.Equals(DictDb.Norm(_wordSpans[k].Run.Text), key, StringComparison.OrdinalIgnoreCase))
                        {
                            map.Add(new WordSpan { Run = _wordSpans[k].Run, A = w.Start, B = w.End > w.Start ? w.End : w.Start + 0.2 });
                            si = k + 1;
                            break;
                        }
                    }
                }
                // only trust the measured timings when they cover most of the line
                if (map.Count * 2 >= _wordSpans.Count) _exactSpans = map;
            }
            catch { }
        }

        // ------------------------------------------------------------ popup zoom
        double _popZoom = 1.0;

        void ZoomPop(double d)
        {
            _popZoom = Math.Max(0.7, Math.Min(1.8, Math.Round(_popZoom + d, 2)));
            try { PopupHost.LayoutTransform = new ScaleTransform(_popZoom, _popZoom); } catch { }
            Toast("Dictionary text size " + (int)Math.Round(_popZoom * 100) + "%", 900);
        }

        void Karaoke(double t)
        {
            if (!_set.Karaoke) { Light(null); return; }
            if (_exactSpans != null && _exactSpans.Count > 0)
            {
                WordSpan exact = null;
                foreach (var w in _exactSpans) { if (t >= w.A && t <= w.B) { exact = w; break; } }
                Light(exact);
                return;
            }
            if (_wordSpans.Count == 0 || _cueEnd <= _cueStart || t < _cueStart || t > _cueEnd) { Light(null); return; }
            double f = (t - _cueStart) / (_cueEnd - _cueStart);
            WordSpan hit = null;
            foreach (var w in _wordSpans) { if (f >= w.A && f < w.B) { hit = w; break; } }
            if (hit == null) hit = _wordSpans[_wordSpans.Count - 1];
            Light(hit);
        }

        void Light(WordSpan w)
        {
            if (ReferenceEquals(_lit, w)) return;
            if (_lit != null) _lit.Run.Background = null;
            _lit = w;
            if (_lit != null) _lit.Run.Background = B(string.IsNullOrEmpty(_set.KaraokeColor) ? "#7734C759" : _set.KaraokeColor);
        }

        void RenderEnglish(string text)
        {
            _curEnRaw = text ?? "";
            SubEn.Inlines.Clear();
            _wordSpans.Clear();
            _lit = null;
            var toks = new List<string>();
            foreach (Match m in TokenRx.Matches(_curEnRaw)) toks.Add(m.Value);
            double total = 0;
            foreach (var tk in toks)
            {
                var cm0 = CoreRx.Match(tk);
                if (cm0.Success && tk.Length > 0 && !char.IsWhiteSpace(tk[0])) total += cm0.Groups[2].Value.Length + 1;
            }
            if (total <= 0) total = 1;
            double cum = 0;
            foreach (var tok in toks)
            {
                var cm = CoreRx.Match(tok);
                if (!cm.Success || char.IsWhiteSpace(tok[0]))
                {
                    SubEn.Inlines.Add(new Run(tok));
                    continue;
                }
                string pre = cm.Groups[1].Value, word = cm.Groups[2].Value, post = cm.Groups[3].Value;
                if (pre.Length > 0) SubEn.Inlines.Add(new Run(pre));
                var run = new Run(word) { Cursor = Cursors.Hand };
                bool saved = IsSavedWord(word);
                string state = WordStateOf(word);
                string col = WordState.Color(state);
                if (col != null) run.Foreground = B(col);
                else if (saved) run.Foreground = B("#FFD54F");
                if (saved) run.TextDecorations = TextDecorations.Underline;
                if (WordState.Valid(state)) run.ToolTip = WordState.Label(state) + " · " + WordState.ArLabel(state) + "\nRight-click to change";
                double wlen = word.Length + 1;
                double a0 = cum / total; cum += wlen; double b0 = cum / total;
                _wordSpans.Add(new WordSpan { Run = run, A = a0, B = b0 });
                run.MouseEnter += (s, a) => { run.Background = B("#66FFFFFF"); HoverArm(word); };
                run.MouseLeave += (s, a) => { run.Background = null; _lit = null; HoverDisarm(); };
                string w2 = word;
                run.MouseLeftButtonUp += (s, a) => { OnWordClick(w2); a.Handled = true; };
                run.ContextMenu = WordMenu(word);
                SubEn.Inlines.Add(run);
                if (post.Length > 0) SubEn.Inlines.Add(new Run(post));
            }
        }

        /// <summary>The state of a word, looked up on the surface form and then on its lemma, so every form is recognised.</summary>
        string WordStateOf(string surface)
        {
            if (_vocab == null) return "";
            var s = DictDb.Norm(surface);
            if (s.Length == 0) return "";
            string st = _vocab.StateOf(s);
            if (st.Length > 0) return st;
            string lem = _dict != null ? DictDb.Norm(_dict.Lemma(s)) : s;
            if (lem.Length > 0 && !string.Equals(lem, s, StringComparison.OrdinalIgnoreCase)) return _vocab.StateOf(lem);
            return "";
        }

        /// <summary>Stores a state on the lemma so plurals and other forms follow the word.</summary>
        void SetWordState(string surface, string state)
        {
            if (_vocab == null) return;
            var s = DictDb.Norm(surface);
            if (s.Length == 0) return;
            string key = _dict != null ? DictDb.Norm(_dict.Lemma(s)) : s;
            if (string.IsNullOrEmpty(key)) key = s;
            _vocab.SetState(key, state);
            RenderEnglish(_curEnRaw);
            if (_view == "learn") FillLearn();
            Toast(string.IsNullOrEmpty(state) ? "State cleared: " + surface : WordState.Label(state) + ": " + surface, 1600);
        }

        ContextMenu WordMenu(string surface)
        {
            var cm = new ContextMenu();
            string cur = WordStateOf(surface);
            foreach (var st in WordState.All)
            {
                var st2 = st;
                var it = new MenuItem { Header = WordState.Label(st) + "  " + WordState.ArLabel(st), IsCheckable = true, IsChecked = cur == st };
                it.Click += (s, a) => SetWordState(surface, st2);
                cm.Items.Add(it);
            }
            var clear = new MenuItem { Header = "Clear state", IsEnabled = cur.Length > 0 };
            clear.Click += (s, a) => SetWordState(surface, "");
            cm.Items.Add(clear);
            cm.Items.Add(new Separator());
            var later = new MenuItem { Header = "Add to review later" };
            later.Click += (s, a) => SaveLater(surface);
            cm.Items.Add(later);
            var look = new MenuItem { Header = "Look up / save" };
            look.Click += (s, a) => OnWordClick(surface);
            cm.Items.Add(look);
            return cm;
        }

        bool IsSavedWord(string surface)
        {
            if (_vocab == null) return false;
            var s = DictDb.Norm(surface);
            if (_vocab.IsSaved(s)) return true;
            return _vocab.IsSaved(_dict.Lemma(s));
        }

        // ------------------------------------------------------------ magic hover (the wand in the button row)
        DispatcherTimer _hoverTimer;
        string _hoverWord;

        void RefreshWand()
        {
            BtnWand.Opacity = _set.HoverWand ? 1.0 : 0.4;
            BtnWand.ToolTip = _set.HoverWand
                ? "Magic hover is on: rest the mouse on a word and its card opens (W turns it off)"
                : "Magic hover is off: click a word to open its card (W turns it on)";
        }

        LearnForm _learn;

        // Learn mode opens as its own window so the video keeps playing behind it.
        public void OpenLearn(string file = null)
        {
            try
            {
                if (_learn == null || !_learn.IsLoaded)
                {
                    _learn = new LearnForm(_dict);
                    _learn.Closed += (s, a) => _learn = null;
                    _learn.Show();
                }
                else _learn.Activate();
                if (!string.IsNullOrEmpty(file)) _learn.LoadFile(file);
            }
            catch (Exception ex) { Toast("Could not open Learn mode: " + ex.Message, 5000); }
        }

        void ToggleWand()
        {
            _set.HoverWand = !_set.HoverWand;
            _set.Save();
            RefreshWand();
            HoverDisarm();
            Toast(_set.HoverWand ? "Magic hover on: rest the mouse on a word to open its card" : "Magic hover off: click a word to open its card", 1700);
        }

        void HoverArm(string word)
        {
            if (!_set.HoverWand || string.IsNullOrEmpty(word)) return;
            _hoverWord = word;
            if (_hoverTimer == null)
            {
                _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
                _hoverTimer.Tick += (s, a) =>
                {
                    _hoverTimer.Stop();
                    string w = _hoverWord;
                    if (string.IsNullOrEmpty(w)) return;
                    if (PopupHost.Visibility == Visibility.Visible) return;
                    if (_mp != null && _mp.IsPlaying && ChkPause.IsChecked == true) { _mp.Pause(); _pausedByPopup = true; }
                    ShowPopup(w);
                };
            }
            _hoverTimer.Stop();
            _hoverTimer.Start();
        }

        void HoverDisarm()
        {
            _hoverWord = null;
            if (_hoverTimer != null) _hoverTimer.Stop();
        }

        void OnWordClick(string surface)
        {
            if (_mp != null && _mp.IsPlaying && ChkPause.IsChecked == true) { _mp.Pause(); _pausedByPopup = true; }
            ShowPopup(surface);
        }

        /// <summary>Opens the word card for the offscreen render harness (CI takes a picture of it).</summary>
        internal void SelfTestOpenCard(string word)
        {
            // The card needs a dictionary, and a window that never played a video has not made one
            // yet; without this the offscreen card shot silently produced nothing.
            try
            {
                if (_dict == null) _dict = new DictDb(AppPaths.DictDb);
                ShowPopup(word);
            }
            catch (Exception ex) { Console.WriteLine("card: " + ex.GetType().Name + ": " + ex.Message); }
        }
        internal Border SelfTestPopup() { return PopupHost; }

        void ClosePopup()
        {
            PopupHost.Visibility = Visibility.Collapsed;
            PopupHost.Child = null;
            if (_pausedByPopup && _mp != null) { _pausedByPopup = false; if (!_mp.IsPlaying) _mp.Play(); }
        }

        // ------------------------------------------------------------ pronunciation
        void Speak(string word, string url)
        {
            _sfxWord = word;
            if (!string.IsNullOrEmpty(url) && _sfx != null)
            {
                try
                {
                    var m = new Media(_lib, new Uri(url));
                    _sfx.Play(m);
                    return;
                }
                catch { }
            }
            Tts.Speak(word);
        }

        // ------------------------------------------------------------ dictionary popup
        async void ShowPopup(string surface)
        {
            _popupSurface = surface;
            var r = _dict.Lookup(surface);
            _popupResult = r;
            BuildPopup(r, surface, null);
            if (!r.Found || string.IsNullOrEmpty(r.ArabicSummary()))
            {
                // online fallback for the Arabic meaning
                string word = r.Found ? r.Lemma : DictDb.Norm(surface);
                string ar = await Translator.ToArabic(word);
                if (_popupSurface == surface && !string.IsNullOrEmpty(ar)) BuildPopup(r, surface, ar);
            }
        }

        TextBlock Tb(string text, double size, string color, FontWeight? w = null, bool ar = false, Thickness? margin = null)
        {
            var t = new TextBlock { Text = text, FontSize = size, Foreground = B(color), TextWrapping = TextWrapping.Wrap };
            if (w.HasValue) t.FontWeight = w.Value;
            if (ar) { t.FlowDirection = FlowDirection.RightToLeft; t.TextAlignment = TextAlignment.Right; }
            if (margin.HasValue) t.Margin = margin.Value;
            return t;
        }

        Border Chip(string text, string bg, string fg, Action click = null)
        {
            var b = new Border { Background = B(bg), CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 6) };
            b.Child = new TextBlock { Text = text, Foreground = B(fg), FontSize = 13 };
            if (click != null) { b.Cursor = Cursors.Hand; b.MouseLeftButtonUp += (s, a) => { click(); a.Handled = true; }; }
            return b;
        }

        Button IconBtn(string glyph, string color, Action click, string tip = null)
        {
            var b = new Button { Content = glyph, Style = (Style)FindResource("Flat"), Background = Brushes.Transparent, Foreground = B(color), FontSize = 18, Padding = new Thickness(6, 2, 6, 2) };
            b.FontFamily = new FontFamily("Segoe UI Emoji");
            if (tip != null) b.ToolTip = tip;
            b.Click += (s, a) => click();
            return b;
        }

        static string PosAr(string p)
        {
            switch (p)
            {
                case "noun": return "اسم"; case "verb": return "فعل"; case "adj": return "صفة"; case "adv": return "حال";
                case "prep": return "حرف جر"; case "pron": return "ضمير"; case "conj": return "حرف عطف"; case "intj": return "تعجب";
                case "det": return "محدد"; case "name": return "علم"; case "num": return "عدد"; case "phrase": return "عبارة";
                default: return p;
            }
        }

        void BuildPopup(DictResult r, string surface, string onlineAr)
        {
            string head = r.Found ? r.Lemma : DictDb.Norm(surface);
            var root = new StackPanel();
            var tab = new Border { Background = B("#343957"), CornerRadius = new CornerRadius(10, 10, 0, 0), Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(16, 0, 0, 0) };
            tab.Child = new TextBlock { Text = "ENGLISH  →  ARABIC", Foreground = B("#E6E8F5"), FontSize = 12, FontWeight = FontWeights.SemiBold };
            root.Children.Add(tab);

            var card = new Border { Background = B("#262A3E"), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 14, 18, 14) };
            var body = new StackPanel();
            card.Child = body;

            // header
            var hg = new Grid();
            hg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hg.Children.Add(Tb(Syll.WithDots(head, r.Syllables), 24, "#FFFFFF", FontWeights.Bold));
            var icons = new StackPanel { Orientation = Orientation.Horizontal };
            bool saved = _vocab != null && (_vocab.IsSaved(head) || _vocab.IsSaved(DictDb.Norm(surface)));
            Button star = null;
            star = IconBtn(saved ? "\u2B50" : "\u2606", saved ? "#8B7BFF" : "#B9BCD6", () =>
            {
                ToggleSave(r, surface, head, onlineAr);
                BuildPopup(r, surface, onlineAr);
            }, saved ? "Remove from vocabulary" : "Save to vocabulary");
            icons.Children.Add(IconBtn("A\u2212", "#B9BCD6", () => ZoomPop(-0.1), "Smaller text in this card (Ctrl + mouse wheel)"));
            icons.Children.Add(IconBtn("A+", "#B9BCD6", () => ZoomPop(0.1), "Bigger text in this card (Ctrl + mouse wheel)"));
            icons.Children.Add(star);
            icons.Children.Add(IconBtn("\U0001F4CB", "#B9BCD6", () => CopyWordCard(head, r, onlineAr), "Copy this word and its meaning"));
            icons.Children.Add(IconBtn("\u2716\uFE0F", "#B9BCD6", ClosePopup, "Close (Esc)"));
            Grid.SetColumn(icons, 1);
            hg.Children.Add(icons);
            body.Children.Add(hg);

            // pronunciation row
            var pr = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            var spk = IconBtn("\U0001F50A", "#B9BCD6", () => Speak(head, r.AudioUrl), "Pronunciation");
            pr.Children.Add(spk);
            pr.Children.Add(Chip(head, "#6C63F2", "#FFFFFF"));
            if (!string.IsNullOrEmpty(r.Ipa)) pr.Children.Add(Chip(r.Ipa, "#363B59", "#E6E8F5"));
            if (r.Found && !string.Equals(head, DictDb.Norm(surface), StringComparison.OrdinalIgnoreCase)) pr.Children.Add(Chip("form: " + surface, "#363B59", "#AEB3D4"));
            body.Children.Add(pr);
            string curState = WordStateOf(head);
            var stRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var st in WordState.All)
            {
                var st2 = st;
                bool on = curState == st2;
                stRow.Children.Add(Chip(WordState.ArLabel(st2) + " · " + WordState.Label(st2), on ? (WordState.Color(st2) ?? "#3A3F5E") : "#2E3350", on ? "#101322" : "#AEB3D4",
                    () => { SetWordState(head, on ? "" : st2); BuildPopup(r, surface, onlineAr); }));
            }
            body.Children.Add(stRow);
            body.Children.Add(new Border { Height = 1, Background = B("#3A3F5E"), Margin = new Thickness(0, 8, 0, 10) });

            var scroll = new StackPanel();
            if (!r.Found && string.IsNullOrEmpty(onlineAr))
                scroll.Children.Add(Tb("Looking up...", 14, "#AEB3D4"));
            if (!r.Found && !string.IsNullOrEmpty(onlineAr))
            {
                scroll.Children.Add(Tb(onlineAr, 22, "#FFFFFF", FontWeights.SemiBold, true));
                scroll.Children.Add(Tb("Not in the offline dictionary. Machine translation (online).", 12, "#8E93B5", null, false, new Thickness(0, 4, 0, 0)));
            }
            bool arShown = false;
            foreach (var b in r.Blocks)
            {
                var line = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                var head2 = new WrapPanel();
                head2.Children.Add(Tb(b.Pos + " • " + PosAr(b.Pos) + "  ", 13, "#9EA3C8"));
                line.Children.Add(head2);
                if (b.Ar.Count > 0) { line.Children.Add(Tb(string.Join("، ", b.Ar.Take(6)), 20, "#FFFFFF", FontWeights.SemiBold, true)); arShown = true; }
                foreach (var g in b.Glosses.Take(3)) line.Children.Add(Tb("• " + g, 14, "#D3D6EA", null, false, new Thickness(0, 3, 0, 0)));
                scroll.Children.Add(line);
            }
            if (r.Found && !arShown && !string.IsNullOrEmpty(onlineAr))
            {
                scroll.Children.Add(Tb(onlineAr, 20, "#FFFFFF", FontWeights.SemiBold, true, new Thickness(0, 0, 0, 8)));
                scroll.Children.Add(Tb("Arabic: machine translation (online).", 12, "#8E93B5", null, false, new Thickness(0, 0, 0, 8)));
            }
            Section(scroll, "EXAMPLES", () =>
            {
                var p = new StackPanel();
                int n = 0;
                foreach (var pair in r.Pairs.Take(3))
                {
                    p.Children.Add(ExampleRow(pair[0], pair[1])); n++;
                }
                if (n == 0)
                    foreach (var b in r.Blocks) foreach (var e in b.Examples.Take(2)) { if (n < 3) { p.Children.Add(ExampleRow(e, null)); n++; } }
                return n > 0 ? p : null;
            });
            Section(scroll, "SYNONYMS", () => WordChips(r.Blocks.SelectMany(b => b.Syn).Distinct().Take(14)));
            Section(scroll, "ANTONYMS", () => WordChips(r.Blocks.SelectMany(b => b.Ant).Distinct().Take(10)));
            Section(scroll, "WORD FORMS", () => WordChips(r.AllForms().Take(14)));

            string ctx = CurrentEnglish();
            if (ctx.Length > 0)
            {
                scroll.Children.Add(new Border { Height = 1, Background = B("#3A3F5E"), Margin = new Thickness(0, 4, 0, 8) });
                scroll.Children.Add(Tb("…" + ctx + "…", 13, "#9EA3C8"));
                if (_curArText.Length > 0) scroll.Children.Add(Tb(_curArText, 13, "#C9B96A", null, true, new Thickness(0, 4, 0, 0)));
            }
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(160, Overlay.ActualHeight - 230), Content = scroll };
            body.Children.Add(sv);
            root.Children.Add(card);
            PopupHost.Child = root;
            PopupHost.Visibility = Visibility.Visible;
        }

        void Section(StackPanel parent, string title, Func<UIElement> make)
        {
            var el = make();
            if (el == null) return;
            if (el is Panel p && p.Children.Count == 0) return;
            parent.Children.Add(Tb(title, 11, "#7F84A8", FontWeights.Bold, false, new Thickness(0, 6, 0, 5)));
            parent.Children.Add(el);
        }

        UIElement WordChips(IEnumerable<string> words)
        {
            var wp = new WrapPanel();
            foreach (var w in words) { var ww = w; wp.Children.Add(Chip(w, "#363B59", "#E6E8F5", () => { _popupSurface = ww; ShowPopup(ww); })); }
            return wp;
        }

        UIElement ExampleRow(string en, string ar)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(Tb(en, 14, "#E6E8F5"));
            var b = IconBtn("\U0001F50A", "#8E93B5", () => Tts.Speak(en), "Read sentence");
            b.FontSize = 13;
            Grid.SetColumn(b, 1); g.Children.Add(b);
            sp.Children.Add(g);
            if (!string.IsNullOrEmpty(ar)) sp.Children.Add(Tb(ar, 14, "#C9B96A", null, true));
            return sp;
        }

        void ToggleSave(DictResult r, string surface, string head, string onlineAr)
        {
            if (_vocab == null) return;
            bool saved = _vocab.IsSaved(head) || _vocab.IsSaved(DictDb.Norm(surface));
            if (saved) { _vocab.Remove(head); _vocab.Remove(DictDb.Norm(surface)); }
            else
            {
                var v = new VocabItem
                {
                    Word = head, Surface = DictDb.Norm(surface), Pos = r.PrimaryPos(), Ipa = r.Ipa,
                    Ar = r.Found && r.ArabicSummary().Length > 0 ? r.ArabicSummary(4) : (onlineAr ?? ""),
                    Definition = r.FirstGloss(), ExampleEn = CurrentEnglish(), ExampleAr = _curArText,
                    Source = Path.GetFileName(_videoPath), VideoTime = (_mp?.Time ?? 0) / 1000.0
                };
                _vocab.Add(v);
                SessionCountWord();
            }
            _curEn = -2;
            RefreshPanel();
        }

        // ------------------------------------------------------------ side panel
        string _view = "saved";
        bool _arFirst;
        void InitPanel()
        {
            NavSaved.Click += (s, a) => { _view = "saved"; RefreshPanel(); };
            NavDict.Click += (s, a) => { _view = "dict"; RefreshPanel(); };
            NavReview.Click += (s, a) => { _view = "review"; RefreshPanel(); };
            NavLearn.Click += (s, a) => { _view = "learn"; RefreshPanel(); };
            NavPump.Click += (s, a) => OpenPhrasePump();
            LrnAll.Click += (s, a) => { _learnTab = "all"; FillLearn(); };
            LrnMarked.Click += (s, a) => { _learnTab = "marked"; FillLearn(); };
            LrnSaved.Click += (s, a) => { _learnTab = "saved"; FillLearn(); };
            LrnSearch.TextChanged += (s, a) => FillLearn();
            TabEn.Click += (s, a) => { _arFirst = false; RefreshPanel(); };
            TabAr.Click += (s, a) => { _arFirst = true; RefreshPanel(); };
            SavedSearch.TextChanged += (s, a) => FillSaved();
            var deb = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            deb.Tick += (s, a) => { deb.Stop(); FillDict(); };
            DictSearch.TextChanged += (s, a) => { deb.Stop(); deb.Start(); };
            PopupHost.PreviewMouseWheel += (s, a) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                ZoomPop(a.Delta > 0 ? 0.1 : -0.1);
                a.Handled = true;
            };
            BtnCollapse.Click += (s, a) =>
            {
                bool hide = CtrlRow1.Visibility == Visibility.Visible;
                CtrlRow1.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
                CtrlRow2.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
                BtnCollapse.Content = hide ? "\u25B4" : "\u25BE";
                BtnCollapse.ToolTip = hide ? "Show the control buttons" : "Hide the control buttons to give the video more room";
                Toast(hide ? "Controls hidden. The arrow brings them back." : "Controls shown.", 1200);
            };
            ExAnki.Click += (s, a) => DoExport("apkg");
            ExXlsx.Click += (s, a) => DoExport("xlsx");
            ExCsv.Click += (s, a) => DoExport("csv");
            RefreshPanel();
        }

        void RefreshPanel()
        {
            SavedView.Visibility = _view == "saved" ? Visibility.Visible : Visibility.Collapsed;
            DictView.Visibility = _view == "dict" ? Visibility.Visible : Visibility.Collapsed;
            ReviewView.Visibility = _view == "review" ? Visibility.Visible : Visibility.Collapsed;
            PlayView.Visibility = _view == "play" ? Visibility.Visible : Visibility.Collapsed;
            TrView.Visibility = _view == "tr" ? Visibility.Visible : Visibility.Collapsed;
            LearnView.Visibility = _view == "learn" ? Visibility.Visible : Visibility.Collapsed;
            NavLearn.Background = B(_view == "learn" ? "#6C63F2" : "#8A93A8");
            NavPlay.Background = B(_view == "play" ? "#6C63F2" : "#8A93A8");
            NavTr.Background = B(_view == "tr" ? "#6C63F2" : "#8A93A8");
            NavSaved.Background = B(_view == "saved" ? "#6C63F2" : "#8A93A8");
            NavDict.Background = B(_view == "dict" ? "#6C63F2" : "#8A93A8");
            NavReview.Background = B(_view == "review" ? "#6C63F2" : "#8A93A8");
            TabEn.Background = B(!_arFirst ? "#6C63F2" : "#C5CCDA"); TabEn.Foreground = !_arFirst ? Brushes.White : Brushes.Black;
            TabAr.Background = B(_arFirst ? "#6C63F2" : "#C5CCDA"); TabAr.Foreground = _arFirst ? Brushes.White : Brushes.Black;
            PanelTitle.Text = _view == "learn" ? "ماذا أتعلم" : _view == "dict" ? "القاموس" : (_view == "review" ? "المراجعة" : (_view == "play" ? "قائمة التشغيل" : (_view == "tr" ? "النص" : "المفضلة")));
            if (_view == "saved") FillSaved();
            else if (_view == "dict") FillDict();
            else if (_view == "review") StartReview();
            else if (_view == "learn") FillLearn();
            else if (_view == "tr") { FillTranscript(); SyncTranscript(); }
            else FillPlaylist();
        }

        /// <summary>Saves the word and puts it in the review-later list (the Marked state).</summary>
        void SaveLater(string surface)
        {
            if (_vocab == null) return;
            var r = _dict.Lookup(surface);
            string head = r.Found ? r.Lemma : DictDb.Norm(surface);
            var v = new VocabItem
            {
                Word = head, Surface = DictDb.Norm(surface), Pos = r.PrimaryPos(), Ipa = r.Ipa,
                Ar = r.Found && r.ArabicSummary().Length > 0 ? r.ArabicSummary(4) : "",
                Definition = r.FirstGloss(), ExampleEn = _curEnRaw, ExampleAr = _curArText,
                Source = Path.GetFileName(_videoPath), VideoTime = (_mp?.Time ?? 0) / 1000.0
            };
            _vocab.Add(v);
            SessionCountWord();
            SetWordState(head, WordState.Marked);
            Toast("Added to review later: " + head, 2000);
        }

        // ------------------------------------------------------------ what to learn
        string _learnTab = "all";
        readonly HashSet<string> _learnFilters = new HashSet<string>(WordState.All);

        /// <summary>Word frequency across the loaded English subtitle track, keyed by lemma.</summary>
        Dictionary<string, int> VideoFreq(out Dictionary<string, string> surfaces)
        {
            var f = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            surfaces = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (_en == null) return f;
            foreach (var cue in _en)
            {
                foreach (Match m in Regex.Matches(cue.Text ?? "", @"[A-Za-z][A-Za-z'\-]*"))
                {
                    var n = DictDb.Norm(m.Value);
                    if (n.Length < 2) continue;
                    string key = _dict != null ? DictDb.Norm(_dict.Lemma(n)) : n;
                    if (string.IsNullOrEmpty(key)) key = n;
                    int c;
                    f.TryGetValue(key, out c);
                    f[key] = c + 1;
                    if (!surfaces.ContainsKey(key)) surfaces[key] = m.Value;
                }
            }
            return f;
        }

        void FillLearn()
        {
            if (_vocab == null) return;
            LrnAll.Background = B(_learnTab == "all" ? "#6C63F2" : "#8A93A8");
            LrnMarked.Background = B(_learnTab == "marked" ? "#6C63F2" : "#8A93A8");
            LrnSaved.Background = B(_learnTab == "saved" ? "#6C63F2" : "#8A93A8");
            LrnHost.Children.Clear();
            string q = (LrnSearch.Text ?? "").Trim().ToLowerInvariant();
            var states = _vocab.States;

            if (_learnTab == "saved")
            {
                foreach (var v in _vocab.All(q))
                {
                    var it = v;
                    LrnHost.Children.Add(Card(v.Word, v.Ar, v.Pos, v.Ipa, v.Definition, true, () => OnWordClick(it.Word), () => { _vocab.Remove(it.Word); FillLearn(); }));
                }
                if (LrnHost.Children.Count == 0) LrnHost.Children.Add(Tb("No saved words yet.", 14, "#8A93A8"));
                return;
            }

            Dictionary<string, string> surfaces;
            var freq = VideoFreq(out surfaces);

            LrnFilters.Children.Clear();
            var counts = new Dictionary<string, int>();
            foreach (var st0 in WordState.All) counts[st0] = 0;
            foreach (var kv in states) { int c; counts.TryGetValue(kv.Value, out c); counts[kv.Value] = c + 1; }
            foreach (var st in WordState.All)
            {
                var st2 = st;
                bool on = _learnFilters.Contains(st2);
                string bg = on ? (WordState.Color(st2) ?? "#5A6180") : "#2E3350";
                string fg = on ? "#101322" : "#8A93A8";
                var b = new Border { Background = B(bg), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 5, 4), Cursor = Cursors.Hand };
                b.Child = new TextBlock { Text = WordState.ArLabel(st2) + " (" + counts[st2] + ")", Foreground = B(fg), FontSize = 12 };
                b.MouseLeftButtonUp += (s, a) => { if (on) _learnFilters.Remove(st2); else _learnFilters.Add(st2); FillLearn(); a.Handled = true; };
                LrnFilters.Children.Add(b);
            }

            IEnumerable<KeyValuePair<string, int>> rows;
            if (_learnTab == "marked")
            {
                rows = states.Where(kv => kv.Value == WordState.Marked).Select(kv => new KeyValuePair<string, int>(kv.Key, 0));
                rows = rows.OrderByDescending(kv => { int c; freq.TryGetValue(kv.Key, out c); return c; });
            }
            else
            {
                rows = freq.OrderByDescending(kv => kv.Value)
                    .Where(kv => { string st; states.TryGetValue(kv.Key, out st); return st == null || _learnFilters.Contains(st); });
            }
            if (q.Length > 0) rows = rows.Where(kv => kv.Key.ToLowerInvariant().Contains(q) || (surfaces.ContainsKey(kv.Key) && surfaces[kv.Key].ToLowerInvariant().Contains(q)));

            int rank = 0;
            foreach (var kv in rows.Take(300))
            {
                rank++;
                string word = surfaces.ContainsKey(kv.Key) ? surfaces[kv.Key] : kv.Key;
                string st; states.TryGetValue(kv.Key, out st);
                var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var num = Tb(rank.ToString(), 11, "#6E7391"); num.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(num);
                var w = Tb(word, 15, WordState.Color(st) ?? "#E6E8F5");
                w.Cursor = Cursors.Hand; w.VerticalAlignment = VerticalAlignment.Center;
                string w2 = word;
                w.MouseLeftButtonUp += (s, a) => { OnWordClick(w2); a.Handled = true; };
                Grid.SetColumn(w, 1); row.Children.Add(w);
                var pill = new Border { Background = B(WordState.Color(st) ?? "#2E3350"), CornerRadius = new CornerRadius(7), Padding = new Thickness(7, 1, 7, 1), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Margin = new Thickness(4, 0, 0, 0) };
                pill.Child = new TextBlock { Text = string.IsNullOrEmpty(st) ? "+" : WordState.ArLabel(st), Foreground = B(string.IsNullOrEmpty(st) ? "#8A93A8" : "#101322"), FontSize = 11 };
                string key2 = kv.Key;
                pill.MouseLeftButtonUp += (s, a) => { CycleState(key2); a.Handled = true; };
                Grid.SetColumn(pill, 2); row.Children.Add(pill);
                LrnHost.Children.Add(row);
            }
            if (rank == 0) LrnHost.Children.Add(Tb("Nothing here yet. Load a video with English subtitles to rank its words.", 13, "#8A93A8"));
        }

        void CycleState(string lemma)
        {
            if (_vocab == null) return;
            string cur = _vocab.StateOf(lemma);
            string next;
            switch (cur)
            {
                case WordState.Known: next = WordState.Marked; break;
                case WordState.Marked: next = WordState.DontLearn; break;
                case WordState.DontLearn: next = WordState.Special; break;
                case WordState.Special: next = ""; break;
                default: next = WordState.Known; break;
            }
            _vocab.SetState(lemma, next);
            RenderEnglish(_curEnRaw);
            FillLearn();
        }

        // ------------------------------------------------------------ phrase pump
        void OpenPhrasePump()
        {
            if (_vocab == null) return;
            var cards = new List<PumpCard>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in _vocab.Due())
            {
                if (string.IsNullOrEmpty(v.ExampleEn) || !seen.Add(v.Word)) continue;
                cards.Add(new PumpCard { Word = v.Word, Sentence = v.ExampleEn, Ar = v.ExampleAr ?? "" });
            }
            foreach (var v in _vocab.All())
            {
                if (cards.Count >= 60) break;
                if (string.IsNullOrEmpty(v.ExampleEn) || !seen.Add(v.Word)) continue;
                cards.Add(new PumpCard { Word = v.Word, Sentence = v.ExampleEn, Ar = v.ExampleAr ?? "" });
            }
            if (cards.Count == 0 && _en != null)
            {
                Dictionary<string, string> surfaces;
                var freq = VideoFreq(out surfaces);
                var states = _vocab.States;
                foreach (var kv in freq.OrderByDescending(x => x.Value).Take(200))
                {
                    string st; states.TryGetValue(kv.Key, out st);
                    if (st == WordState.Known || st == WordState.DontLearn) continue;
                    string sentence = _en.Select(c => c.Text).FirstOrDefault(t => Regex.IsMatch(t ?? "", @"\b" + Regex.Escape(kv.Key) + @"\w{0,3}\b", RegexOptions.IgnoreCase));
                    if (sentence == null) continue;
                    cards.Add(new PumpCard { Word = surfaces[kv.Key], Sentence = sentence, Ar = "" });
                    if (cards.Count >= 60) break;
                }
            }
            var f = new PhrasePumpForm(cards, w => WordStateOf(w), (w, st) => SetWordState(w, st));
            f.Owner = this;
            f.ShowDialog();
        }

        Border Card(string word, string ar, string pos, string ipa, string def, bool saved, Action open, Action toggle, string audioUrl = null)
        {
            string title = _arFirst && ar.Length > 0 ? ar.Split('،')[0] : word;
            var card = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 8), Margin = new Thickness(4, 5, 4, 5), Cursor = Cursors.Hand };
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect { Opacity = 0.12, BlurRadius = 8, ShadowDepth = 1 };
            var sp = new StackPanel();
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = Tb(title, 18, "#1E7BD6", FontWeights.SemiBold, _arFirst && ar.Length > 0);
            if (_arFirst && ar.Length > 0) t.HorizontalAlignment = HorizontalAlignment.Left;
            top.Children.Add(t);
            if (pos.Length > 0)
            {
                var pill = new Border { Background = B("#C3B778"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 1, 10, 1), VerticalAlignment = VerticalAlignment.Center };
                pill.Child = new TextBlock { Text = PosAr(pos), Foreground = Brushes.White, FontSize = 12 };
                Grid.SetColumn(pill, 1); top.Children.Add(pill);
            }
            sp.Children.Add(top);
            if (!_arFirst)
            {
                if (ipa.Length > 0) sp.Children.Add(Tb("[" + ipa.Trim('/', '[', ']') + "]", 12, "#555", null, false, new Thickness(0, 4, 0, 0)));
                var a = Tb(ar.Length > 0 ? ar : def, 14, "#333", null, ar.Length > 0, new Thickness(0, 2, 0, 0));
                a.TextAlignment = TextAlignment.Center; a.FlowDirection = FlowDirection.LeftToRight; if (ar.Length > 0) a.FlowDirection = FlowDirection.RightToLeft;
                sp.Children.Add(a);
            }
            else
            {
                var e = Tb(word, 14, "#333", null, false, new Thickness(0, 4, 0, 0)); e.TextAlignment = TextAlignment.Center; sp.Children.Add(e);
                if (def.Length > 0) { var d = Tb(def, 12, "#777", null, false, new Thickness(0, 2, 0, 0)); d.TextAlignment = TextAlignment.Center; sp.Children.Add(d); }
            }
            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            btns.Children.Add(IconBtn("\U0001F50A", "#27A9C9", () => Speak(word, audioUrl), "Pronounce"));
            Button st = null;
            st = IconBtn(saved ? "\u2605" : "\u2606", saved ? "#F5B301" : "#999", () => toggle(), "Star");
            btns.Children.Add(st);
            sp.Children.Add(btns);
            card.Child = sp;
            card.MouseLeftButtonUp += (s, a) => { if (!(a.OriginalSource is Button) && !(a.OriginalSource is TextBlock tbb && tbb.Parent is ContentPresenter)) open(); };
            return card;
        }

        void FillSaved()
        {
            SavedHost.Children.Clear();
            if (_vocab == null) return;
            var items = _vocab.All(SavedSearch.Text);
            if (items.Count == 0) { SavedHost.Children.Add(Tb("No saved words yet.\nClick any word in the subtitles, then press the star.\nلم تحفظ كلمات بعد. اضغط على أي كلمة في الترجمة ثم النجمة.", 14, "#667", null, false, new Thickness(12))); return; }
            foreach (var v in items.Take(400))
            {
                var vv = v;
                var card = Card(vv.Word, vv.Ar, vv.Pos, vv.Ipa, vv.Definition, true,
                    () => { if (_mp != null && _mp.IsPlaying && ChkPause.IsChecked == true) { _mp.Pause(); _pausedByPopup = true; } ShowPopup(vv.Word); },
                    () => { _vocab.Remove(vv.Word); _curEn = -2; RefreshPanel(); });
                // jump back to the moment in the video where this word was saved
                bool sameVideo = vv.VideoTime > 0 && !string.IsNullOrEmpty(vv.Source) && !string.IsNullOrEmpty(_videoPath)
                    && string.Equals(Path.GetFileName(_videoPath), vv.Source, StringComparison.OrdinalIgnoreCase);
                var cm = new ContextMenu();
                var jump = new MenuItem { Header = sameVideo ? "Jump to " + Util.FmtTime(vv.VideoTime) + " in this video" : "Jump to where I saved it (open that video first)", IsEnabled = sameVideo };
                jump.Click += (s2, a2) => { SeekMs((long)(vv.VideoTime * 1000)); if (_mp != null && !_mp.IsPlaying) TogglePlay(); Toast("Jumped to " + Util.FmtTime(vv.VideoTime) + " - " + vv.Word, 2000); };
                var look = new MenuItem { Header = "Look up" };
                look.Click += (s2, a2) => ShowPopup(vv.Word);
                var del = new MenuItem { Header = "Remove from my words" };
                del.Click += (s2, a2) => { _vocab.Remove(vv.Word); _curEn = -2; RefreshPanel(); };
                cm.Items.Add(jump); cm.Items.Add(look); cm.Items.Add(del);
                card.ContextMenu = cm;
                SavedHost.Children.Add(card);
            }
        }

        void FillDict()
        {
            DictHost.Children.Clear();
            var q = DictSearch.Text.Trim();
            if (q.Length == 0) { DictHost.Children.Add(Tb("Type an English or Arabic word.\nاكتب كلمة بالإنجليزية أو بالعربية.", 14, "#667", null, false, new Thickness(12))); return; }
            List<string> words = DictDb.IsArabic(q) ? _dict.FromArabic(q) : _dict.Prefix(q);
            if (words.Count == 0) { DictHost.Children.Add(Tb("No results in the offline dictionary.", 14, "#667", null, false, new Thickness(12))); return; }
            foreach (var w in words.Take(25))
            {
                var r = _dict.Lookup(w);
                string ww = w;
                bool saved = _vocab != null && _vocab.IsSaved(ww);
                DictHost.Children.Add(Card(ww, r.ArabicSummary(3), r.PrimaryPos(), r.Ipa, r.FirstGloss(), saved,
                    () => ShowPopup(ww),
                    () =>
                    {
                        var rr = _dict.Lookup(ww);
                        ToggleSaveFromPanel(rr, ww);
                        FillDict();
                    }, r.AudioUrl));
            }
        }

        void ToggleSaveFromPanel(DictResult r, string word)
        {
            if (_vocab == null) return;
            if (_vocab.IsSaved(word)) { _vocab.Remove(word); }
            else _vocab.Add(new VocabItem { Word = word, Surface = word, Pos = r.PrimaryPos(), Ipa = r.Ipa, Ar = r.ArabicSummary(4), Definition = r.FirstGloss(), Source = "Dictionary" });
            _curEn = -2;
        }

        // ------------------------------------------------------------ review
        List<VocabItem> _queue = new List<VocabItem>();
        void StartReview()
        {
            _queue = _vocab == null ? new List<VocabItem>() : _vocab.Due();
            ShowNextCard();
        }

        void ShowNextCard()
        {
            ReviewHost.Children.Clear();
            if (_queue.Count == 0)
            {
                int total = _vocab?.Count() ?? 0;
                ReviewHost.Children.Add(Tb(total == 0 ? "Save some words first, then come back to review them." : "Nothing due right now. Great job!\nلا توجد كلمات للمراجعة الآن.", 16, "#445", null, false, new Thickness(0, 30, 0, 0)));
                return;
            }
            var v = _queue[0];
            ReviewHost.Children.Add(Tb("Due: " + _queue.Count, 13, "#667"));
            var card = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(18), Margin = new Thickness(0, 10, 0, 10) };
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect { Opacity = 0.15, BlurRadius = 10, ShadowDepth = 1 };
            var sp = new StackPanel();
            var w = Tb(v.Word, 30, "#1E7BD6", FontWeights.Bold); w.TextAlignment = TextAlignment.Center; sp.Children.Add(w);
            if (v.Ipa.Length > 0) { var i = Tb(v.Ipa, 14, "#666"); i.TextAlignment = TextAlignment.Center; sp.Children.Add(i); }
            var spk = IconBtn("\U0001F50A", "#27A9C9", () => Tts.Speak(v.Word)); spk.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(spk);
            var back = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
            var ar = Tb(v.Ar, 22, "#0B6B3A", FontWeights.SemiBold, true); ar.TextAlignment = TextAlignment.Center; back.Children.Add(ar);
            if (v.Definition.Length > 0) { var d = Tb(v.Definition, 14, "#444", null, false, new Thickness(0, 8, 0, 0)); d.TextAlignment = TextAlignment.Center; back.Children.Add(d); }
            if (v.ExampleEn.Length > 0) { var e = Tb("“" + v.ExampleEn + "”", 13, "#666", null, false, new Thickness(0, 8, 0, 0)); e.TextAlignment = TextAlignment.Center; e.FontStyle = FontStyles.Italic; back.Children.Add(e); }
            if (v.ExampleAr.Length > 0) { var e = Tb(v.ExampleAr, 13, "#8A7A20", null, true, new Thickness(0, 4, 0, 0)); e.TextAlignment = TextAlignment.Center; back.Children.Add(e); }
            sp.Children.Add(back);
            card.Child = sp;
            ReviewHost.Children.Add(card);
            var show = new Button { Content = "Show answer", Style = (Style)FindResource("Flat"), Background = B("#6C63F2"), Padding = new Thickness(10, 8, 10, 8) };
            var grades = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Visibility = Visibility.Collapsed };
            string[] names = { "Again", "Hard", "Good", "Easy" }; string[] cols = { "#D9534F", "#E69A3A", "#3A9D5D", "#3B7DD8" };
            for (int g = 0; g < 4; g++)
            {
                int gg = g;
                var gb = new Button { Content = names[g], Style = (Style)FindResource("Flat"), Background = B(cols[g]), Padding = new Thickness(6, 8, 6, 8) };
                gb.Click += (s, a) =>
                {
                    _vocab.Grade(v, gg);
                    _queue.RemoveAt(0);
                    if (gg == 0) _queue.Add(v);
                    ShowNextCard();
                };
                grades.Children.Add(gb);
            }
            show.Click += (s, a) => { back.Visibility = Visibility.Visible; show.Visibility = Visibility.Collapsed; grades.Visibility = Visibility.Visible; };
            ReviewHost.Children.Add(show);
            ReviewHost.Children.Add(grades);
            Tts.Speak(v.Word);
        }

        // ------------------------------------------------------------ export
        async Task<Dictionary<string, Exporter.MediaClip>> BuildMedia(List<VocabItem> items)
        {
            var map = new Dictionary<string, Exporter.MediaClip>(StringComparer.OrdinalIgnoreCase);
            string dir = Path.Combine(AppPaths.CacheDir, "media");
            Directory.CreateDirectory(dir);
            var paths = new List<string>();
            if (!string.IsNullOrEmpty(_videoPath)) paths.Add(_videoPath);
            if (_set.Recent != null) paths.AddRange(_set.Recent);
            int n = 0;
            foreach (var v in items)
            {
                if (v.VideoTime <= 0 || string.IsNullOrEmpty(v.Source)) continue;
                string video = paths.FirstOrDefault(p => string.Equals(Path.GetFileName(p), v.Source, StringComparison.OrdinalIgnoreCase) && File.Exists(p));
                if (video == null) continue;
                string stem = "w" + Util.ShortHash(v.Word ?? "");
                string jpg = Path.Combine(dir, stem + ".jpg");
                string mp3 = Path.Combine(dir, stem + ".mp3");
                try
                {
                    if (!File.Exists(jpg))
                        await FF.Run(FF.Exe("ffmpeg"), new[] { "-y", "-v", "error", "-nostdin", "-ss", (v.VideoTime + 0.4).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "-i", video, "-frames:v", "1", "-vf", "scale=480:-2", "-q:v", "4", jpg });
                    if (!File.Exists(mp3))
                        await FF.Run(FF.Exe("ffmpeg"), new[] { "-y", "-v", "error", "-nostdin", "-ss", Math.Max(0, v.VideoTime - 0.4).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "-t", "3", "-i", video, "-vn", "-ac", "1", "-ar", "22050", "-b:a", "48k", mp3 });
                    var clip = new Exporter.MediaClip();
                    if (File.Exists(jpg)) clip.Image = jpg;
                    if (File.Exists(mp3)) clip.Audio = mp3;
                    if (clip.Image.Length > 0 || clip.Audio.Length > 0) map[(v.Word ?? "").ToLowerInvariant()] = clip;
                    n++;
                    if (n % 5 == 0) Toast("Cutting screenshots and audio: " + n + " words", 1200);
                }
                catch (Exception ex) { AppPaths.Log("media " + v.Word + ": " + ex.Message); }
            }
            return map;
        }

        async void DoExport(string kind)
        {
            if (_vocab == null) return;
            var items = _vocab.All();
            if (items.Count == 0) { MessageBox.Show("No saved words to export yet.", "VidLingo"); return; }
            var dlg = new SaveFileDialog();
            if (kind == "apkg") { dlg.Filter = "Anki deck (*.apkg)|*.apkg"; dlg.FileName = "vidlingo-words.apkg"; }
            else if (kind == "xlsx") { dlg.Filter = "Excel workbook (*.xlsx)|*.xlsx"; dlg.FileName = "vidlingo-words.xlsx"; }
            else { dlg.Filter = "CSV (*.csv)|*.csv"; dlg.FileName = "vidlingo-words.csv"; }
            if (dlg.ShowDialog() != true) return;
            try
            {
                if (kind == "apkg")
                {
                    Dictionary<string, Exporter.MediaClip> media = null;
                    bool withMedia = MessageBox.Show("Include a screenshot and a 3 second audio clip for each word? They are cut from the video files, so this takes a while for a long list.", "VidLingo", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                    if (withMedia)
                    {
                        Toast("Cutting screenshots and audio...", 3000);
                        media = await BuildMedia(items);
                        if (media.Count == 0) Toast("No video found for these words, exporting text only.", 4000);
                    }
                    Exporter.Apkg(items, dlg.FileName, "VidLingo English", media);
                }
                else if (kind == "xlsx") Exporter.Xlsx(items, dlg.FileName);
                else Exporter.Csv(items, dlg.FileName);
                Toast("Exported " + items.Count + " words to " + dlg.FileName, 5000);
            }
            catch (Exception ex) { AppPaths.Log("export: " + ex); MessageBox.Show("Export failed: " + ex.Message, "VidLingo"); }
        }
    }
}
