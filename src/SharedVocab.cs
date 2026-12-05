using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VidLingo
{
    public class SharedWord
    {
        public string Word = "";
        public string Lang = "en";
        public string State = "";
        public bool Saved;
        public long Added;
        public long Updated;
        public string Ar = "", Ipa = "", Pos = "", Definition = "", Source = "";
        public double VideoTime;
        public string Due = "";
        public double Interval, Ease = 2.5;
        public int Reps, Lapses;
    }

    /// <summary>
    /// Saved words and word states shared by VidLingo, VidLingo Dictionary and HoverDict.
    /// File: %APPDATA%\VidLingoDictionaries\shared-vocab.json, "format": 1.
    /// Last write wins per word by "updated" (epoch milliseconds, UTC); fields an app does not
    /// use are carried through untouched. Writes go to a .tmp file and replace the old one.
    /// </summary>
    public static class SharedVocab
    {
        public const string Known = "known";
        public const string ToLearn = "tolearn";
        public const string DontLearn = "dontlearn";
        public const string Special = "special";
        public const string None = "";

        static string AppData { get { return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } }
        public static string Dir { get { return Path.Combine(AppData, "VidLingoDictionaries"); } }
        public static string FilePath { get { return Path.Combine(Dir, "shared-vocab.json"); } }
        static string LegacyPath { get { return Path.Combine(AppData, "VidLingo", "shared-vocab.json"); } }

        public static string Key(string word, string lang)
        {
            return (string.IsNullOrEmpty(lang) ? "en" : lang).ToLowerInvariant() + "|" + (word ?? "").Trim().ToLowerInvariant();
        }

        public static long NowMs() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }

        static string S(JsonElement e, string name)
        {
            JsonElement v;
            if (!e.TryGetProperty(name, out v)) return "";
            return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : v.ToString();
        }

        static long L(JsonElement e, string name)
        {
            JsonElement v;
            if (!e.TryGetProperty(name, out v)) return 0;
            if (v.ValueKind == JsonValueKind.Number) { long r; return v.TryGetInt64(out r) ? r : (long)v.GetDouble(); }
            if (v.ValueKind == JsonValueKind.String) { long r; return long.TryParse(v.GetString(), out r) ? r : 0; }
            return 0;
        }

        static double D(JsonElement e, string name, double dflt)
        {
            JsonElement v;
            if (!e.TryGetProperty(name, out v)) return dflt;
            if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
            if (v.ValueKind == JsonValueKind.String) { double r; return double.TryParse(v.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out r) ? r : dflt; }
            return dflt;
        }

        static bool B(JsonElement e, string name)
        {
            JsonElement v;
            if (!e.TryGetProperty(name, out v)) return false;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            if (v.ValueKind == JsonValueKind.String) { bool r; return bool.TryParse(v.GetString(), out r) && r; }
            return false;
        }

        public static Dictionary<string, SharedWord> Load()
        {
            var d = new Dictionary<string, SharedWord>(StringComparer.OrdinalIgnoreCase);
            string p = File.Exists(FilePath) ? FilePath : (File.Exists(LegacyPath) ? LegacyPath : null);
            if (p == null) return d;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(p));
                JsonElement arr;
                if (!doc.RootElement.TryGetProperty("words", out arr) || arr.ValueKind != JsonValueKind.Array) return d;
                foreach (var e in arr.EnumerateArray())
                {
                    var w = new SharedWord
                    {
                        Word = S(e, "word"), Lang = S(e, "lang"), State = S(e, "state"), Saved = B(e, "saved"),
                        Added = L(e, "added"), Updated = L(e, "updated"),
                        Ar = S(e, "ar"), Ipa = S(e, "ipa"), Pos = S(e, "pos"), Definition = S(e, "definition"),
                        Source = S(e, "source"), VideoTime = D(e, "video_time", 0), Due = S(e, "due"),
                        Interval = D(e, "interval", 0), Ease = D(e, "ease", 2.5),
                        Reps = (int)L(e, "reps"), Lapses = (int)L(e, "lapses")
                    };
                    if (w.Lang.Length == 0) w.Lang = "en";
                    if (w.Word.Trim().Length > 0) d[Key(w.Word, w.Lang)] = w;
                }
            }
            catch (Exception ex) { AppPaths.Log("shared-vocab read: " + ex.Message); }
            return d;
        }

        public static void Save(Dictionary<string, SharedWord> words)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var arr = new JsonArray();
                foreach (var w in words.Values.OrderBy(x => x.Word, StringComparer.OrdinalIgnoreCase))
                {
                    arr.Add(new JsonObject
                    {
                        ["word"] = w.Word,
                        ["lang"] = string.IsNullOrEmpty(w.Lang) ? "en" : w.Lang,
                        ["state"] = w.State ?? "",
                        ["saved"] = w.Saved,
                        ["added"] = w.Added,
                        ["updated"] = w.Updated,
                        ["ar"] = w.Ar ?? "",
                        ["ipa"] = w.Ipa ?? "",
                        ["pos"] = w.Pos ?? "",
                        ["definition"] = w.Definition ?? "",
                        ["source"] = w.Source ?? "",
                        ["video_time"] = w.VideoTime,
                        ["due"] = w.Due ?? "",
                        ["interval"] = w.Interval,
                        ["ease"] = w.Ease,
                        ["reps"] = w.Reps,
                        ["lapses"] = w.Lapses
                    });
                }
                var root = new JsonObject { ["format"] = 1, ["words"] = arr };
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new System.Text.UTF8Encoding(false));
                if (File.Exists(FilePath))
                {
                    try { File.Replace(tmp, FilePath, null); }
                    catch { File.Delete(FilePath); File.Move(tmp, FilePath); }
                }
                else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { AppPaths.Log("shared-vocab write: " + ex.Message); }
        }

        /// <summary>Merge one change into the shared file and write it back.</summary>
        public static SharedWord Update(string word, string lang, Action<SharedWord> change)
        {
            if (string.IsNullOrWhiteSpace(word)) return null;
            var all = Load();
            string k = Key(word, lang);
            SharedWord w;
            if (!all.TryGetValue(k, out w))
            {
                w = new SharedWord { Word = word.Trim(), Lang = string.IsNullOrEmpty(lang) ? "en" : lang, Added = NowMs() };
                all[k] = w;
            }
            change(w);
            w.Updated = NowMs();
            Save(all);
            return w;
        }

        /// <summary>Imports saved words from HoverDict's own list once, when no shared file exists yet.</summary>
        public static int ImportHoverDict()
        {
            if (File.Exists(FilePath)) return 0;
            string p = Path.Combine(AppData, "HoverDict", "saved.tsv");
            if (!File.Exists(p)) return 0;
            var all = Load();
            int n = 0;
            try
            {
                foreach (var line in File.ReadAllLines(p))
                {
                    var t = line.TrimStart('\uFEFF');
                    if (t.Trim().Length == 0) continue;
                    var parts = t.Split('\t');
                    string word = parts[0].Trim();
                    if (word.Length == 0) continue;
                    long ms = NowMs();
                    if (parts.Length > 2) { DateTime dt; if (DateTime.TryParse(parts[2], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out dt)) ms = new DateTimeOffset(dt.ToUniversalTime()).ToUnixTimeMilliseconds(); }
                    var k = Key(word, "en");
                    if (all.ContainsKey(k)) continue;
                    all[k] = new SharedWord { Word = word, Lang = "en", Saved = true, State = None, Ar = parts.Length > 1 ? parts[1].Trim() : "", Added = ms, Updated = ms };
                    n++;
                }
                if (n > 0) Save(all);
            }
            catch (Exception ex) { AppPaths.Log("hoverdict import: " + ex.Message); }
            return n;
        }
    }
}
