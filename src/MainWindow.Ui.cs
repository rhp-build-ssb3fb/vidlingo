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
        void RenderEnglish(string text)
        {
            SubEn.Inlines.Clear();
            foreach (Match m in TokenRx.Matches(text))
            {
                var tok = m.Value;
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
                if (saved) { run.Foreground = B("#FFD54F"); run.TextDecorations = TextDecorations.Underline; }
                run.MouseEnter += (s, a) => run.Background = B("#66FFFFFF");
                run.MouseLeave += (s, a) => run.Background = null;
                string w2 = word;
                run.MouseLeftButtonUp += (s, a) => { OnWordClick(w2); a.Handled = true; };
                SubEn.Inlines.Add(run);
                if (post.Length > 0) SubEn.Inlines.Add(new Run(post));
            }
        }

        bool IsSavedWord(string surface)
        {
            if (_vocab == null) return false;
            var s = DictDb.Norm(surface);
            if (_vocab.IsSaved(s)) return true;
            return _vocab.IsSaved(_dict.Lemma(s));
        }

        void OnWordClick(string surface)
        {
            if (_mp != null && _mp.IsPlaying && ChkPause.IsChecked == true) { _mp.Pause(); _pausedByPopup = true; }
            ShowPopup(surface);
        }

        void ClosePopup()
        {
            PopupHost.Visibility = Visibility.Collapsed;
            PopupHost.Child = null;
            if (_pausedByPopup && _mp != null) { _pausedByPopup = false; if (!_mp.IsPlaying) _mp.Pause(); }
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
            b.FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI");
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
            hg.Children.Add(Tb(head, 24, "#FFFFFF", FontWeights.Bold));
            var icons = new StackPanel { Orientation = Orientation.Horizontal };
            bool saved = _vocab != null && (_vocab.IsSaved(head) || _vocab.IsSaved(DictDb.Norm(surface)));
            Button star = null;
            star = IconBtn(saved ? "\u2605" : "\u2606", saved ? "#8B7BFF" : "#B9BCD6", () =>
            {
                ToggleSave(r, surface, head, onlineAr);
                BuildPopup(r, surface, onlineAr);
            }, saved ? "Remove from vocabulary" : "Save to vocabulary");
            icons.Children.Add(star);
            icons.Children.Add(IconBtn("\u2715", "#B9BCD6", ClosePopup, "Close (Esc)"));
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
            TabEn.Click += (s, a) => { _arFirst = false; RefreshPanel(); };
            TabAr.Click += (s, a) => { _arFirst = true; RefreshPanel(); };
            SavedSearch.TextChanged += (s, a) => FillSaved();
            var deb = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            deb.Tick += (s, a) => { deb.Stop(); FillDict(); };
            DictSearch.TextChanged += (s, a) => { deb.Stop(); deb.Start(); };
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
            NavPlay.Background = B(_view == "play" ? "#6C63F2" : "#8A93A8");
            NavTr.Background = B(_view == "tr" ? "#6C63F2" : "#8A93A8");
            NavSaved.Background = B(_view == "saved" ? "#6C63F2" : "#8A93A8");
            NavDict.Background = B(_view == "dict" ? "#6C63F2" : "#8A93A8");
            NavReview.Background = B(_view == "review" ? "#6C63F2" : "#8A93A8");
            TabEn.Background = B(!_arFirst ? "#6C63F2" : "#C5CCDA"); TabEn.Foreground = !_arFirst ? Brushes.White : Brushes.Black;
            TabAr.Background = B(_arFirst ? "#6C63F2" : "#C5CCDA"); TabAr.Foreground = _arFirst ? Brushes.White : Brushes.Black;
            PanelTitle.Text = _view == "dict" ? "القاموس" : (_view == "review" ? "المراجعة" : (_view == "play" ? "قائمة التشغيل" : (_view == "tr" ? "النص" : "المفضلة")));
            if (_view == "saved") FillSaved();
            else if (_view == "dict") FillDict();
            else if (_view == "review") StartReview();
            else if (_view == "tr") { FillTranscript(); SyncTranscript(); }
            else FillPlaylist();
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
                SavedHost.Children.Add(Card(v.Word, v.Ar, v.Pos, v.Ipa, v.Definition, true,
                    () => { if (_mp != null && _mp.IsPlaying && ChkPause.IsChecked == true) { _mp.Pause(); _pausedByPopup = true; } ShowPopup(vv.Word); },
                    () => { _vocab.Remove(vv.Word); _curEn = -2; RefreshPanel(); }));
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
        void DoExport(string kind)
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
                if (kind == "apkg") Exporter.Apkg(items, dlg.FileName);
                else if (kind == "xlsx") Exporter.Xlsx(items, dlg.FileName);
                else Exporter.Csv(items, dlg.FileName);
                Toast("Exported " + items.Count + " words to " + dlg.FileName, 5000);
            }
            catch (Exception ex) { AppPaths.Log("export: " + ex); MessageBox.Show("Export failed: " + ex.Message, "VidLingo"); }
        }
    }
}
