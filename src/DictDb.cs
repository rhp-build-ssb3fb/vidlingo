using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace VidLingo
{
    // Offline English-Arabic dictionary (dict.db built from Wiktionary, WordNet and Tatoeba).
    public class DictDb
    {
        SqliteConnection _c;
        readonly object _lock = new object();
        readonly Dictionary<string, string> _lemmaCache = new();
        public bool Available { get; private set; }

        readonly List<SqliteConnection> _extra = new List<SqliteConnection>();
        public List<string> ExtraPaths { get; } = new List<string>();
        string _primaryPath;

        public DictDb(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    _primaryPath = path;
                    _c = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
                    _c.Open();
                    Available = true;
                }
            }
            catch (Exception ex) { AppPaths.Log("dict open: " + ex.Message); Available = false; }
            OpenSharedPacks();
        }

        // Dictionaries installed by VidLingo Dictionary or HoverDict live in the shared packs folder.
        // They use the same dict.db layout, so they are opened read-only and used when the main one misses.
        void OpenSharedPacks()
        {
            try
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VidLingoDictionaries", "packs");
                if (!Directory.Exists(root)) return;
                foreach (var d in Directory.GetDirectories(root))
                {
                    var p = Path.Combine(d, "dict.db");
                    if (!File.Exists(p)) continue;
                    if (!string.IsNullOrEmpty(_primaryPath) && string.Equals(p, _primaryPath, StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        var c = new SqliteConnection("Data Source=" + p + ";Mode=ReadOnly");
                        c.Open();
                        _extra.Add(c);
                        ExtraPaths.Add(p);
                    }
                    catch (Exception ex) { AppPaths.Log("shared dict open: " + ex.Message); }
                }
                if (_extra.Count > 0) Available = true;
            }
            catch (Exception ex) { AppPaths.Log("shared dict scan: " + ex.Message); }
        }

        IEnumerable<SqliteConnection> Conns()
        {
            if (_c != null) yield return _c;
            foreach (var c in _extra) yield return c;
        }

        public static string Norm(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant().Replace('’', '\'');
            s = s.Trim('\'', '"', '-', '.', ',', '!', '?', ';', ':', '(', ')', '[', ']', '“', '”');
            if (s.EndsWith("'s")) s = s.Substring(0, s.Length - 2);
            else if (s.EndsWith("s'")) s = s.Substring(0, s.Length - 1);
            return s;
        }

        string GetBlob(string w)
        {
            foreach (var c in Conns())
            {
                try
                {
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "SELECT j FROM words WHERE w=$w";
                    cmd.Parameters.AddWithValue("$w", w);
                    var o = cmd.ExecuteScalar() as byte[];
                    if (o == null) continue;
                    using var ms = new MemoryStream(o);
                    ms.ReadByte(); ms.ReadByte();
                    using var z = new DeflateStream(ms, CompressionMode.Decompress);
                    using var sr = new StreamReader(z, Encoding.UTF8);
                    return sr.ReadToEnd();
                }
                catch (Exception ex) { AppPaths.Log("dict blob: " + ex.Message); }
            }
            return null;
        }

        string FormLemma(string f)
        {
            foreach (var c in Conns())
            {
                try
                {
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "SELECT lemma FROM forms WHERE f=$f";
                    cmd.Parameters.AddWithValue("$f", f);
                    var r = cmd.ExecuteScalar() as string;
                    if (r != null) return r;
                }
                catch { }
            }
            return null;
        }

        bool Has(string w)
        {
            foreach (var c in Conns())
            {
                try
                {
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "SELECT 1 FROM words WHERE w=$w";
                    cmd.Parameters.AddWithValue("$w", w);
                    if (cmd.ExecuteScalar() != null) return true;
                }
                catch { }
            }
            return false;
        }

        IEnumerable<string> Candidates(string s)
        {
            yield return s;
            if (s.EndsWith("ies") && s.Length > 4) yield return s.Substring(0, s.Length - 3) + "y";
            if (s.EndsWith("es") && s.Length > 3) yield return s.Substring(0, s.Length - 2);
            if (s.EndsWith("s") && s.Length > 3) yield return s.Substring(0, s.Length - 1);
            if (s.EndsWith("ing") && s.Length > 5)
            {
                var b = s.Substring(0, s.Length - 3);
                yield return b; yield return b + "e";
                if (b.Length > 2 && b[b.Length - 1] == b[b.Length - 2]) yield return b.Substring(0, b.Length - 1);
            }
            if (s.EndsWith("ied") && s.Length > 4) yield return s.Substring(0, s.Length - 3) + "y";
            if (s.EndsWith("ed") && s.Length > 4)
            {
                var b = s.Substring(0, s.Length - 2);
                yield return b; yield return b + "e";
                if (b.Length > 2 && b[b.Length - 1] == b[b.Length - 2]) yield return b.Substring(0, b.Length - 1);
            }
            if (s.EndsWith("ly") && s.Length > 4) yield return s.Substring(0, s.Length - 2);
            if (s.EndsWith("er") && s.Length > 4) yield return s.Substring(0, s.Length - 2);
            if (s.EndsWith("est") && s.Length > 5) yield return s.Substring(0, s.Length - 3);
            if (s.EndsWith("n't")) yield return s.Substring(0, s.Length - 3);
        }

        // Returns the headword (lemma) for a surface form, or the normalised surface if unknown.
        public string Lemma(string surface)
        {
            var s = Norm(surface);
            if (s.Length == 0 || !Available) return s;
            lock (_lock)
            {
                if (_lemmaCache.TryGetValue(s, out var v)) return v;
                string res = s;
                try
                {
                    var fl = FormLemma(s);
                    if (fl != null) res = fl;
                    else if (!Has(s))
                    {
                        foreach (var c in Candidates(s))
                            if (c != s && Has(c)) { res = c; break; }
                    }
                }
                catch (Exception ex) { AppPaths.Log("lemma: " + ex.Message); }
                _lemmaCache[s] = res;
                return res;
            }
        }

        public DictResult Lookup(string surface)
        {
            var r = new DictResult { Query = surface };
            if (!Available) return r;
            lock (_lock)
            {
                try
                {
                    var s = Norm(surface);
                    var lemma = Lemma(s);
                    var json = GetBlob(lemma);
                    if (json == null && lemma != s) json = GetBlob(s);
                    if (json == null) return r;
                    r.Lemma = lemma;
                    Fill(r, json);
                    r.Found = r.Blocks.Count > 0;
                }
                catch (Exception ex) { AppPaths.Log("lookup: " + ex.Message); }
            }
            return r;
        }

        static void Fill(DictResult r, string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("i", out var i)) r.Ipa = i.GetString() ?? "";
            if (root.TryGetProperty("h", out var hy) && hy.ValueKind == JsonValueKind.Array)
                foreach (var part in hy.EnumerateArray())
                {
                    var v = part.GetString();
                    if (!string.IsNullOrEmpty(v)) r.Syllables.Add(v);
                }
            if (root.TryGetProperty("a", out var a)) r.AudioUrl = a.GetString() ?? "";
            if (root.TryGetProperty("p", out var p))
            {
                foreach (var b in p.EnumerateArray())
                {
                    var pb = new PosBlock();
                    if (b.TryGetProperty("t", out var t)) pb.Pos = t.GetString() ?? "";
                    Strs(b, "g", pb.Glosses); Strs(b, "e", pb.Examples); Strs(b, "s", pb.Syn);
                    Strs(b, "n", pb.Ant); Strs(b, "r", pb.Ar); Strs(b, "f", pb.Forms);
                    r.Blocks.Add(pb);
                }
            }
            if (root.TryGetProperty("x", out var x))
                foreach (var pr in x.EnumerateArray())
                    r.Pairs.Add(new[] { pr[0].GetString() ?? "", pr[1].GetString() ?? "" });
        }

        static void Strs(JsonElement e, string name, List<string> into)
        {
            if (e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var s in arr.EnumerateArray()) into.Add(s.GetString() ?? "");
        }

        // English prefix search (for the dictionary tab)
        public List<string> Prefix(string p, int limit = 25)
        {
            var l = new List<string>();
            if (!Available) return l;
            p = Norm(p);
            if (p.Length == 0) return l;
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "SELECT w FROM words WHERE w>=$a AND w<$b ORDER BY length(w), w LIMIT $n";
                cmd.Parameters.AddWithValue("$a", p);
                cmd.Parameters.AddWithValue("$b", p + "\uffff");
                cmd.Parameters.AddWithValue("$n", limit);
                using var rd = cmd.ExecuteReader();
                while (rd.Read()) l.Add(rd.GetString(0));
            }
            return l;
        }

        // Arabic -> English words
        public List<string> FromArabic(string ar, int limit = 30)
        {
            var l = new List<string>();
            if (!Available) return l;
            ar = Util.ArabicTashkeel.Replace(ar ?? "", "").Trim();
            if (ar.Length == 0) return l;
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "SELECT w, a=$a AS ex FROM arrev WHERE a>=$a AND a<$b ORDER BY ex DESC, length(a), length(w) LIMIT $n";
                cmd.Parameters.AddWithValue("$a", ar);
                cmd.Parameters.AddWithValue("$b", ar + "\uffff");
                cmd.Parameters.AddWithValue("$n", limit * 3);
                using var rd = cmd.ExecuteReader();
                while (rd.Read())
                {
                    var w = rd.GetString(0);
                    if (!l.Contains(w)) l.Add(w);
                    if (l.Count >= limit) break;
                }
            }
            return l;
        }

        public static bool IsArabic(string s)
        {
            foreach (var ch in s ?? "") if (ch >= 0x0600 && ch <= 0x06FF) return true;
            return false;
        }
    }
}
