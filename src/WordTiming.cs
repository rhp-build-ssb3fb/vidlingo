using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VidLingo
{
    // Exact word timing for one video, computed once with the optional Whisper pack and cached
    // next to the video as <name>.words.json. Everything runs on this PC.
    public static class WordTiming
    {
        public class W { public string Text = ""; public double Start; public double End; }

        public static string CacheFor(string videoPath)
        {
            try
            {
                var dir = Path.GetDirectoryName(videoPath) ?? "";
                return Path.Combine(dir, Path.GetFileNameWithoutExtension(videoPath) + ".words.json");
            }
            catch { return null; }
        }

        public static List<W> Load(string videoPath)
        {
            var res = new List<W>();
            try
            {
                var f = CacheFor(videoPath);
                if (f == null || !File.Exists(f)) return res;
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                JsonElement arr;
                if (!doc.RootElement.TryGetProperty("words", out arr) || arr.ValueKind != JsonValueKind.Array) return res;
                foreach (var e in arr.EnumerateArray())
                {
                    var w = new W { Text = e.TryGetProperty("w", out var t) && t.ValueKind == JsonValueKind.String ? (t.GetString() ?? "") : "" };
                    if (e.TryGetProperty("s", out var s) && s.ValueKind == JsonValueKind.Number) w.Start = s.GetDouble();
                    if (e.TryGetProperty("e", out var en) && en.ValueKind == JsonValueKind.Number) w.End = en.GetDouble();
                    if (w.Text.Trim().Length > 0 && w.End >= w.Start) res.Add(w);
                }
            }
            catch (Exception ex) { AppPaths.Log("words load: " + ex.Message); }
            return res;
        }

        /// <summary>True when the Whisper pack is installed and the ffmpeg pack can give us audio.</summary>
        public static bool Ready()
        {
            try
            {
                var dir = Packs.Dir(Packs.Words);
                return File.Exists(Path.Combine(dir, "whisper-cli.exe")) && File.Exists(Path.Combine(dir, "ggml-tiny.en.bin")) && Packs.Installed(Packs.Ffmpeg);
            }
            catch { return false; }
        }

        /// <summary>Runs ffmpeg once and then Whisper with word timestamps, writing the cache file.</summary>
        public static async Task<int> Compute(string videoPath, IProgress<string> prog, CancellationToken ct)
        {
            if (!Ready()) throw new InvalidOperationException("The word timing pack is not installed yet. More > Components installs it (about 80 MB).");
            var packDir = Packs.Dir(Packs.Words);
            var work = Path.Combine(Path.GetTempPath(), "vidlingo-words-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(work);
            var wav = Path.Combine(work, "audio.wav");
            try
            {
                prog?.Report("Reading the audio track...");
                var ff = Path.Combine(Packs.Dir(Packs.Ffmpeg), "ffmpeg.exe");
                if (!File.Exists(ff)) ff = Path.Combine(AppPaths.BaseDir, "ffmpeg", "ffmpeg.exe");
                if (!await Run(ff, "-y -i \"" + videoPath + "\" -vn -ac 1 -ar 16000 -c:a pcm_s16le \"" + wav + "\"", ct)) throw new InvalidOperationException("ffmpeg could not read the audio track.");

                prog?.Report("Finding word timings (this takes about as long as the video)...");
                var outBase = Path.Combine(work, "words");
                var args = "-m \"" + Path.Combine(packDir, "ggml-tiny.en.bin") + "\" -f \"" + wav + "\" -ml 1 -oj -of \"" + outBase + "\" -np -nt";
                if (!await Run(Path.Combine(packDir, "whisper-cli.exe"), args, ct)) throw new InvalidOperationException("Whisper could not process the audio.");

                var json = outBase + ".json";
                if (!File.Exists(json)) throw new InvalidOperationException("Whisper produced no output.");
                var words = Parse(json);
                var cache = CacheFor(videoPath);
                var root = new
                {
                    format = 1,
                    source = "whisper-tiny.en",
                    created = DateTimeOffset.Now.ToString("o"),
                    words = words.Select(w => new { w = w.Text, s = Math.Round(w.Start, 3), e = Math.Round(w.End, 3) }).ToList()
                };
                File.WriteAllText(cache, JsonSerializer.Serialize(root));
                prog?.Report("Saved " + words.Count + " word timings next to the video.");
                return words.Count;
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        static List<W> Parse(string jsonPath)
        {
            var res = new List<W>();
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            JsonElement segs;
            if (!doc.RootElement.TryGetProperty("transcription", out segs) || segs.ValueKind != JsonValueKind.Array) return res;
            foreach (var seg in segs.EnumerateArray())
            {
                double a = 0, b = 0;
                JsonElement off;
                if (seg.TryGetProperty("offsets", out off) && off.ValueKind == JsonValueKind.Object)
                {
                    if (off.TryGetProperty("from", out var f) && f.ValueKind == JsonValueKind.Number) a = f.GetDouble() / 1000.0;
                    if (off.TryGetProperty("to", out var t) && t.ValueKind == JsonValueKind.Number) b = t.GetDouble() / 1000.0;
                }
                JsonElement tim;
                if (seg.TryGetProperty("timestamps", out tim) && tim.ValueKind == JsonValueKind.Object)
                {
                    if (tim.TryGetProperty("from", out var f) && f.ValueKind == JsonValueKind.String) { double p; if (double.TryParse(f.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out p)) a = p; }
                    if (tim.TryGetProperty("to", out var t) && t.ValueKind == JsonValueKind.String) { double p; if (double.TryParse(t.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out p)) b = p; }
                }
                var text = seg.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String ? (tx.GetString() ?? "") : "";
                foreach (var piece in text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var clean = piece.Trim();
                    if (clean.Length == 0) continue;
                    res.Add(new W { Text = clean, Start = a, End = b > a ? b : a + 0.2 });
                }
            }
            return res;
        }

        static async Task<bool> Run(string exe, string args, CancellationToken ct)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            using var p = Process.Start(psi);
            if (p == null) return false;
            var drain = Task.Run(() => { try { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); } catch { } });
            while (!p.HasExited)
            {
                if (ct.IsCancellationRequested) { try { p.Kill(); } catch { } return false; }
                await Task.Delay(250);
            }
            await drain;
            return p.ExitCode == 0;
        }
    }
}
