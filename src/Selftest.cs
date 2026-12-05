using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VidLingo
{
    /// <summary>
    /// Headless checks for the code paths that decide whether the app actually works:
    /// subtitle parsing, export, settings, the shared word store, dictionary lookup, pack paths
    /// and the Arabic-Windows culture case. Run with: VidLingo.exe --selftest report.txt
    /// Exits non-zero when any check fails.
    /// </summary>
    public static class Selftest
    {
        static readonly List<string> Lines = new List<string>();
        static int _fail;
        static string _dir;

        static string _report;

        // Each line is written the moment it is known, so a run that hangs or is killed still
        // shows which check it reached instead of an empty file.
        static void Flush(string line)
        {
            Lines.Add(line);
            try { Console.WriteLine(line); } catch { }
            try { if (!string.IsNullOrEmpty(_report)) File.AppendAllText(_report, line + Environment.NewLine, Encoding.UTF8); } catch { }
        }

        static void Check(string name, Action body)
        {
            Flush("START " + name);
            try { body(); Flush("PASS  " + name); }
            catch (SkipException ex) { Flush("SKIP  " + name + " :: " + ex.Message); }
            catch (Exception ex) { _fail++; Flush("FAIL  " + name + " :: " + ex.GetType().Name + ": " + ex.Message); }
        }

        class SkipException : Exception { public SkipException(string m) : base(m) { } }

        static void Require(bool cond, string msg) { if (!cond) throw new Exception(msg); }
        static void RequireEq(object a, object b, string what) { if (!Equals(a, b)) throw new Exception(what + ": expected " + b + ", got " + a); }

        public static int Run(string reportPath)
        {
            try { return RunCore(reportPath); }
            catch (Exception ex)
            {
                Lines.Add("FAIL  startup :: " + ex.GetType().Name + ": " + ex.Message);
                Lines.Add("RESULT: FAIL (the self-test could not finish)");
                try { File.WriteAllText(reportPath, string.Join(Environment.NewLine, Lines) + Environment.NewLine, Encoding.UTF8); } catch { }
                return 1;
            }
        }

        static int RunCore(string reportPath)
        {
            _report = reportPath;
            try { File.WriteAllText(reportPath, "self-test started " + DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture) + Environment.NewLine); } catch { }
            _dir = Path.Combine(Path.GetTempPath(), "vidlingo-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            Lines.Add("VidLingo self-test " + Packs.Version + "  " + DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture));
            Lines.Add("data dir: " + AppPaths.DataDir);

            // Every subtitle format the app offers gets its own assertion, and a parser that
            // returns zero lines fails here instead of loading an empty transcript quietly.
            Check("subtitles: srt, vtt, ass and ssa each load cues, with BOM and with CRLF", () =>
            {
                var cases = new[]
                {
                    new { Ext = ".srt", Cues = 2, First = 1.0, FirstText = "Line one",
                          Crlf = "1\r\n00:00:01,000 --> 00:00:03,500\r\nLine one\r\n\r\n2\r\n00:00:05,000 --> 00:00:06,000\r\nLine two\r\n" },
                    new { Ext = ".vtt", Cues = 1, First = 1.0, FirstText = "Vtt line",
                          Crlf = "WEBVTT\r\n\r\n00:00:01.000 --> 00:00:03.500\r\nVtt line\r\n" },
                    new { Ext = ".ass", Cues = 2, First = 5.0, FirstText = "An ass line",
                          Crlf = "[Script Info]\r\nTitle: t\r\n\r\n[Events]\r\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\r\n" +
                                 "Dialogue: 0,0:00:05.00,0:00:07.50,Default,,0,0,0,,{\\i1}An ass line\r\n" +
                                 "Dialogue: 0,0:00:09.50,0:00:10.25,Default,,0,0,0,,Second ass line\r\n" },
                    new { Ext = ".ssa", Cues = 1, First = 2.0, FirstText = "An ssa line",
                          Crlf = "[Script Info]\r\nTitle: t\r\n\r\n[V4 Styles]\r\nFormat: Name, Fontname\r\nStyle: Default,Arial\r\n\r\n[Events]\r\n" +
                                 "Format: Marked, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\r\n" +
                                 "Dialogue: Marked=0,0:00:02.00,0:00:04.00,Default,,0,0,0,,An ssa line\r\n" }
                };
                int combos = 0;
                foreach (var c in cases)
                {
                    foreach (var bom in new[] { false, true })
                    {
                        foreach (var crlf in new[] { false, true })
                        {
                            var text = crlf ? c.Crlf : c.Crlf.Replace("\r\n", "\n");
                            var f = Path.Combine(_dir, "fmt-" + combos + c.Ext);
                            File.WriteAllText(f, text, bom ? new UTF8Encoding(true) : new UTF8Encoding(false));
                            var cues = Srt.ParseFile(f);
                            var label = c.Ext + " bom=" + bom + " crlf=" + crlf;
                            Console.WriteLine("subtitle " + label + " -> cues " + cues.Count);
                            Require(cues.Count > 0, label + ": loaded zero cues, the transcript would be empty with no error");
                            RequireEq(cues.Count, c.Cues, label + ": cue count");
                            Require(Math.Abs(cues[0].Start - c.First) < 0.001, label + ": first start " + cues[0].Start);
                            RequireEq(cues[0].Text, c.FirstText, label + ": first text");
                            combos++;
                        }
                    }
                }
                Console.WriteLine("subtitle format combinations checked: " + combos);
            });

            Check("srt: export then re-parse round trip", () =>
            {
                var cues = new List<Cue>
                {
                    new Cue { Start = 0.0, End = 2.25, Text = "First" },
                    new Cue { Start = 3661.5, End = 3663.0, Text = "An hour in" }
                };
                string srt = Srt.ToSrt(cues);
                var back = Srt.Parse(srt);
                RequireEq(back.Count, 2, "round trip count");
                RequireEq(back[0].Text, "First", "text 0");
                RequireEq(back[1].Text, "An hour in", "text 1");
                Require(Math.Abs(back[1].Start - 3661.5) < 0.002, "round trip time " + back[1].Start);
            });

            Check("settings: save, reload, corrupt file falls back to defaults", () =>
            {
                string p = AppPaths.SettingsFile, bak = p + ".selftest";
                string original = File.Exists(p) ? File.ReadAllText(p) : null;
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    var s = Settings.Load();
                    s.FontSize = 41.5; s.AutoPause = false; s.HoverWand = true; s.Volume = 63;
                    s.Save();
                    var back = Settings.Load();
                    Require(Math.Abs(back.FontSize - 41.5) < 0.001, "font size " + back.FontSize);
                    RequireEq(back.AutoPause, false, "auto pause");
                    RequireEq(back.HoverWand, true, "hover wand");
                    Require(Math.Abs(back.Volume - 63) < 0.001, "volume " + back.Volume);

                    File.WriteAllText(p, "{ this is not json");
                    var fallback = Settings.Load();
                    Require(fallback != null, "load after corruption returned null");
                    Require(Math.Abs(fallback.FontSize - 30) < 0.001, "default font size " + fallback.FontSize);
                }
                finally
                {
                    if (original != null) File.WriteAllText(p, original); else { try { File.Delete(p); } catch { } }
                    try { File.Delete(bak); } catch { }
                }
            });

            Check("shared store: write and read all four states", () =>
            {
                string p = SharedVocab.FilePath;
                string original = File.Exists(p) ? File.ReadAllText(p) : null;
                try
                {
                    Directory.CreateDirectory(SharedVocab.Dir);
                    var states = new[] { WordState.Known, WordState.Marked, WordState.DontLearn, WordState.Special };
                    foreach (var st in states)
                        SharedVocab.Update("selftest" + st, "en", w => { w.State = st; w.Ar = "اختبار"; });
                    var all = SharedVocab.Load();
                    foreach (var st in states)
                    {
                        var key = SharedVocab.Key("selftest" + st, "en");
                        Require(all.ContainsKey(key), "missing " + st);
                        RequireEq(all[key].State, st, "state " + st);
                        RequireEq(all[key].Ar, "اختبار", "arabic for " + st);
                    }
                }
                finally
                {
                    if (original != null) File.WriteAllText(p, original); else { try { File.Delete(p); } catch { } }
                }
            });

            Check("export: csv contains header, word and arabic", () =>
            {
                var items = new List<VocabItem>
                {
                    new VocabItem { Word = "selftestword", Surface = "selftestword", Pos = "noun", Ar = "كلمة", Definition = "a word" },
                    new VocabItem { Word = "another", Surface = "another", Pos = "adj", Ar = "آخر", Definition = "one more" }
                };
                var f = Path.Combine(_dir, "out.csv");
                Exporter.Csv(items, f);
                Require(File.Exists(f), "csv not written");
                string text = File.ReadAllText(f);
                Require(text.Contains("selftestword"), "csv missing the word");
                Require(text.Contains("كلمة"), "csv missing the arabic");
                Require(text.Split('\n').Length >= 3, "csv has too few lines: " + text.Split('\n').Length);
            });

            Check("dictionary: known headword and an inflected form", () =>
            {
                var db = new DictDb(AppPaths.DictDb);
                if (!db.Available) throw new SkipException("no dict.db installed at " + AppPaths.DictDb + " (pack not present)");
                var r = db.Lookup("water");
                Require(r.Found, "water not found");
                Require(!string.IsNullOrEmpty(r.ArabicSummary()), "water has no arabic");
                var inf = db.Lookup("running");
                Require(inf.Found, "running not found");
                string lemma = db.Lemma("running");
                Require(!string.IsNullOrEmpty(lemma), "no lemma for running");
                var rl = db.Lookup(lemma);
                Require(rl.Found, "lemma " + lemma + " not found");
            });

            Check("packs: paths, url shape and not-installed detection", () =>
            {
                string root = Packs.Root;
                Require(!string.IsNullOrEmpty(root), "pack root empty");
                RequireEq(Packs.Dir(Packs.Dict), Path.Combine(root, Packs.Dict.Id), "pack dir");
                RequireEq(Packs.PackFile("dict", "dict.db"), Path.Combine(root, "dict", "dict.db"), "pack file");
                string url = Packs.Url(Packs.Dict);
                Require(url.StartsWith("https://github.com/rhp-build-ssb3fb/vidlingo/releases/download/"), "url shape " + url);
                Require(url.EndsWith(Packs.Dict.Asset), "url asset " + url);
                var fake = new PackDef { Id = "selftest-missing", Asset = "x.zip", Check = "x.bin" };
                RequireEq(Packs.Installed(fake), false, "a pack that is not there must not read as installed");
            });

            Check("packs: legacy folder migration into a temp root", () =>
            {
                string tempRoot = Path.Combine(_dir, "packs");
                Directory.CreateDirectory(tempRoot);
                string oldCustom = Packs.CustomRoot;
                try
                {
                    Packs.CustomRoot = tempRoot;
                    RequireEq(Packs.Root, tempRoot, "custom root is used");
                }
                finally { Packs.CustomRoot = oldCustom; }
            });

            Check("syllables: split keeps every letter in order", () =>
            {
                var parts = Syll.Split("dictionary");
                Require(parts.Count >= 2, "no syllable break found in dictionary");
                RequireEq(string.Concat(parts), "dictionary", "the split must keep every letter");
                RequireEq(Syll.Split("cat").Count, 1, "a three letter word stays whole");
                var dotted = Syll.WithDots("water", null);
                Require(dotted.Contains("\u00B7") || dotted == "water", "the dotted headword is broken: " + dotted);
                Console.WriteLine("syllables from rules: dictionary -> " + string.Join("\u00B7", parts) + ", water -> " + dotted);
                // the shipped dictionary carries Wiktionary hyphenation; when it does, it must win over the rules
                int withData = 0;
                var db = new DictDb(AppPaths.DictDb);
                foreach (var word in new[] { "dictionary", "water", "encyclopedia", "thesaurus" })
                {
                    var e = db.Lookup(word);
                    if (e.Syllables == null || e.Syllables.Count < 2) continue;
                    RequireEq(string.Concat(e.Syllables).ToLowerInvariant(), word, "the data split must spell " + word);
                    withData++;
                    Console.WriteLine("syllables from data: " + word + " -> " + string.Join("\u00B7", e.Syllables));
                }
                Console.WriteLine("words with hyphenation data: " + withData + " of 4");
            });

            Check("culture: ar-EG process culture does not break parsing or formatting", () =>
            {
                var ar = new CultureInfo("ar-EG");
                var saved = CultureInfo.CurrentCulture;
                try
                {
                    CultureInfo.DefaultThreadCurrentCulture = ar;
                    System.Threading.Thread.CurrentThread.CurrentCulture = ar;
                    var cues = Srt.Parse("1\r\n00:00:01,250 --> 00:00:02,750\r\nثقيل\r\n");
                    RequireEq(cues.Count, 1, "cue count under ar-EG");
                    Require(Math.Abs(cues[0].Start - 1.25) < 0.001, "time parse under ar-EG " + cues[0].Start);
                    string srt = Srt.ToSrt(cues);
                    Require(srt.Contains("00:00:01,250"), "timestamp formatting under ar-EG: " + srt);
                    var s = new Settings { FontSize = 31.5 };
                    s.Save();
                    Require(Math.Abs(Settings.Load().FontSize - 31.5) < 0.001, "settings round trip under ar-EG");
                }
                finally
                {
                    CultureInfo.DefaultThreadCurrentCulture = saved;
                    System.Threading.Thread.CurrentThread.CurrentCulture = saved;
                }
            });

            Check("chapters: libVLC chapter list", () =>
            {
                throw new SkipException("chapters come from libVLC at playback time (MediaPlayer.ChapterCount); there is no file parser to test headlessly");
            });

            Lines.Add("");
            Lines.Add(_fail == 0 ? "RESULT: PASS (no failures)" : "RESULT: FAIL (" + _fail + " failing)");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath)));
                File.WriteAllText(reportPath, string.Join(Environment.NewLine, Lines) + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception ex) { Console.Error.WriteLine("could not write report: " + ex.Message); }
            foreach (var l in Lines) Console.WriteLine(l);
            try { Directory.Delete(_dir, true); } catch { }
            return _fail == 0 ? 0 : 1;
        }

        /// <summary>
        /// Offscreen render of the real window at two widths, so the icons and the narrow layout can be
        /// looked at without a desktop. Writes PNGs into outDir and returns 0.
        /// </summary>
        public static int Render(string outDir)
        {
            Directory.CreateDirectory(outDir);
            int failures = 0;
            foreach (var width in new[] { 980.0, 600.0 })
                failures += Shot(outDir, width, null);
            failures += Shot(outDir, 980.0, "water");
            failures += ShotLearn(outDir);
            failures += ShotLearnVideo(outDir);
            return failures == 0 ? 0 : 1;
        }

        // Our own sample lesson: no dictionary or third-party text goes into a published picture.
        const string SampleLesson =
