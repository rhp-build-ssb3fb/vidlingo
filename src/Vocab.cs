using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace VidLingo
{
    public class VocabStore
    {
        readonly SqliteConnection _c;
        readonly object _lock = new object();
        public HashSet<string> SavedKeys { get; private set; } = new HashSet<string>();

        public VocabStore()
        {
            _c = new SqliteConnection("Data Source=" + AppPaths.VocabDb);
            _c.Open();
            Exec(@"CREATE TABLE IF NOT EXISTS vocab(
                id INTEGER PRIMARY KEY AUTOINCREMENT, word TEXT UNIQUE, surface TEXT, pos TEXT, ipa TEXT, ar TEXT,
                definition TEXT, example_en TEXT, example_ar TEXT, source TEXT, video_time REAL, added TEXT,
                interval REAL, ease REAL, due TEXT, reps INTEGER, lapses INTEGER)");
            Exec(@"CREATE TABLE IF NOT EXISTS wordstate(
                word TEXT PRIMARY KEY, state TEXT, added TEXT)");
            RefreshKeys();
            LoadStates();
            try
            {
                int imported = SharedVocab.ImportHoverDict();
                if (imported > 0) AppPaths.Log("imported " + imported + " HoverDict saved words into the shared file");
            }
            catch { }
            MergeSharedStates();
        }

        void Exec(string sql)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        static string Now() { return DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); }

        void RefreshKeys()
        {
            var s = new HashSet<string>();
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "SELECT word, surface FROM vocab";
                using var rd = cmd.ExecuteReader();
                while (rd.Read())
                {
                    s.Add(rd.GetString(0));
                    if (!rd.IsDBNull(1) && rd.GetString(1).Length > 0) s.Add(rd.GetString(1).ToLowerInvariant());
                }
            }
            SavedKeys = s;
        }

        readonly Dictionary<string, string> _states = new Dictionary<string, string>();

        /// <summary>Word states keyed by lemma: known, suggested, marked, dontlearn, special.</summary>
        public Dictionary<string, string> States { get { lock (_lock) { return new Dictionary<string, string>(_states); } } }

        void LoadStates()
        {
            var d = new Dictionary<string, string>();
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "SELECT word, state FROM wordstate";
                using var rd = cmd.ExecuteReader();
                while (rd.Read()) if (!rd.IsDBNull(1)) d[rd.GetString(0)] = rd.GetString(1);
            }
            lock (_lock) { _states.Clear(); foreach (var kv in d) _states[kv.Key] = kv.Value; }
        }

        public string StateOf(string word)
        {
            var w = (word ?? "").ToLowerInvariant();
            if (w.Length == 0) return "";
            lock (_lock) { string s; return _states.TryGetValue(w, out s) ? s : ""; }
        }

        public void SetState(string word, string state)
        {
            var w = (word ?? "").ToLowerInvariant();
            if (w.Length == 0) return;
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                if (string.IsNullOrEmpty(state))
                {
                    cmd.CommandText = "DELETE FROM wordstate WHERE word=$w";
                    cmd.Parameters.AddWithValue("$w", w);
                    cmd.ExecuteNonQuery();
                    _states.Remove(w);
                }
                else
                {
                    cmd.CommandText = "INSERT OR REPLACE INTO wordstate(word,state,added) VALUES($w,$s,$a)";
                    cmd.Parameters.AddWithValue("$w", w);
                    cmd.Parameters.AddWithValue("$s", state);
                    cmd.Parameters.AddWithValue("$a", Now());
                    cmd.ExecuteNonQuery();
                    _states[w] = state;
                }
            }
            try { SharedVocab.Update(w, "en", x => { x.State = WordState.ToShared(state); }); } catch { }
        }

        /// <summary>Pulls the states other apps wrote into the shared file, and publishes our own.</summary>
        void MergeSharedStates()
        {
            try
            {
                var shared = SharedVocab.Load();
                if (shared.Count == 0) return;
                bool changed = false;
                lock (_lock)
                {
                    foreach (var kv in shared)
                    {
                        string st = WordState.FromShared(kv.Value.State);
                        string w = kv.Value.Word.ToLowerInvariant();
                        string cur;
                        _states.TryGetValue(w, out cur);
                        if (!string.IsNullOrEmpty(st) && st != cur) { _states[w] = st; changed = true; }
                    }
                }
                if (changed) SaveStatesToShared();
            }
            catch (Exception ex) { AppPaths.Log("shared merge: " + ex.Message); }
        }

        void SaveStatesToShared()
        {
            Dictionary<string, string> copy;
            lock (_lock) copy = new Dictionary<string, string>(_states);
            foreach (var kv in copy)
            {
                var st = kv.Value;
                SharedVocab.Update(kv.Key, "en", w => { w.State = WordState.ToShared(st); });
            }
        }

        public bool IsSaved(string lemmaOrSurface)
        {
            return SavedKeys.Contains((lemmaOrSurface ?? "").ToLowerInvariant());
        }

        public void Add(VocabItem v)
        {
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = @"INSERT OR REPLACE INTO vocab(word,surface,pos,ipa,ar,definition,example_en,example_ar,source,video_time,added,interval,ease,due,reps,lapses)
                    VALUES($w,$s,$p,$i,$a,$d,$ee,$ea,$src,$vt,$add,0,2.5,$due,0,0)";
                cmd.Parameters.AddWithValue("$w", v.Word.ToLowerInvariant());
                cmd.Parameters.AddWithValue("$s", v.Surface ?? "");
                cmd.Parameters.AddWithValue("$p", v.Pos ?? "");
                cmd.Parameters.AddWithValue("$i", v.Ipa ?? "");
                cmd.Parameters.AddWithValue("$a", v.Ar ?? "");
                cmd.Parameters.AddWithValue("$d", v.Definition ?? "");
                cmd.Parameters.AddWithValue("$ee", v.ExampleEn ?? "");
                cmd.Parameters.AddWithValue("$ea", v.ExampleAr ?? "");
                cmd.Parameters.AddWithValue("$src", v.Source ?? "");
                cmd.Parameters.AddWithValue("$vt", v.VideoTime);
                cmd.Parameters.AddWithValue("$add", Now());
                cmd.Parameters.AddWithValue("$due", Now());
                cmd.ExecuteNonQuery();
            }
            RefreshKeys();
            try
            {
                SharedVocab.Update(v.Word, "en", x =>
                {
                    x.Saved = true;
                    x.Ar = v.Ar ?? "";
                    x.Ipa = v.Ipa ?? "";
                    x.Pos = v.Pos ?? "";
                    x.Definition = v.Definition ?? "";
                    x.Source = v.Source ?? "";
                    x.VideoTime = v.VideoTime;
                    x.Due = v.Due ?? "";
                    x.Interval = v.Interval;
                    x.Ease = v.Ease;
                    x.Reps = v.Reps;
                    x.Lapses = v.Lapses;
                });
            }
            catch { }
        }

        public void Remove(string word)
        {
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "DELETE FROM vocab WHERE word=$w OR surface=$w";
                cmd.Parameters.AddWithValue("$w", word.ToLowerInvariant());
                cmd.ExecuteNonQuery();
            }
            RefreshKeys();
            try { SharedVocab.Update(word, "en", x => { x.Saved = false; }); } catch { }
        }

        public List<VocabItem> All(string filter = "")
        {
            var l = new List<VocabItem>();
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "SELECT id,word,surface,pos,ipa,ar,definition,example_en,example_ar,source,video_time,added,interval,ease,due,reps,lapses FROM vocab " +
                    (string.IsNullOrWhiteSpace(filter) ? "" : "WHERE word LIKE $f OR ar LIKE $f OR definition LIKE $f ") + "ORDER BY id DESC";
                if (!string.IsNullOrWhiteSpace(filter)) cmd.Parameters.AddWithValue("$f", "%" + filter.Trim() + "%");
                using var rd = cmd.ExecuteReader();
                while (rd.Read()) l.Add(Read(rd));
            }
            return l;
        }

        public List<VocabItem> Due()
        {
            var l = new List<VocabItem>();
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "SELECT id,word,surface,pos,ipa,ar,definition,example_en,example_ar,source,video_time,added,interval,ease,due,reps,lapses FROM vocab WHERE due<=$now ORDER BY due";
                cmd.Parameters.AddWithValue("$now", Now());
                using var rd = cmd.ExecuteReader();
                while (rd.Read()) l.Add(Read(rd));
            }
            return l;
        }

        static string S(Microsoft.Data.Sqlite.SqliteDataReader r, int i) { return r.IsDBNull(i) ? "" : r.GetString(i); }

        static VocabItem Read(Microsoft.Data.Sqlite.SqliteDataReader r)
        {
            return new VocabItem
            {
                Id = r.GetInt64(0), Word = S(r, 1), Surface = S(r, 2), Pos = S(r, 3), Ipa = S(r, 4), Ar = S(r, 5),
                Definition = S(r, 6), ExampleEn = S(r, 7), ExampleAr = S(r, 8), Source = S(r, 9),
                VideoTime = r.IsDBNull(10) ? 0 : r.GetDouble(10), Added = S(r, 11),
                Interval = r.IsDBNull(12) ? 0 : r.GetDouble(12), Ease = r.IsDBNull(13) ? 2.5 : r.GetDouble(13),
                Due = S(r, 14), Reps = r.IsDBNull(15) ? 0 : r.GetInt32(15), Lapses = r.IsDBNull(16) ? 0 : r.GetInt32(16)
            };
        }

        // grade: 0 again, 1 hard, 2 good, 3 easy
        public void Grade(VocabItem v, int grade)
        {
            double ease = v.Ease, ivl = v.Interval;
            int reps = v.Reps, lapses = v.Lapses;
            DateTime due;
            if (grade == 0)
            {
                lapses++; reps = 0; ease = Math.Max(1.3, ease - 0.2); ivl = 0;
                due = DateTime.Now.AddMinutes(10);
            }
            else
            {
                reps++;
                if (reps == 1) ivl = grade == 3 ? 4 : (grade == 1 ? 0.5 : 1);
                else if (reps == 2) ivl = grade == 3 ? 7 : (grade == 1 ? 2 : 3);
                else
                {
                    double m = grade == 1 ? 1.2 : (grade == 2 ? ease : ease * 1.3);
                    ivl = Math.Max(ivl + 1, Math.Round(ivl * m));
                }
                if (grade == 1) ease = Math.Max(1.3, ease - 0.15);
                if (grade == 3) ease += 0.15;
                due = DateTime.Now.AddDays(ivl);
            }
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "UPDATE vocab SET interval=$i, ease=$e, due=$d, reps=$r, lapses=$l WHERE id=$id";
                cmd.Parameters.AddWithValue("$i", ivl);
                cmd.Parameters.AddWithValue("$e", ease);
                cmd.Parameters.AddWithValue("$d", due.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$r", reps);
                cmd.Parameters.AddWithValue("$l", lapses);
                cmd.Parameters.AddWithValue("$id", v.Id);
                cmd.ExecuteNonQuery();
            }
            v.Interval = ivl; v.Ease = ease; v.Reps = reps; v.Lapses = lapses;
        }

        public int Count()
        {
            lock (_lock)
            {
                using var cmd = _c.CreateCommand();
                cmd.CommandText = "SELECT count(*) FROM vocab";
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }
    }
}
