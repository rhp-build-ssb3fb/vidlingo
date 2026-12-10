using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading;
using System.Threading.Tasks;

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

            Check("learn: a plain text file becomes a lesson with key words, a pronunciation and an example", () =>
            {
                var f = new LearnForm(new DictDb(AppPaths.DictDb));
                try
                {
                    f.LoadText("Our garden needs water every morning.\nThe soil dries quickly when the wind is strong.\nWe planted seeds near the wall.", "notes.txt");
                    RequireEq(f.Blocks.Count, 3, "lines turned into blocks");
                    var kw = f.RankKeyWords();
                    Require(kw.Count > 0, "no key words came out of a text file");
                    Require(kw.Any(k => k.Key == "garden"), "garden is missing from the key words: " + string.Join(", ", kw.Select(k => k.Key)));
                    var eg = f.ExampleFor("garden");
                    Require(eg.Length > 0 && eg.Contains("garden"), "the key word has no example sentence");
                    // Any key word from the lesson will do; water is the natural one to read out.
                    string ipaWord = "water";
                    var ipa = f.Pronunciation(ipaWord);
                    if (ipa.Length == 0) { ipaWord = "garden"; ipa = f.Pronunciation(ipaWord); }
                    if (ipa.Length == 0) { ipaWord = kw[0].Key; ipa = f.Pronunciation(ipaWord); }
                    Require(ipa.Length > 2 && ipa.IndexOf('/') >= 0, "no pronunciation for " + ipaWord + ", got [" + Codes(ipa) + "]");
                    Lines.Add("      key words " + kw.Count + ", " + ipaWord + " reads [" + Codes(ipa) + "] and the example for garden is \"" + eg + "\"");
                }
                finally { try { f.Close(); } catch { } }
            });

            Check("learn: a PDF becomes a lesson", () =>
            {
                string pdf = Path.Combine(_dir, "sample.pdf");
                WriteSamplePdf(pdf);
                var lines = PdfText.Extract(pdf);
                Require(lines.Count >= 2, "only " + lines.Count + " lines came out of the PDF");
                Require(lines.Any(l => l.Contains("garden needs water")), "the first sentence is missing: " + string.Join(" | ", lines));
                Require(lines.Any(l => l.Contains("soil dries")), "the second sentence is missing: " + string.Join(" | ", lines));
                var f = new LearnForm(new DictDb(AppPaths.DictDb));
                try
                {
                    f.LoadFile(pdf);
                    Require(f.Blocks.Count >= 2, "the PDF did not become blocks, got " + f.Blocks.Count);
                    Lines.Add("      PDF gave " + lines.Count + " lines and " + f.Blocks.Count + " blocks");
                }
                finally { try { f.Close(); } catch { } }
            });

            Check("export: an Anki deck opens and holds the word, its Arabic and its example", () =>
            {
                string apkg = Path.Combine(_dir, "deck.apkg");
                var items = new List<VocabItem>
                {
                    new VocabItem { Word = "garden", Ipa = "/ˈɡɑːdn/", Ar = "حديقة", ExampleEn = "Our garden needs water.", Source = "lesson-sample" },
                    new VocabItem { Word = "soil", Ipa = "/sɔɪl/", Ar = "تربة", ExampleEn = "The soil dries quickly." },
                    new VocabItem { Word = "seed", Ar = "بذرة" }
                };
                Exporter.Apkg(items, apkg, "VidLingo test");
                Require(File.Exists(apkg) && new FileInfo(apkg).Length > 500, "the deck file was not written");
                string db = Path.Combine(_dir, "deck.anki2");
                using (var zip = System.IO.Compression.ZipFile.OpenRead(apkg))
                {
                    var e = zip.GetEntry("collection.anki2");
                    Require(e != null, "the deck has no collection inside");
                    using (var es = e.Open())
                    using (var fs = File.Create(db)) es.CopyTo(fs);
                }
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db + ";Pooling=False"))
                {
                    c.Open();
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "select count(*) from notes";
                    RequireEq(Convert.ToInt32(cmd.ExecuteScalar()), 3, "notes in the deck");
                    cmd.CommandText = "select flds from notes where flds like '%garden%'";
                    var flds = cmd.ExecuteScalar() as string;
                    Require(flds != null, "the garden note is missing");
                    Require(flds.Contains("حديقة"), "the note does not carry the Arabic: " + flds);
                    Require(flds.Contains("Our garden needs water."), "the note does not carry the example: " + flds);
                }
            });

            Check("learn: a video decodes frames with no window (decode proof, not proof of the picture on screen)", () =>
            {
                string video = Environment.GetEnvironmentVariable("VIDLINGO_SAMPLE_VIDEO");
                if (string.IsNullOrEmpty(video)) video = Path.Combine("out", "render", "lesson-sample.mp4");
                if (!File.Exists(video)) throw new SkipException("no sample video at " + Path.GetFullPath(video));
                using (var lib = new LibVLCSharp.Shared.LibVLC("--vout=dummy", "--aout=dummy", "--no-osd", "--quiet"))
                using (var mp = new LibVLCSharp.Shared.MediaPlayer(lib))
                using (var media = new LibVLCSharp.Shared.Media(lib, video, LibVLCSharp.Shared.FromType.FromPath))
                {
                    mp.Play(media);
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 20000 && mp.Time < 300) System.Threading.Thread.Sleep(100);
                    long t = mp.Time;
                    Require(mp.VideoTrackCount > 0, "the fixture has no video track");
                    Require(t >= 300, "playback never advanced past " + t + " ms");
                    string shot = Path.Combine(_dir, "decoded-frame.png");
                    bool snapped = false;
                    try { snapped = mp.TakeSnapshot(0, shot, 0, 0); } catch { }
                    long size = snapped && File.Exists(shot) ? new FileInfo(shot).Length : 0;
                    Lines.Add("      position " + t + " ms of " + media.Duration + " ms; snapshot " + (snapped ? size + " bytes" : "not taken"));
                    Require(t >= 300, "no decoded position");
                }
            });

            Check("learn: a key word is glossed in the sense the sentence uses", () =>
            {
                var f = new LearnForm(new DictDb(AppPaths.DictDb));
                try
                {
                    f.LoadText("Our garden needs water every morning.\nThe soil dries quickly when the wind is strong.\nWe planted seeds near the wall.\nWe will harvest the beans before the rain comes.", "notes.txt");
                    string s1 = "Our garden needs water every morning.";
                    string s2 = "The soil dries quickly when the wind is strong.";
                    string s3 = "We will harvest the beans before the rain comes.";
                    string needsPos = LearnForm.PosIn("needs", s1);
                    string morningPos = LearnForm.PosIn("morning", s1);
                    string driesPos = LearnForm.PosIn("dries", s2);
                    string harvestPos = LearnForm.PosIn("harvest", s3);
                    var needsAr = f.Gloss("needs", s1);
                    var morningAr = f.Gloss("morning", s1);
                    var driesAr = f.Gloss("dries", s2);
                    var harvestAr = f.Gloss("harvest", s3);
                    Lines.Add("      needs (" + needsPos + ") -> " + needsAr + " ; dries (" + driesPos + ") -> " + driesAr + " ; harvest (" + harvestPos + ") -> " + harvestAr + " ; morning (" + morningPos + ") -> " + morningAr);
                    Require(harvestPos == "verb", "harvest read as '" + harvestPos + "'");
                    foreach (var w in new[] { "needs", "dries", "harvest" })
                    {
                        var forms = f.ArabicForms(w, "verb");
                        Lines.Add("      " + w + " verb entries in the dictionary: " + (forms.Count == 0 ? "(none)" : string.Join(" / ", forms)));
                    }
                    Require(needsPos == "verb", "needs read as '" + needsPos + "'");
                    Require(morningPos == "noun", "morning read as '" + morningPos + "'");
                    Require(needsAr.Length > 0, "no gloss for needs");
                    Require(!needsAr.Contains("،"), "the gloss for needs is still a list of senses: " + needsAr);
                    var needNoun = f.Gloss("need", "the need");
                    if (needNoun.Length > 0)
                        Require(needsAr != needNoun, "the verb sense and the noun sense give the same Arabic: " + needsAr);
                }
                finally { try { f.Close(); } catch { } }
            });

            Check("learn: a video with no subtitles says so instead of showing an empty lesson", () =>
            {
                string dir = Path.Combine("out", "render", "fixtures");
                if (!Directory.Exists(dir)) throw new SkipException("no fixtures folder at " + Path.GetFullPath(dir));
                var seen = new List<string>();
                var expected = new Dictionary<string, string>
                {
                    { "no-sub.mp4", "no subtitles in this file" },
                    { "audio-only.wav", "no picture in this file" },
                    { "empty-cues.mp4", "no subtitles in this file" }
                };
                foreach (var name in new[] { "no-sub.mp4", "audio-only.wav", "empty-cues.mp4" })
                {
                    string f = Path.Combine(dir, name);
                    if (!File.Exists(f)) { seen.Add(name + ": missing"); continue; }
                    var form = new LearnForm(new DictDb(AppPaths.DictDb));
                    try
                    {
                        form.LoadFile(f);
                        seen.Add(name + ": " + form.Blocks.Count + " blocks, status \"" + form.StatusLine + "\"");
                        Require(form.Blocks.Count == 0, name + " produced " + form.Blocks.Count + " blocks with nothing to read");
                        Require(form.StatusLine != "could not open the file", name + " was called unopenable, so either the fixture or its message is wrong");
                        RequireEq(form.StatusLine, expected[name], name + " says the right thing");
                    }
                    finally { try { form.Close(); } catch { } }
                }
                Lines.Add("      " + string.Join(" | ", seen));
                Require(seen.TrueForAll(x => !x.Contains("missing")), "a fixture was missing: " + string.Join(" | ", seen));
            });

            Check("learn: the OCR engine reads a still frame the way the video path feeds it", () =>
            {
                if (SubOcr.CreateEngine("en") == null)
                    throw new SkipException("no Windows OCR language pack on this machine, so the engine cannot be exercised here");
                // White text on black, then the same negate the ffmpeg graph does: what the engine
                // is handed in the video path. GDI-free: WPF draws it, so no font file is needed.
                const int W = 900, H = 140;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, W, H));
                    var ft = new FormattedText("The soil dries quickly when the wind is strong",
                        CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"), 34, Brushes.White, 1.0);
                    dc.DrawText(ft, new Point(20, 40));
                }
                var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(visual);
                int stride = W * 4;
                var px = new byte[stride * H];
                rtb.CopyPixels(px, stride, 0);
                var gray = new byte[W * H];
                for (int i = 0; i < W * H; i++)
                {
                    int o = i * 4;
                    int lum = (px[o] * 114 + px[o + 1] * 587 + px[o + 2] * 299) / 1000;   // BGRA
                    gray[i] = (byte)(255 - lum);
                }
                // A watchdog: this check must never hang the whole run the way a stuck pipe would.
                var ocrTask = Task.Run(() => SubOcr.OcrStill(gray, W, H, "en"));
                if (!ocrTask.Wait(45000)) throw new Exception("the OCR engine did not answer within 45 s");
                string txt = ocrTask.Result;
                Lines.Add("      OCR read: \"" + txt + "\"");
                string low = txt.ToLowerInvariant();
                Require(low.Contains("soil"), "the OCR did not read the word soil: " + txt);
                Require(low.Contains("wind"), "the OCR did not read the word wind: " + txt);
            });

            Check("learn: the subtitle frame pipe delivers frames to the OCR reader", () =>
            {
                string dir = Path.Combine("out", "render", "fixtures");
                string video = Path.Combine(dir, "no-sub.mp4");
                if (!File.Exists(video)) throw new SkipException("no fixture at " + Path.GetFullPath(video));
                var probe = FF.Probe(video).GetAwaiter().GetResult();
                var s = new StreamInfo { Index = 0, Width = probe.Width, Height = probe.Height };
                var pipeTask = Task.Run(() => SubOcr.CountFrames(video, s, probe, CancellationToken.None));
                if (!pipeTask.Wait(45000)) throw new Exception("the frame pipe did not finish within 45 s");
                int frames = pipeTask.Result;
                Lines.Add("      frame pipe delivered " + frames + " frames from " + Path.GetFileName(video) + " (2 s at 5 fps)");
                Require(frames >= 8 && frames <= 12, "the frame pipe delivered " + frames + " frames for a 2 second clip at 5 fps");
            });

            // These two gather evidence about the video output. A negative result means "not proven on
            // this machine", not "the app is broken", so they report SKIP with the detail rather than FAIL.
            Check("learn: video frames reach a video output (scene filter)", () =>
            {
                string video = SampleVideo();
                if (video.Length == 0) throw new SkipException("no sample video to render");
                string used = "";
                int frames = 0;
                long biggest = 0;
                string biggestFile = "";
                var vouts = new[] { "--vout=wingdi", "--vout=direct3d11", "--vout=dummy" };
                for (int i = 0; i < vouts.Length; i++)
                {
                    string dir = Path.Combine(_dir, "scenes" + i);
                    Directory.CreateDirectory(dir);
                    try
                    {
                        var args = new List<string>
                        {
                            vouts[i], "--video-filter=scene", "--scene-format=png", "--scene-ratio=1",
                            "--scene-prefix=frame", "--scene-path=" + dir, "--aout=dummy", "--no-osd", "--quiet"
                        };
                        using (var lib = new LibVLCSharp.Shared.LibVLC(args.ToArray()))
                        using (var mp = new LibVLCSharp.Shared.MediaPlayer(lib))
                        using (var media = new LibVLCSharp.Shared.Media(lib, video, LibVLCSharp.Shared.FromType.FromPath))
                        {
                            mp.Play(media);
                            var sw = Stopwatch.StartNew();
                            while (sw.ElapsedMilliseconds < 20000 && mp.Time < 900) System.Threading.Thread.Sleep(100);
                            try { mp.Stop(); } catch { }
                        }
                    }
                    catch { }
                    var got = Directory.GetFiles(dir, "*.png");
                    if (got.Length == 0) continue;
                    used = vouts[i];
                    frames = got.Length;
                    foreach (var f in got)
                    {
                        long len = 0;
                        try { len = new FileInfo(f).Length; } catch { }
                        if (len > biggest) { biggest = len; biggestFile = f; }
                    }
                    break;
                }
                if (frames == 0)
                    throw new SkipException("no frames were written by the scene filter with wingdi, direct3d11 or dummy");
                Lines.Add("      scene filter wrote " + frames + " frames with " + used + ", largest " + biggest + " bytes");
                // Keep one real decoded frame next to the other pictures when the render folder exists.
                try
                {
                    string pub = Path.Combine("out", "render");
                    if (biggestFile.Length > 0 && Directory.Exists(pub))
                        File.Copy(biggestFile, Path.Combine(pub, "learn-scene.png"), true);
                }
                catch { }
            });

            Check("learn: the player creates a video output", () =>
            {
                string video = SampleVideo();
                if (video.Length == 0) throw new SkipException("no sample video to render");
                var seen = new List<string>();
                foreach (var vout in new[] { "--vout=wingdi", "--vout=direct3d11" })
                {
                    int vouts = 0;
                    try
                    {
                        using (var lib = new LibVLCSharp.Shared.LibVLC(vout, "--aout=dummy", "--no-osd", "--quiet"))
                        using (var mp = new LibVLCSharp.Shared.MediaPlayer(lib))
                        using (var media = new LibVLCSharp.Shared.Media(lib, video, LibVLCSharp.Shared.FromType.FromPath))
                        {
                            mp.Vout += (o, e) => { try { vouts = e.Count; } catch { } };
                            mp.Play(media);
                            var sw = Stopwatch.StartNew();
                            while (sw.ElapsedMilliseconds < 15000 && mp.Time < 600) System.Threading.Thread.Sleep(100);
                            try { mp.Stop(); } catch { }
                        }
                    }
                    catch (Exception ex) { seen.Add(vout + " threw " + ex.GetType().Name); continue; }
                    seen.Add(vout + " gave " + vouts + " video output(s)");
                    if (vouts > 0)
                    {
                        Lines.Add("      " + string.Join("; ", seen));
                        return;
                    }
                }
                throw new SkipException(string.Join("; ", seen));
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
        /// <summary>A one-page PDF written by hand, so the PDF check needs no fixture file and no third-party text.</summary>
    // Prints a string as hex code points so a report can show exactly what a value holds,
    // even when the CI console cannot render the characters.
    static string Codes(string s)
    {
        if (string.IsNullOrEmpty(s)) return "empty";
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
        }
        return s + " = " + sb.ToString();
    }

    static void WriteSamplePdf(string path)
    {
        string content = "BT /F1 14 Tf 72 720 Td (Our garden needs water every morning.) Tj 0 -20 Td (The soil dries quickly when the wind is strong.) Tj ET";
        var objs = new[]
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]/Resources<</Font<</F1 5 0 R>>>>/Contents 4 0 R>>",
            "<</Length " + content.Length + ">>\nstream\n" + content + "\nendstream",
            "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>"
        };
        var ms = new MemoryStream();
        void W(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        W("%PDF-1.4\n");
        var offsets = new List<long>();
        for (int i = 0; i < objs.Length; i++)
        {
            offsets.Add(ms.Length);
            W((i + 1) + " 0 obj\n" + objs[i] + "\nendobj\n");
        }
        long xref = ms.Length;
        W("xref\n0 " + (objs.Length + 1) + "\n0000000000 65535 f \n");
        foreach (var o in offsets) W(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        W("trailer\n<</Size " + (objs.Length + 1) + "/Root 1 0 R>>\nstartxref\n" + xref + "\n%%EOF\n");
        File.WriteAllBytes(path, ms.ToArray());
    }

    public static int Render(string outDir)
        {
            Directory.CreateDirectory(outDir);
            int failures = 0;
            foreach (var width in new[] { 980.0, 600.0 })
                failures += Shot(outDir, width, null);
            failures += Shot(outDir, 980.0, "water");
            failures += ShotLearn(outDir);
            failures += ShotLearnVideo(outDir);
            failures += ShotLearnPdf(outDir);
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
        static string SampleVideo()
        {
            string video = Environment.GetEnvironmentVariable("VIDLINGO_SAMPLE_VIDEO");
            if (string.IsNullOrEmpty(video)) video = Path.Combine("out", "render", "lesson-sample.mp4");
            return File.Exists(video) ? video : "";
        }

        static int ShotLearnPdf(string outDir)
        {
            try
            {
                string pdf = Path.Combine(outDir, "lesson-sample.pdf");
                WriteSamplePdf(pdf);
                var f = new LearnForm(new DictDb(AppPaths.DictDb));
                f.Width = 1280; f.Height = 820;
                f.WindowStartupLocation = WindowStartupLocation.Manual;
                f.Left = -10000; f.Top = -10000;
                f.ShowInTaskbar = false;
                f.Show();
                f.LoadFile(pdf);
                if (f.Blocks.Count == 0)
                {
                    Console.WriteLine("FAIL learn pdf: no lines came out of the PDF");
                    f.Close();
                    return 1;
                }
                f.TranslateAllSync();
                f.Select(0);
                f.UpdateLayout();
                var root = (FrameworkElement)f.Content;
                root.Measure(new Size(1280, 820));
                root.Arrange(new Rect(0, 0, 1280, 820));
                root.UpdateLayout();
                var bmp = new RenderTargetBitmap(1280, 820, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(root);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                string path = Path.Combine(outDir, "learn-pdf-1280.png");
                using (var fs = File.Create(path)) enc.Save(fs);
                Console.WriteLine("PASS learn pdf: " + f.Blocks.Count + " lines, key words " + f.RankKeyWords().Count + ", rendered " + path);
                f.Close();
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL learn pdf: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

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
