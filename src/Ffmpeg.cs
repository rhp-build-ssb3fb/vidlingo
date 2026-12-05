using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VidLingo
{
    public class ProbeInfo
    {
        public double Duration;
        public int Width, Height;
        public List<StreamInfo> Subs = new();
    }

    public static class FF
    {
        public static string Exe(string name)
        {
            var p0 = Packs.PackFile("ffmpeg", name + ".exe");
            if (File.Exists(p0)) return p0;
            var p = Path.Combine(AppPaths.BaseDir, "ffmpeg", name + ".exe");
            return File.Exists(p) ? p : name;
        }

        static ProcessStartInfo Psi(string exe, IEnumerable<string> args)
        {
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            Compat.SetArgs(psi, args);
            return psi;
        }

        public static async Task<(int code, string output, string error)> Run(string exe, IEnumerable<string> args, CancellationToken ct = default)
        {
            using var p = new Process { StartInfo = Psi(exe, args) };
            p.Start();
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            using (ct.Register(() => { try { Compat.KillTree(p); } catch { } }))
            {
                await p.WaitForExitAsync().ConfigureAwait(false);
            }
            return (p.ExitCode, await o.ConfigureAwait(false), await e.ConfigureAwait(false));
        }

        public static async Task<ProbeInfo> Probe(string file)
        {
            var info = new ProbeInfo();
            var r = await Run(Exe("ffprobe"), new[] { "-v", "error", "-print_format", "json", "-show_streams", "-show_format", file }).ConfigureAwait(false);
            if (r.code != 0 || string.IsNullOrWhiteSpace(r.output)) throw new Exception("ffprobe failed: " + r.error);
            using var doc = JsonDocument.Parse(r.output);
            var root = doc.RootElement;
            if (root.TryGetProperty("format", out var fmt) && fmt.TryGetProperty("duration", out var du))
                double.TryParse(du.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out info.Duration);
            if (root.TryGetProperty("streams", out var streams))
            {
                foreach (var s in streams.EnumerateArray())
                {
                    string type = s.TryGetProperty("codec_type", out var ct) ? ct.GetString() : "";
                    int w = s.TryGetProperty("width", out var wv) && wv.ValueKind == JsonValueKind.Number ? wv.GetInt32() : 0;
                    int h = s.TryGetProperty("height", out var hv) && hv.ValueKind == JsonValueKind.Number ? hv.GetInt32() : 0;
                    if (type == "video" && info.Width == 0) { info.Width = w; info.Height = h; }
                    if (type != "subtitle") continue;
                    var si = new StreamInfo
                    {
                        Index = s.GetProperty("index").GetInt32(),
                        Codec = s.TryGetProperty("codec_name", out var cn) ? cn.GetString() : "",
                        Width = w,
                        Height = h,
                    };
                    if (s.TryGetProperty("tags", out var tags))
                    {
                        foreach (var t in tags.EnumerateObject())
                        {
                            var k = t.Name.ToLowerInvariant();
                            if (k == "language") si.Lang = t.Value.GetString() ?? "";
                            else if (k == "title") si.Title = t.Value.GetString() ?? "";
                        }
                    }
                    if (s.TryGetProperty("disposition", out var disp) && disp.TryGetProperty("forced", out var fo))
                        si.Forced = fo.ValueKind == JsonValueKind.Number && fo.GetInt32() == 1;
                    si.IsImage = si.Codec is "hdmv_pgs_subtitle" or "dvd_subtitle" or "dvb_subtitle" or "xsub" or "dvb_teletext";
                    info.Subs.Add(si);
                }
            }
            return info;
        }

        // Extract a text subtitle stream (srt/ass/mov_text/webvtt...) to an SRT file.
        public static async Task<bool> ExtractText(string video, int streamIndex, string outSrt)
        {
            var r = await Run(Exe("ffmpeg"), new[] { "-y", "-v", "error", "-nostdin", "-i", video, "-map", "0:" + streamIndex, "-f", "srt", outSrt }).ConfigureAwait(false);
            return r.code == 0 && File.Exists(outSrt) && new FileInfo(outSrt).Length > 0;
        }

        // Convert an external .ass/.ssa/.vtt/.sub file to SRT.
        public static async Task<bool> ConvertToSrt(string input, string outSrt)
        {
            var r = await Run(Exe("ffmpeg"), new[] { "-y", "-v", "error", "-nostdin", "-i", input, "-f", "srt", outSrt }).ConfigureAwait(false);
            return r.code == 0 && File.Exists(outSrt) && new FileInfo(outSrt).Length > 0;
        }

        public static string Lang2(string iso3)
        {
            iso3 = (iso3 ?? "").ToLowerInvariant();
            if (iso3 is "eng" or "en" or "english") return "en";
            if (iso3 is "ara" or "ar" or "arb" or "arabic") return "ar";
            return "";
        }
    }
}