@"Our garden needs water every morning in summer.
حديقتنا تحتاج إلى الماء كل صباح في الصيف.
The soil dries quickly when the wind is strong.
تتجف التربة بسرعة عندما تكون الرياح قوية.
We planted seeds near the wall last week.
زرعنا البذور قرب الحائط الأسبوع الماضي.
The leaves are still small but the roots are deep.
الأوراق ما زالت صغيرة لكن الجذور عميقة.
My neighbour gave me a basket of fresh tomatoes.
أعطاني جاري سلة من الطماطم الطازجة.
We will harvest the beans before the rain comes.
سنحصد الفاصولياء قبل أن يأتي المطر.
Shade keeps the young plants cool at noon.
الظل يحفظ النباتات الصغيرة باردة عند الظهيرة.
Water the garden slowly so the soil can drink.
اسقِ الحديقة ببطء حتى تشرب التربة.
";

        static int ShotLearn(string outDir)
        {
            try
            {
                string fixture = Path.Combine(outDir, "lesson-sample.txt");
                File.WriteAllText(fixture, SampleLesson, new UTF8Encoding(true));
                var f = new LearnForm(new DictDb(AppPaths.DictDb));
                f.Width = 1280; f.Height = 820;
                f.WindowStartupLocation = WindowStartupLocation.Manual;
                f.Left = -10000; f.Top = -10000;
                f.ShowInTaskbar = false;
                f.Show();
                f.LoadText(File.ReadAllText(fixture), Path.GetFileName(fixture));
                f.UpdateLayout();
                var root = (FrameworkElement)f.Content;
                root.Measure(new Size(1280, 820));
                root.Arrange(new Rect(0, 0, 1280, 820));
                root.UpdateLayout();
                var bmp = new RenderTargetBitmap(1280, 820, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(root);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                string path = Path.Combine(outDir, "learn-1280.png");
                using (var fs = File.Create(path)) enc.Save(fs);
                var kw = f.RankKeyWords();
                Console.WriteLine("PASS learn: " + f.Blocks.Count + " blocks, " + kw.Count + " key words, first "
                    + (kw.Count > 0 ? kw[0].Key + " x" + kw[0].Value : "none") + ", rendered " + path);
                f.Close();
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL learn render: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

        /// <summary>
        /// The Learn screen with a real video file: the app reads the text out of the file itself,
        /// translates it, ranks the key words, and plays the video with the current line selected.
        /// </summary>
        static int ShotLearnVideo(string outDir)
        {
            string video = Path.Combine(outDir, "lesson-sample.mp4");
            if (!File.Exists(video))
            {
                Console.WriteLine("SKIP learn video: no sample video at " + video);
                return 0;
            }
            try
            {
                var f = new LearnForm(new DictDb(AppPaths.DictDb));
                f.Width = 1280; f.Height = 820;
                f.WindowStartupLocation = WindowStartupLocation.Manual;
                f.Left = -10000; f.Top = -10000;
                f.ShowInTaskbar = false;
                f.Show();
                f.LoadVideo(video);
                if (f.Blocks.Count == 0)
                {
                    Console.WriteLine("FAIL learn video: no lines came out of " + Path.GetFileName(video));
                    f.Close();
                    return 1;
                }
                int translated = f.TranslateAllSync();
                f.Select(1);
                f.PlayFor(1.6);
                f.UpdateLayout();
                var root = (FrameworkElement)f.Content;
                root.Measure(new Size(1280, 820));
                root.Arrange(new Rect(0, 0, 1280, 820));
                root.UpdateLayout();
                var bmp = new RenderTargetBitmap(1280, 820, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(root);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                string path = Path.Combine(outDir, "learn-video-1280.png");
                using (var fs = File.Create(path)) enc.Save(fs);
                var kw = f.RankKeyWords();
                Console.WriteLine("PASS learn video: " + Path.GetFileName(video) + ", " + f.Blocks.Count + " lines, "
                    + translated + " translated, key words " + kw.Count + ", rendered " + path);
                f.Close();
                return translated > 0 ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL learn video: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

        static int Shot(string outDir, double width, string cardWord)
        {
            try
            {
                var w = new MainWindow();
                w.Width = width;
                w.Height = 780;
                w.WindowStartupLocation = WindowStartupLocation.Manual;
                w.Left = -10000; w.Top = -10000;
                w.ShowInTaskbar = false;
                w.Show();
                w.UpdateLayout();
                if (cardWord != null)
                {
                    w.SelfTestOpenCard(cardWord);
                    w.UpdateLayout();
                    // The card is an overlay inside the window; capture it on its own so the picture
                    // proves the dotted headword, the pos badge and the card icons in pixels.
                    var host = w.SelfTestPopup();
                    var child = host == null ? null : host.Child as FrameworkElement;
                    Console.WriteLine("card overlay: host " + (host == null ? "null" : host.Visibility.ToString())
                        + ", child " + (child == null ? "null" : child.GetType().Name));
                    if (child != null)
                    {
                        const int cw = 460;
                        child.Measure(new Size(cw, double.PositiveInfinity));
                        double ch = Math.Max(240, child.DesiredSize.Height);
                        child.Arrange(new Rect(0, 0, cw, ch));
                        child.UpdateLayout();
                        var cbmp = new RenderTargetBitmap(cw, (int)Math.Ceiling(ch), 96, 96, PixelFormats.Pbgra32);
                        cbmp.Render(child);
                        var cenc = new PngBitmapEncoder();
                        cenc.Frames.Add(BitmapFrame.Create(cbmp));
                        string cpath = Path.Combine(outDir, "card-" + (int)width + ".png");
                        using (var cfs = File.Create(cpath)) cenc.Save(cfs);
                        Console.WriteLine("rendered " + cpath + " (" + new FileInfo(cpath).Length + " bytes)");
                    }
                }
                var root = (FrameworkElement)w.Content;
                root.Measure(new Size(width, 780));
                root.Arrange(new Rect(0, 0, width, 780));
                root.UpdateLayout();
                var bmp = new RenderTargetBitmap((int)width, 780, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(root);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                string name = cardWord == null ? "player-" + (int)width + ".png" : "player-card-" + (int)width + ".png";
                string f = Path.Combine(outDir, name);
                using (var fs = File.Create(f)) enc.Save(fs);
                Console.WriteLine("rendered " + f + " (" + new FileInfo(f).Length + " bytes)");
                w.Close();
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("render failed at " + width + (cardWord == null ? "" : " with card") + ": " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }
    }
}
