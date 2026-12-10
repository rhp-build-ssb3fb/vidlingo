using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VidLingo
{
    /// <summary>
    /// Syllable split for words the dictionary data has no hyphenation for. Same rules as the
    /// dictionary app: a single consonant between vowels starts the next syllable, two consonants
    /// split unless they form a legal English onset, and no syllable is left without a vowel.
    /// </summary>
    public static class Syll
    {
        public static List<string> Split(string w)
        {
            var parts = new List<string>();
            if (string.IsNullOrEmpty(w) || w.Length < 4) { parts.Add(w ?? ""); return parts; }
            var s = w.ToLowerInvariant();
            foreach (var c in s) if (c < 'a' || c > 'z') { parts.Add(w); return parts; }
            bool vowel(char c) => c == 'a' || c == 'e' || c == 'i' || c == 'o' || c == 'u';
            var vi = new List<int>();
            for (int i = 0; i < s.Length; i++) if (vowel(s[i]) || (s[i] == 'y' && i > 0 && !vowel(s[i - 1]))) vi.Add(i);
            if (vi.Count < 2) { parts.Add(w); return parts; }
            var onsets = new HashSet<string> { "bl","br","cl","cr","dr","fl","fr","gl","gr","pl","pr","tr","tw",
                "sc","sh","sk","sl","sm","sn","sp","st","sw","th","ch","ph","wh","wr","kn","gn","ps",
                "str","spr","scr","spl","thr","shr","squ","sch" };
            var cuts = new List<int>();
            for (int k = 0; k + 1 < vi.Count; k++)
            {
                int a = vi[k], b = vi[k + 1], c = b - a - 1, cut;
                if (c <= 0) cut = a + 1;
                else if (c == 1) cut = b - 1;
                else
                {
                    cut = a + 2;
                    var two = s.Substring(b - 2, 2);
                    if (c == 2 && onsets.Contains(two)) cut = a + 1;
                    else if (c >= 3)
                    {
                        var tri = s.Substring(b - 3, 3);
                        if (onsets.Contains(tri)) cut = b - 3;
                        else if (onsets.Contains(two)) cut = b - 2;
                    }
                }
                if (cut <= 0 || cut >= s.Length) continue;
                if (!cuts.Contains(cut)) cuts.Add(cut);
            }
            cuts.Sort();
            int last = 0;
            foreach (var cut in cuts) { if (cut - last < 2) continue; parts.Add(w.Substring(last, cut - last)); last = cut; }
            parts.Add(w.Substring(last));
            return parts;
        }

        // The headword with light dots between syllables, from the data when it has them.
        public static string WithDots(string head, List<string> dataParts)
        {
            var parts = (dataParts != null && dataParts.Count > 1) ? dataParts : Split(head);
            if (parts == null || parts.Count < 2) return head;
            if (!string.Equals(string.Concat(parts), head, StringComparison.OrdinalIgnoreCase)) return head;
            return string.Join("\u00B7", parts);
        }
    }

    public static class AppPaths
    {
        public static string BaseDir => AppContext.BaseDirectory;
        public static string DataDir
        {
            get
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VidLingo");
                Directory.CreateDirectory(d);
                return d;
            }
        }
        public static string CacheDir
        {
            get
            {
                var d = Path.Combine(DataDir, "cache");
                Directory.CreateDirectory(d);
                return d;
            }
        }
        public static string DictDb { get { var p = Packs.PackFile("dict", "dict.db"); return File.Exists(p) ? p : Path.Combine(BaseDir, "data", "dict.db"); } }
        public static string VocabDb => Path.Combine(DataDir, "vocab.db");
        public static string SettingsFile => Path.Combine(DataDir, "settings.json");
        public static string LogFile => Path.Combine(DataDir, "log.txt");

        public static void Log(string msg)
        {
            try
            {
                var f = new FileInfo(LogFile);
                if (f.Exists && f.Length > 1024 * 1024)
                {
                    var old = LogFile + ".old";
                    try { if (File.Exists(old)) File.Delete(old); File.Move(LogFile, old); } catch { }
                }
                File.AppendAllText(LogFile, DateTime.Now.ToString("s") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }
    }

    public class Settings
    {
        public bool AutoPause { get; set; } = true;
        public bool AutoTranslate { get; set; } = true;
        public double FontSize { get; set; } = 30;
        public double Volume { get; set; } = 80;
        public string LastDir { get; set; } = "";
        public List<string> Recent { get; set; } = new List<string>();
        public Dictionary<string, double> Resume { get; set; } = new Dictionary<string, double>();
        public bool ResumeEnabled { get; set; } = true;
        public bool AutoNext { get; set; } = true;
        public string SubFont { get; set; } = "Segoe UI";
        public bool SubBold { get; set; } = false;
        public int SubBg { get; set; } = 176;
        public double SubBottom { get; set; } = 26;
        public bool ShowAr { get; set; } = true;
        public bool PacksPrompted { get; set; } = false;
        public bool Karaoke { get; set; } = true;
        public bool HoverWand { get; set; } = true;
        public string KaraokeColor { get; set; } = "#7734C759";
        public string PacksDir { get; set; } = "";

        // window geometry, remembered like the dictionary app does
        public int WinX { get; set; } = int.MinValue;
        public int WinY { get; set; } = int.MinValue;
        public int WinW { get; set; } = 0;
        public int WinH { get; set; } = 0;
        public bool WinMax { get; set; } = false;
        public bool SideOpen { get; set; } = true;
        public bool ControlsHidden { get; set; } = false;

        // playback speed per video, so a hard video keeps its slow speed next time
        public Dictionary<string, double> SpeedPerVideo { get; set; } = new Dictionary<string, double>();

        // session counters, reset each day
        public string SessionDay { get; set; } = "";
        public double SessionSeconds { get; set; } = 0;
        public int SessionWords { get; set; } = 0;
        public int SessionReplays { get; set; } = 0;
        public int SessionVideos { get; set; } = 0;

        public string UpdateCheckedDay { get; set; } = "";

        public static Settings Load()
        {
            var p = AppPaths.SettingsFile;
            var s = TryLoad(p);
            if (s == null) s = TryLoad(p + ".bak");
            if (s == null && File.Exists(p))
            {
                // never start with a crash because of a half-written file: keep it and begin fresh
                try { File.Copy(p, p + ".broken", true); } catch { }
                AppPaths.Log("settings.json could not be read; started with defaults");
            }
            return s ?? new Settings();
        }
        static Settings TryLoad(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var text = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(text)) return null;
                return JsonSerializer.Deserialize<Settings>(text);
            }
            catch { return null; }
        }
        /// <summary>Writes to a temp file first, keeps the previous file as .bak, then swaps it in.</summary>
        public void Save()
        {
            var p = AppPaths.SettingsFile;
            var tmp = p + ".tmp";
            try
            {
                File.WriteAllText(tmp, JsonSerializer.Serialize(this));
                if (File.Exists(p)) { try { File.Copy(p, p + ".bak", true); } catch { } }
                try { File.Replace(tmp, p, null); }
                catch { File.Copy(tmp, p, true); try { File.Delete(tmp); } catch { } }
            }
            catch (Exception ex) { AppPaths.Log("save settings: " + ex.Message); try { File.Delete(tmp); } catch { } }
        }
    }

    public class Cue
    {
        public double Start;
        public double End;
        public string Text = "";
    }

    public enum SubKind { None, Embedded, OcrEmbedded, External, AutoTranslate }

    public class StreamInfo
    {
        public int Index;
        public string Codec = "";
        public string Lang = "";
        public string Title = "";
        public int Width;
        public int Height;
        public bool Forced;
        public bool IsImage;
    }

    public class SubChoice
    {
        public SubKind Kind;
        public StreamInfo Stream;
        public string Path = "";
        public string Lang = "";      // "en", "ar" or ""
        public string Label = "";
        public List<Cue> Cues;        // loaded cues (null until loaded)
        public override string ToString() { return Label; }
    }

    public class PosBlock
    {
        public string Pos = "";
        public List<string> Glosses = new();
        public List<string> Examples = new();
        public List<string> Syn = new();
        public List<string> Ant = new();
        public List<string> Ar = new();
        public List<string> Forms = new();
    }

    public class DictResult
    {
        public string Query = "";
        public string Lemma = "";
        public string Ipa = "";
        public string AudioUrl = "";
        // Syllables from the dictionary data (Wiktionary hyphenation); empty when there are none.
        public List<string> Syllables = new();
        public bool Found;
        public List<PosBlock> Blocks = new();
        public List<string[]> Pairs = new();   // [en, ar] Tatoeba pairs

        public string ArabicSummary(int max = 4)
        {
            var l = new List<string>();
            foreach (var b in Blocks)
                foreach (var a in b.Ar)
                    if (!l.Contains(a)) l.Add(a);
            return string.Join("، ", l.Take(max));
        }
        /// <summary>The first Arabic for one part of speech, so a sentence gets the sense it uses.</summary>
        public string ArabicFor(string pos)
        {
            if (string.IsNullOrEmpty(pos)) return "";
            foreach (var b in Blocks)
            {
                if (!PosMatches(b.Pos, pos) || b.Ar.Count == 0) continue;
                // The dictionary's first sense is the base form, and that is what the card shows.
                // There used to be a guess here that preferred any Arabic starting with يـ or تـ as
                // an imperfect; it fired on perfect verbs whose root starts with those letters
                // (يبس came out for "dries"), so it is gone. An imperfect is never invented.
                return b.Ar[0];
            }
            return "";
        }

        public static bool PosMatches(string dictPos, string wanted)
        {
            var p = (dictPos ?? "").Trim().ToLowerInvariant();
            if (p.Length == 0) return false;
            var w = (wanted ?? "").Trim().ToLowerInvariant();
            if (w.Length == 0) return false;
            if (p == w) return true;
            if (w == "verb") return p.StartsWith("v") || p.Contains("verb");
            if (w == "noun") return p.StartsWith("n") || p.Contains("noun");
            if (w == "adj") return p.StartsWith("a") || p.StartsWith("j") || p.Contains("adj");
            if (w == "adv") return p.StartsWith("r") || p.Contains("adv");
            return false;
        }

        public string FirstGloss()
        {
            foreach (var b in Blocks) if (b.Glosses.Count > 0) return b.Glosses[0];
            return "";
        }
        public string PrimaryPos() { return Blocks.Count > 0 ? Blocks[0].Pos : ""; }
        public List<string> AllForms()
        {
            var l = new List<string>();
            foreach (var b in Blocks) foreach (var f in b.Forms) if (!l.Contains(f)) l.Add(f);
            return l;
        }
    }

    public class VocabItem
    {
        public long Id;
        public string Word = "";       // lemma, lowercase
        public string Surface = "";    // form seen in the video
        public string Pos = "";
        public string Ipa = "";
        public string Ar = "";
        public string Definition = "";
        public string ExampleEn = "";
        public string ExampleAr = "";
        public string Source = "";
        public double VideoTime;
        public string Added = "";
        public double Interval;        // days
        public double Ease = 2.5;
        public string Due = "";        // yyyy-MM-dd HH:mm
        public int Reps;
        public int Lapses;
    }

    public static class Util
    {
        static readonly Regex Tags = new Regex(@"<[^>]+>|\{\\[^}]*\}", RegexOptions.Compiled);
        static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);
        public static readonly Regex ArabicTashkeel = new Regex("[\u064B-\u065F\u0670\u06D6-\u06ED\u0640]", RegexOptions.Compiled);

        public static string CleanSubText(string s)
        {
            s = Tags.Replace(s ?? "", "");
            s = s.Replace("\\N", " ").Replace("\\n", " ").Replace("&nbsp;", " ").Replace("♪", "").Replace("&amp;", "&");
            s = Spaces.Replace(s, " ").Trim();
            return s;
        }

        public static double ArabicRatio(IEnumerable<Cue> cues)
        {
            int ar = 0, lat = 0, n = 0;
            foreach (var c in cues)
            {
                foreach (var ch in c.Text)
                {
                    if (ch >= 0x0600 && ch <= 0x06FF) ar++;
                    else if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')) lat++;
                }
                if (++n > 200) break;
            }
            return ar + lat == 0 ? 0 : (double)ar / (ar + lat);
        }

        public static string FmtTime(double sec)
        {
            if (sec < 0) sec = 0;
            var t = TimeSpan.FromSeconds(sec);
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
        }

        public static string ShortHash(string s)
        {
            using var sha = System.Security.Cryptography.SHA1.Create();
            var h = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
            return BitConverter.ToString(h, 0, 6).Replace("-", "").ToLowerInvariant();
        }
    }
}
