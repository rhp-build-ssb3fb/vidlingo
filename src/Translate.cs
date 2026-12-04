using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace VidLingo
{
    // Online fallback used only when no Arabic subtitle exists, or the offline dictionary has no Arabic for a word.
    // Results are cached locally in vocab.db (table tcache).
    public static class Translator
    {
        static readonly HttpClient Http = MakeClient();
        static readonly SemaphoreSlim Gate = new SemaphoreSlim(4);
        static SqliteConnection _db;
        static readonly object Lock = new object();

        static HttpClient MakeClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) VidLingo/1.0");
            return c;
        }

        static void EnsureDb()
        {
            if (_db != null) return;
            _db = new SqliteConnection("Data Source=" + System.IO.Path.Combine(AppPaths.DataDir, "tcache.db"));
            _db.Open();
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS tcache(k TEXT PRIMARY KEY, v TEXT)";
            cmd.ExecuteNonQuery();
        }

        static string CacheGet(string key)
        {
            lock (Lock)
            {
                try
                {
                    EnsureDb();
                    using var cmd = _db.CreateCommand();
                    cmd.CommandText = "SELECT v FROM tcache WHERE k=$k";
                    cmd.Parameters.AddWithValue("$k", key);
                    return cmd.ExecuteScalar() as string;
                }
                catch { return null; }
            }
        }

        static void CachePut(string key, string val)
        {
            lock (Lock)
            {
                try
                {
                    EnsureDb();
                    using var cmd = _db.CreateCommand();
                    cmd.CommandText = "INSERT OR REPLACE INTO tcache VALUES($k,$v)";
                    cmd.Parameters.AddWithValue("$k", key);
                    cmd.Parameters.AddWithValue("$v", val);
                    cmd.ExecuteNonQuery();
                }
                catch { }
            }
        }

        public static async Task<string> ToArabic(string text, CancellationToken ct = default)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return "";
            var key = "en>ar|" + text;
            var hit = CacheGet(key);
            if (hit != null) return hit;
            await Gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                string res = null;
                try { res = await Gtx(text, ct).ConfigureAwait(false); } catch { }
                if (string.IsNullOrEmpty(res))
                {
                    try { res = await MyMemory(text, ct).ConfigureAwait(false); } catch { }
                }
                if (!string.IsNullOrEmpty(res)) CachePut(key, res);
                return res ?? "";
            }
            finally { Gate.Release(); }
        }

        static async Task<string> Gtx(string text, CancellationToken ct)
        {
            var url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=en&tl=ar&dt=t&q=" + Uri.EscapeDataString(text);
            using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var sb = new StringBuilder();
            foreach (var seg in doc.RootElement[0].EnumerateArray())
                if (seg[0].ValueKind == JsonValueKind.String) sb.Append(seg[0].GetString());
            return sb.ToString().Trim();
        }

        static async Task<string> MyMemory(string text, CancellationToken ct)
        {
            var url = "https://api.mymemory.translated.net/get?langpair=en|ar&q=" + Uri.EscapeDataString(text);
            using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("responseData").GetProperty("translatedText").GetString()?.Trim();
        }
    }
}
