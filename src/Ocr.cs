using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VidLingo
{
    // OCR for image-based subtitle tracks (PGS / VobSub / DVB).
    // The work is done by the helper VidLingoOcr.exe (it needs the Windows 10 SDK projection for Windows.Media.Ocr).
    public static class SubOcr
    {
        public static async Task<List<Cue>> Run(string video, StreamInfo s, ProbeInfo pi, string lang, IProgress<double> progress, CancellationToken ct)
        {
            var exe = Path.Combine(AppPaths.BaseDir, "VidLingoOcr.exe");
            if (!File.Exists(exe)) throw new Exception("VidLingoOcr.exe is missing next to the app.");
            var inv = CultureInfo.InvariantCulture;
            int W = s.Width > 0 ? s.Width : (pi.Width > 0 ? pi.Width : 1920);
            int H = s.Height > 0 ? s.Height : (pi.Height > 0 ? pi.Height : 1080);
            var tmp = Path.Combine(AppPaths.CacheDir, "ocr_" + Guid.NewGuid().ToString("N") + ".srt");
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var a in new[] { video, s.Index.ToString(inv), W.ToString(inv), H.ToString(inv), pi.Duration.ToString("0.###", inv), string.IsNullOrEmpty(lang) ? "en" : lang, tmp })
                psi.ArgumentList.Add(a);
            using var p = new Process { StartInfo = psi };
            p.OutputDataReceived += (o, e) =>
            {
                if (e.Data != null && e.Data.StartsWith("P ") && double.TryParse(e.Data.Substring(2), NumberStyles.Float, inv, out var v))
                    progress?.Report(v);
            };
            var err = new StringBuilder();
            p.ErrorDataReceived += (o, e) => { if (e.Data != null) err.AppendLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            using (ct.Register(() => { try { p.Kill(true); } catch { } }))
                await p.WaitForExitAsync().ConfigureAwait(false);
            if (p.ExitCode != 0 || !File.Exists(tmp))
                throw new Exception(err.Length > 0 ? err.ToString().Trim() : "OCR helper failed (exit " + p.ExitCode + ")");
            var cues = Srt.ParseFile(tmp, "");
            try { File.Delete(tmp); } catch { }
            return cues;
        }
    }
}
