using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VidLingo
{
    /// <summary>
    /// Learn mode: read a text file or a subtitle file as a lesson.
    /// Sentence blocks run down the left, the selected block shows English and Arabic side by side,
    /// and the words that carry the lesson are ranked on the right with their Arabic meaning.
    /// Arabic comes from the file itself when it is bilingual, otherwise from the built-in dictionary.
    /// </summary>
    public class LearnForm : Window
    {
        public class Block
        {
            public string En = "";
            public string Ar = "";
            public bool PendingAr;      // no Arabic yet: shown as pending, never invented
            public double Time;
        }

        public List<Block> Blocks { get; } = new List<Block>();
        public string LessonName = "";
        public bool VideoMode { get; private set; }

        /// <summary>The line under the lesson title, so a test can read what the app told the user.</summary>
        public string StatusLine { get { return status.Text; } }

        readonly DictDb dict;
        readonly ListBox list = new ListBox();
        readonly StackPanel lines = new StackPanel();
        readonly StackPanel keys = new StackPanel();
        readonly TextBlock status = new TextBlock();
        readonly TextBlock lessonTitle = new TextBlock();
        readonly MediaElement media = new MediaElement { LoadedBehavior = MediaState.Manual, ScrubbingEnabled = true, Stretch = Stretch.Uniform, Height = 300 };
        readonly StackPanel videoHost = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 12) };
        readonly Button playBtn = new Button { Content = "Play", Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Left };
        readonly TextBlock clock = new TextBlock { Foreground = B("#9EA3C8"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        bool playing;
        readonly System.Windows.Threading.DispatcherTimer tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        int current = -1;

        static readonly Brush Bg = B("#0F1117"), Panel = B("#171A24"), Card = B("#1E2230"),
            Accent = B("#6C63F2"), Text = B("#E6E8F5"), Dim = B("#9EA3C8"), Gold = B("#FFE27A");

        static Brush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }

        static readonly HashSet<string> Stop = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the","a","an","and","or","but","if","of","to","in","on","at","for","with","from","by","as","is","are","was","were",
            "be","been","being","am","do","does","did","have","has","had","will","would","can","could","should","may","might",
            "i","you","he","she","it","we","they","me","him","her","us","them","my","your","his","its","our","their","this",
            "that","these","those","there","here","what","which","who","whom","when","where","why","how","not","no","yes",
            "so","than","then","too","very","just","also","up","down","out","off","over","about","into","more","most","some",
            "any","all","one","two","s","t","don","didn","doesn","isn","aren","wasn","weren","couldn","wouldn"
        };

        public LearnForm(DictDb d)
        {
            dict = d;
            Title = "VidLingo Learn - a video, a text or a subtitle file as a lesson";
            Width = 1280; Height = 820; MinWidth = 900; MinHeight = 560;
            Background = Bg; FontFamily = new FontFamily("Segoe UI, Tahoma");
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });

            var head = new Grid { Background = Panel };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 10, 10, 10) };
            brand.Children.Add(new TextBlock { Text = "Learn", Foreground = Text, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            brand.Children.Add(new TextBlock { Text = "  a video, a text or a subtitle file, line by line", Foreground = Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 2, 0, 0) });
            head.Children.Add(brand);

            lessonTitle.Text = "No lesson open";
            lessonTitle.Foreground = Dim; lessonTitle.FontSize = 12; lessonTitle.VerticalAlignment = VerticalAlignment.Center;
            lessonTitle.Margin = new Thickness(16, 0, 16, 0);
            Grid.SetColumn(lessonTitle, 1);
            head.Children.Add(lessonTitle);

            var acts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 12, 8) };
            var open = new Button { Content = "Open a video or subtitles", Padding = new Thickness(12, 6, 12, 6) };
            open.Click += (o, e) => OpenDialog();
            acts.Children.Add(open);
            status.Foreground = Dim; status.FontSize = 12; status.VerticalAlignment = VerticalAlignment.Center; status.Margin = new Thickness(12, 0, 0, 0);
            acts.Children.Add(status);
            Grid.SetColumn(acts, 2);
            head.Children.Add(acts);
            Grid.SetRow(head, 0); Grid.SetColumnSpan(head, 3);
            root.Children.Add(head);

            list.Background = Panel; list.BorderThickness = new Thickness(0);
            list.Foreground = Text;
            list.SelectionChanged += (o, e) => { if (list.SelectedIndex >= 0) ShowBlock(list.SelectedIndex); };
            // A sentence the learner cannot read to the end is worse than a taller row: the list
            // wraps instead of scrolling sideways.
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            var left = new DockPanel { Margin = new Thickness(10, 10, 6, 10) };
            var leftHead = new TextBlock { Text = "BLOCKS", Foreground = Dim, FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(4, 0, 0, 6) };
            DockPanel.SetDock(leftHead, Dock.Top);
            left.Children.Add(leftHead);
            left.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Grid.SetColumn(left, 0); Grid.SetRow(left, 1);
            root.Children.Add(left);

            var centre = new Border { Background = Card, CornerRadius = new CornerRadius(12), Margin = new Thickness(6, 10, 6, 10), Padding = new Thickness(22, 18, 22, 18) };
            var centreStack = new DockPanel();
            var videoRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            videoRow.Children.Add(playBtn);
            videoRow.Children.Add(clock);
            videoHost.Children.Add(media);
            videoHost.Children.Add(videoRow);
            playBtn.Click += (o, e) => Toggle();
            tick.Tick += (o, e) => Follow();
            tick.Start();
            media.MediaEnded += (o, e) => { playing = false; playBtn.Content = "Play"; };
            DockPanel.SetDock(videoHost, Dock.Top);
            centreStack.Children.Add(videoHost);
            centreStack.Children.Add(new ScrollViewer { Content = lines, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            centre.Child = centreStack;
            Grid.SetColumn(centre, 1); Grid.SetRow(centre, 1);
            root.Children.Add(centre);

            var right = new DockPanel { Margin = new Thickness(6, 10, 10, 10) };
            var rightHead = new TextBlock { Text = "KEY WORDS", Foreground = Dim, FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(6, 0, 0, 6) };
            DockPanel.SetDock(rightHead, Dock.Top);
            right.Children.Add(rightHead);
            right.Children.Add(new ScrollViewer { Content = keys, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Grid.SetColumn(right, 2); Grid.SetRow(right, 1);
            root.Children.Add(right);

            Content = root;
            ShowEmpty();
        }

        void ShowEmpty()
        {
            lines.Children.Clear();
            lines.Children.Add(new TextBlock
            {
                Text = "Open a video, a text file (.txt), a PDF or a subtitle file (.srt, .vtt, .ass) to turn it into a lesson.\nA video gives up its text from its subtitle track, or from the words on the picture.\nافتح ملف فيديو أو نص أو بي دي إف أو ترجمة لتحويله إلى درس.",
                Foreground = Dim, FontSize = 15, TextWrapping = TextWrapping.Wrap, LineHeight = 26
            });
        }

        void OpenDialog()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Video, text, PDF and subtitles (*.mp4;*.mkv;*.avi;*.mov;*.webm;*.m4v;*.wmv;*.ts;*.mp3;*.m4a;*.wav;*.txt;*.pdf;*.srt;*.vtt;*.ass;*.ssa)|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.m4v;*.wmv;*.ts;*.mp3;*.m4a;*.wav;*.txt;*.srt;*.vtt;*.ass;*.ssa|Video (*.mp4;*.mkv;*.avi;*.mov;*.webm)|*.mp4;*.mkv;*.avi;*.mov;*.webm|Text, PDF and subtitles (*.txt;*.pdf;*.srt;*.vtt;*.ass;*.ssa)|*.txt;*.pdf;*.srt;*.vtt;*.ass;*.ssa|All files (*.*)|*.*",
                Title = "Open a video, a text or a subtitle file"
            };
            if (dlg.ShowDialog(this) == true) LoadFile(dlg.FileName);
        }

        public void LoadFile(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            LessonName = Path.GetFileName(path);
            if (IsVideoExt(ext)) { LoadVideo(path); return; }
            if (ext == ".pdf")
            {
                List<string> pdfLines;
                try { pdfLines = PdfText.Extract(path); }
                catch (Exception ex) { ShowMessage("This PDF could not be read: " + ex.Message); return; }
                if (pdfLines.Count == 0)
                {
                    ShowMessage("This PDF has no text in it. A scanned page is a picture, so there are no lines to teach.");
                    return;
                }
                Build(pdfLines, null);
                Finish();
                return;
            }
            if (ext == ".srt" || ext == ".vtt" || ext == ".ass" || ext == ".ssa")
            {
                var cues = Srt.ParseFile(path);
                var ls = new List<string>();
                foreach (var c in cues) { if (!string.IsNullOrWhiteSpace(c.Text)) ls.Add(c.Text.Replace("\r", " ").Replace("\n", " ")); }
                Build(ls, cues.Select(c => c.Start).ToList());
            }
            else
            {
                Build(File.ReadAllLines(path).ToList(), null);
            }
            Finish();
        }

        static bool IsVideoExt(string ext)
        {
            switch (ext)
            {
                case ".mp4": case ".mkv": case ".avi": case ".mov": case ".webm": case ".m4v":
                case ".wmv": case ".ts": case ".mpg": case ".mpeg":
                case ".mp3": case ".m4a": case ".wav": case ".aac": case ".flac": case ".ogg":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// A video becomes a lesson the same way a subtitle file does: take the text that is already
        /// in the file (its subtitle track), else read the text off the picture, then translate and rank.
        /// When neither gives a line, say so plainly instead of showing an empty lesson.
        /// </summary>
        public void LoadVideo(string path)
        {
            VideoMode = true;
            LessonName = Path.GetFileName(path);
            lessonTitle.Text = LessonName;
            status.Text = "reading the video...";
            try
            {
                var probe = FF.Probe(path).GetAwaiter().GetResult();
                List<Cue> cues = null;
                string source = "";
                var textSub = probe.Subs.FirstOrDefault(s => !s.IsImage);
                if (textSub != null)
                {
                    string tmp = Path.Combine(Path.GetTempPath(), "vidlingo-learn-" + Guid.NewGuid().ToString("N") + ".srt");
                    try
                    {
                        if (FF.ExtractText(path, textSub.Index, tmp).GetAwaiter().GetResult())
                        {
                            cues = Srt.ParseFile(tmp);
                            source = "its subtitle track" + (textSub.Lang.Length > 0 ? " (" + textSub.Lang + ")" : "");
                        }
                    }
                    finally { try { File.Delete(tmp); } catch { } }
                }
                // A subtitle track that carries no text is the same as having no subtitles.
                if (cues != null) cues = cues.Where(c => !string.IsNullOrWhiteSpace(c.Text)).ToList();
                string ocrError = null;
                if ((cues == null || cues.Count == 0) && probe.Width > 0 && probe.Height > 0)
                {
                    var img = probe.Subs.FirstOrDefault(s => s.IsImage) ?? new StreamInfo { Width = probe.Width, Height = probe.Height };
                    try
                    {
                        cues = Task.Run(() => SubOcr.Run(path, img, probe, "en", null, CancellationToken.None)).GetAwaiter().GetResult();
                        if (cues != null && cues.Count > 0) source = "the text on the picture";
                    }
                    catch (Exception ocrEx) { ocrError = ocrEx.Message; cues = null; }
                }
                if (cues == null || cues.Count == 0)
                {
                    Blocks.Clear(); list.Items.Clear(); keys.Children.Clear();
                    if (probe.Width <= 0 || probe.Height <= 0)
                    {
                        // An audio-only file opens fine; saying "could not open" would be a lie.
                        ShowMessage("This file has no picture, so there is nothing to watch or read.\nلا يحتوي هذا الملف على صورة، فلا يوجد ما يُشاهد أو يُقرأ.");
                        status.Text = "no picture in this file";
                    }
                    else if (ocrError != null)
                    {
                        ShowMessage("Could not read the text on the picture: " + ocrError + "\nتعذر قراءة النص من الصورة.");
                        status.Text = "could not read the text on the picture";
                    }
                    else
                    {
                        ShowMessage("This video has no subtitle track and no readable text on the picture, so there is nothing to learn from it yet.\nلا يحتوي هذا الملف على ترجمة ولا نص مقروء على الصورة.");
                        status.Text = "no subtitles in this file";
                    }
                    return;
                }
                var ls = cues.Where(c => !string.IsNullOrWhiteSpace(c.Text)).Select(c => c.Text.Replace("\r", " ").Replace("\n", " ")).ToList();
                Build(ls, cues.Select(c => c.Start).ToList());
                AttachMedia(path);
                Finish();
                status.Text = Blocks.Count + " lines from " + source;
            }
            catch (Exception ex)
            {
                ShowMessage("Could not open this file: " + ex.Message + "\nتعذر فتح هذا الملف.");
                status.Text = "could not open the file";
            }
        }

        void AttachMedia(string path)
        {
            videoHost.Visibility = Visibility.Visible;
            try
            {
                media.Source = new Uri(path, UriKind.Absolute);
                media.Position = TimeSpan.Zero;
            }
            catch { }
        }

        void Toggle()
        {
            if (!VideoMode || media.Source == null) return;
            if (playing) { try { media.Pause(); } catch { } playing = false; playBtn.Content = "Play"; }
            else { try { media.Play(); } catch { } playing = true; playBtn.Content = "Pause"; }
        }

        void Follow()
        {
            if (!VideoMode || Blocks.Count == 0) return;
            double t = 0;
            try { t = media.Position.TotalSeconds; } catch { return; }
            clock.Text = TimeSpan.FromSeconds(t).ToString(@"mm\:ss");
            int idx = -1;
            for (int i = 0; i < Blocks.Count; i++) if (Blocks[i].Time <= t + 0.08) idx = i;
            if (idx >= 0 && idx != current) Select(idx);
        }

        /// <summary>Fills in the Arabic for every line that has none, one line at a time.</summary>
        public async Task TranslateAllAsync()
        {
            int done = 0;
            for (int i = 0; i < Blocks.Count; i++)
            {
                var b = Blocks[i];
                if (!b.PendingAr) continue;
                try
                {
                    var ar = await Translator.ToArabic(b.En);
                    if (!string.IsNullOrWhiteSpace(ar)) { b.Ar = ar.Trim(); b.PendingAr = false; done++; }
                }
                catch { }
                int keep = list.SelectedIndex;
                list.Items.Clear();
                for (int k = 0; k < Blocks.Count; k++) list.Items.Add(BlockItem(k));
                list.SelectedIndex = keep;
                if (i == current) ShowBlock(current);
            }
            if (done > 0) status.Text = LessonName + "  ·  " + Blocks.Count + " lines, " + done + " translated";
        }

        /// <summary>Blocking translation for the offscreen render, where nothing may outlive the call.</summary>
        public int TranslateAllSync()
        {
            int done = 0;
            foreach (var b in Blocks)
            {
                if (!b.PendingAr) continue;
                try
                {
                    var ar = Translator.ToArabic(b.En).GetAwaiter().GetResult();
                    if (!string.IsNullOrWhiteSpace(ar)) { b.Ar = ar.Trim(); b.PendingAr = false; done++; }
                }
                catch { }
            }
            int keep = list.SelectedIndex;
            list.Items.Clear();
            for (int k = 0; k < Blocks.Count; k++) list.Items.Add(BlockItem(k));
            list.SelectedIndex = keep;
            if (current >= 0) ShowBlock(current);
            return done;
        }

        /// <summary>Plays for a moment and lets the window draw, for the offscreen picture.</summary>
        public void PlayFor(double seconds)
        {
            if (!VideoMode || media.Source == null) return;
            try { media.Play(); playing = true; playBtn.Content = "Pause"; } catch { }
            // Keep the message pump running while the player decodes, otherwise no frame is drawn.
            var frame = new System.Windows.Threading.DispatcherFrame();
            var stop = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(seconds)
            };
            stop.Tick += (o, e) => { stop.Stop(); frame.Continue = false; };
            stop.Start();
            try { System.Windows.Threading.Dispatcher.PushFrame(frame); } catch { }
            try { media.Pause(); } catch { }
            playing = false;
            Follow();
        }

        void ShowMessage(string text)
        {
            lines.Children.Clear();
            lines.Children.Add(new TextBlock { Text = text, Foreground = Dim, FontSize = 15, TextWrapping = TextWrapping.Wrap, LineHeight = 26 });
        }

        public void LoadText(string text, string name)
        {
            LessonName = name ?? "";
            var raw = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var ls = new List<string>();
            foreach (var l in raw)
            {
                var t = l.Trim();
                if (t.Length > 0) ls.Add(t);
            }
            Build(ls, null);
            Finish();
        }

        void Finish()
        {
            lessonTitle.Text = string.IsNullOrEmpty(LessonName) ? Blocks.Count + " blocks" : LessonName + "  ·  " + Blocks.Count + " blocks";
            list.Items.Clear();
            for (int i = 0; i < Blocks.Count; i++) list.Items.Add(BlockItem(i));
            BuildKeyWords();
            if (Blocks.Count > 0) { list.SelectedIndex = 0; ShowBlock(0); }
            else ShowEmpty();
        }

        // One row in the block list: the English line with its Arabic under it.
        ListBoxItem BlockItem(int i)
        {
            var b = Blocks[i];
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = b.En, Foreground = Text, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                FlowDirection = FlowDirection.LeftToRight
            });
            sp.Children.Add(new TextBlock
            {
                Text = b.Ar.Length > 0 ? b.Ar : "Arabic pending",
                Foreground = b.Ar.Length > 0 ? Gold : Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                FlowDirection = FlowDirection.RightToLeft,
                TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 2, 0, 0)
            });
            var it = new ListBoxItem { Content = sp, Padding = new Thickness(10, 7, 10, 7), Background = Panel, Foreground = Text, Margin = new Thickness(0, 0, 0, 3) };
            return it;
        }

        // A bilingual file puts the Arabic line under its English line; an English-only file leaves
        // the Arabic pending, which is shown as pending rather than guessed.
        void Build(List<string> linesIn, List<double> times)
        {
            Blocks.Clear();
            for (int i = 0; i < linesIn.Count; i++)
            {
                string t = Clean(linesIn[i]);
                if (t.Length == 0) continue;
                if (DictDb.IsArabic(t))
                {
                    if (Blocks.Count > 0 && Blocks[Blocks.Count - 1].Ar.Length == 0)
                    {
                        Blocks[Blocks.Count - 1].Ar = t;
                        Blocks[Blocks.Count - 1].PendingAr = false;
                    }
                    continue;
                }
                Blocks.Add(new Block { En = t, PendingAr = true, Time = times != null && i < times.Count ? times[i] : 0 });
            }
        }

        static string Clean(string s)
        {
            s = Regex.Replace(s ?? "", "<[^>]+>", " ");
            s = Regex.Replace(s, "\\{\\\\[^}]*\\}", " ");
            s = s.Replace("&nbsp;", " ");
            return Regex.Replace(s, "\\s+", " ").Trim();
        }

        public void ShowBlock(int i)
        {
            if (i < 0 || i >= Blocks.Count) return;
            current = i;
            var b = Blocks[i];
            lines.Children.Clear();

            lines.Children.Add(new TextBlock { Text = (i + 1) + " / " + Blocks.Count, Foreground = Dim, FontSize = 11, Margin = new Thickness(0, 0, 0, 10) });
            lines.Children.Add(new TextBlock
            {
                Text = b.En, Foreground = Text, FontSize = 26, TextWrapping = TextWrapping.Wrap, LineHeight = 38,
                TextAlignment = TextAlignment.Left, FlowDirection = FlowDirection.LeftToRight
            });

            if (b.Ar.Length > 0)
                lines.Children.Add(new TextBlock
                {
                    Text = b.Ar, Foreground = Gold, FontSize = 24, TextWrapping = TextWrapping.Wrap, LineHeight = 36,
                    TextAlignment = TextAlignment.Right, FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(0, 12, 0, 0)
                });
            else if (b.PendingAr)
                lines.Children.Add(new TextBlock
                {
                    Text = "Arabic pending - this line has no Arabic in the file yet",
                    Foreground = Dim, FontSize = 12, Margin = new Thickness(0, 12, 0, 0)
                });

            var words = Words(b.En).Where(w => !Stop.Contains(w)).Distinct(StringComparer.OrdinalIgnoreCase).Take(14).ToList();
            if (words.Count > 0)
            {
                lines.Children.Add(new TextBlock { Text = "WORDS IN THIS BLOCK", Foreground = Dim, FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 22, 0, 8) });
                var wrap = new WrapPanel();
                foreach (var w in words)
                {
                    var chip = new Border { Background = Panel, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6) };
                    var sp = new StackPanel { Orientation = Orientation.Horizontal };
                    sp.Children.Add(new TextBlock { Text = w, Foreground = Text, FontSize = 13 });
                    var ar = Gloss(w, b.En);
                    if (ar.Length > 0) sp.Children.Add(new TextBlock { Text = ar, Foreground = Dim, FontSize = 12, FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(7, 0, 0, 0) });
                    chip.Child = sp;
                    chip.Cursor = System.Windows.Input.Cursors.Hand;
                    chip.ToolTip = "Look up " + w;
                    chip.MouseLeftButtonUp += (o, e) => OpenWord(w);
                    wrap.Children.Add(chip);
                }
                lines.Children.Add(wrap);
            }
        }

        void OpenWord(string w)
        {
            try
            {
                var r = dict != null ? dict.Lookup(w) : null;
                if (r == null || !r.Found) { status.Text = "not in the dictionary: " + w; return; }
                status.Text = w + " - " + r.ArabicSummary(4);
            }
            catch { }
        }

        static readonly HashSet<string> Determiners = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "the","a","an","this","that","these","those","my","our","your","his","her","its","their","some","any","every","no","each" };

        static readonly HashSet<string> Modals = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "will","can","could","should","would","must","may","might","shall","do","does","did","not","don't","doesn't","didn't","cannot" };

        /// <summary>
        /// The part of speech a word carries in one sentence, from the words around it. It answers
        /// noun or verb where the sentence is clear and gives no opinion otherwise.
        /// </summary>
        public static string PosIn(string word, string sentence)
        {
            if (string.IsNullOrEmpty(word) || string.IsNullOrEmpty(sentence)) return "";
            var toks = new List<string>();
            foreach (Match m in Regex.Matches(sentence, @"[A-Za-z][A-Za-z'\-]*")) toks.Add(m.Value.ToLowerInvariant());
            int i = toks.IndexOf(word.ToLowerInvariant());
            if (i < 0) return "";
            string prev = i > 0 ? toks[i - 1] : "";
            string w = word.ToLowerInvariant();
            if (prev == "to" || Modals.Contains(prev)) return "verb";
            if (Determiners.Contains(prev)) return "noun";
            if (w.EndsWith("ing") || w.EndsWith("ed")) return "verb";
            if (w.EndsWith("ly") && w.Length > 4) return "adv";
            if (w.EndsWith("s") && !w.EndsWith("ss") && w.Length > 2) return "verb";
            return "";
        }

        /// <summary>Every Arabic the dictionary holds for one part of speech, in its own order.</summary>
        public List<string> ArabicForms(string w, string pos)
        {
            var list = new List<string>();
            try
            {
                if (dict == null || string.IsNullOrEmpty(w)) return list;
                var r = dict.Lookup(w);
                if (r == null || !r.Found) return list;
                foreach (var b in r.Blocks)
                    if (DictResult.PosMatches(b.Pos, pos))
                        foreach (var a in b.Ar)
                            if (!list.Contains(a)) list.Add(a);
            }
            catch { }
            return list;
        }

        /// <summary>The Arabic for a word as one sentence uses it: that sense only, never the whole entry.</summary>
        public string Gloss(string w, string sentence)
        {
            var pos = PosIn(w, sentence);
            var ar = GlossOne(w, pos);
            if (ar.Length == 0) ar = GlossOne(w, "");
            if (ar.Length == 0)
            {
                // planted and needs are not headwords; their base is what the dictionary has.
                foreach (var b in Bases(w))
                {
                    ar = GlossOne(b, pos);
                    if (ar.Length == 0) ar = GlossOne(b, "");
                    if (ar.Length > 0) break;
                }
            }
            return ar;
        }

        string Gloss(string w) { return Gloss(w, ""); }

        /// <summary>The dictionary's IPA for a word, or for its base form, wrapped in slashes. Empty when the data has none.</summary>
        public string Pronunciation(string w)
        {
            var ipa = IpaOne(w);
            if (ipa.Length == 0) foreach (var b in Bases(w)) { ipa = IpaOne(b); if (ipa.Length > 0) break; }
            return ipa.Length == 0 ? "" : "/" + ipa.Trim('/') + "/";
        }

        string IpaOne(string w)
        {
            try
            {
                if (dict == null || string.IsNullOrEmpty(w)) return "";
                var r = dict.Lookup(w);
                if (r == null || !r.Found) return "";
                return (r.Ipa ?? "").Trim();
            }
            catch { return ""; }
        }

        /// <summary>The lesson line a word came from, so its card can show it in context.</summary>
        public string ExampleFor(string w)
        {
            foreach (var b in Blocks)
                foreach (var x in Words(b.En))
                    if (string.Equals(x, w, StringComparison.OrdinalIgnoreCase)) return b.En.Trim();
            return "";
        }

        string GlossOne(string w, string pos)
        {
            try
            {
                if (dict == null || string.IsNullOrEmpty(w)) return "";
                var r = dict.Lookup(w);
                if (r == null || !r.Found) return "";
                if (!string.IsNullOrEmpty(pos))
                {
                    var one = r.ArabicFor(pos);
                    if (one.Length > 0) return one;
                }
                return r.ArabicSummary(1);
            }
            catch { return ""; }
        }

        static IEnumerable<string> Bases(string w)
        {
            if (w.Length > 4 && w.EndsWith("ies")) yield return w.Substring(0, w.Length - 3) + "y";
            if (w.Length > 3 && w.EndsWith("es")) yield return w.Substring(0, w.Length - 2);
            if (w.Length > 3 && w.EndsWith("s")) yield return w.Substring(0, w.Length - 1);
            if (w.Length > 4 && w.EndsWith("ed"))
            {
                var b = w.Substring(0, w.Length - 2);
                yield return b;
                yield return b + "e";
                if (b.Length > 2 && b[b.Length - 1] == b[b.Length - 2]) yield return b.Substring(0, b.Length - 1);
            }
            if (w.Length > 5 && w.EndsWith("ing"))
            {
                var b = w.Substring(0, w.Length - 3);
                yield return b;
                yield return b + "e";
                if (b.Length > 2 && b[b.Length - 1] == b[b.Length - 2]) yield return b.Substring(0, b.Length - 1);
            }
            if (w.Length > 5 && w.EndsWith("ly")) yield return w.Substring(0, w.Length - 2);
        }

        static IEnumerable<string> Words(string s)
        {
            foreach (Match m in Regex.Matches(s ?? "", "[A-Za-z][A-Za-z'\\-]+"))
            {
                var w = m.Value.Trim('\'', '-').ToLowerInvariant();
                if (w.Length > 1) yield return w;
            }
        }

        // The words worth learning in this lesson: frequent first, longer words ahead of short ones,
        // everyday filler dropped. Each one carries its Arabic meaning from the built-in dictionary.
        public List<KeyValuePair<string, int>> RankKeyWords(int take = 18)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in Blocks)
                foreach (var w in Words(b.En))
                {
                    if (Stop.Contains(w)) continue;
                    int n; counts.TryGetValue(w, out n); counts[w] = n + 1;
                }
            var ranked = counts
                .Select(kv => new { W = kv.Key, N = kv.Value, Score = kv.Value * (1.0 + Math.Min(6, Math.Max(0, kv.Key.Length - 3)) * 0.25) })
                .OrderByDescending(x => x.Score).ThenBy(x => x.W)
                .Take(take)
                .ToList();
            return ranked.Select(x => new KeyValuePair<string, int>(x.W, x.N)).ToList();
        }

        void BuildKeyWords()
        {
            keys.Children.Clear();
            var ranked = RankKeyWords();
            foreach (var kv in ranked)
            {
                var row = new Border { Background = Panel, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 7) };
                var sp = new StackPanel();
                var top = new StackPanel { Orientation = Orientation.Horizontal };
                top.Children.Add(new TextBlock { Text = kv.Key, Foreground = Text, FontSize = 15, FontWeight = FontWeights.SemiBold });
                top.Children.Add(new Border
                {
                    Background = Accent, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 1, 0, 0),
                    Child = new TextBlock { Text = "x" + kv.Value, Foreground = Brushes.White, FontSize = 11 }
                });
                sp.Children.Add(top);
                var ar = Gloss(kv.Key, ExampleFor(kv.Key));
                sp.Children.Add(new TextBlock
                {
                    Text = ar.Length > 0 ? ar : "-",
                    Foreground = ar.Length > 0 ? Gold : Dim, FontSize = 14, FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap
                });
                var ipa = Pronunciation(kv.Key);
                if (ipa.Length > 0)
                    sp.Children.Add(new TextBlock { Text = ipa, Foreground = Dim, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
                var eg = ExampleFor(kv.Key);
                if (eg.Length > 0)
                    sp.Children.Add(new TextBlock
                    {
                        Text = eg, Foreground = Dim, FontSize = 11, FontStyle = FontStyles.Italic,
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0),
                        FlowDirection = FlowDirection.LeftToRight
                    });
                row.Child = sp;
                row.Cursor = System.Windows.Input.Cursors.Hand;
                row.ToolTip = "Look up " + kv.Key;
                row.MouseLeftButtonUp += (o, e) => OpenWord(kv.Key);
                keys.Children.Add(row);
            }
            if (ranked.Count == 0)
                keys.Children.Add(new TextBlock { Text = "No words yet - open a lesson first.", Foreground = Dim, FontSize = 12 });
        }

        public int FirstBlockOf(string word)
        {
            for (int i = 0; i < Blocks.Count; i++)
                if (Words(Blocks[i].En).Any(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase))) return i;
            return -1;
        }

        public void Select(int i)
        {
            if (i < 0 || i >= Blocks.Count) return;
            list.SelectedIndex = i;
            list.ScrollIntoView(list.Items[i]);
            ShowBlock(i);
        }
    }
}
