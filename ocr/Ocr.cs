using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace VidLingo
{
    // (runs inside VidLingoOcr.exe) OCR for image-based subtitle tracks (PGS / VobSub / DVB).
    // ffmpeg renders the subtitle stream over a black canvas at a fixed frame rate,
    // frames are de-duplicated into cues, and each cue is read with Windows.Media.Ocr.
    public static class SubOcr
    {
        const int Fps = 5;
        const int OutW = 1280;

        public static OcrEngine CreateEngine(string lang)
        {
            OcrEngine e = null;
            try { e = OcrEngine.TryCreateFromLanguage(new Language(lang == "ar" ? "ar" : "en-US")); } catch { }
            if (e == null) { try { e = OcrEngine.TryCreateFromUserProfileLanguages(); } catch { } }
            return e;
        }

        public static async Task<List<Cue>> Run(string video, StreamInfo s, ProbeInfo pi, string lang, IProgress<double> progress, CancellationToken ct)
        {
            var engine = CreateEngine(lang);
            if (engine == null)
                throw new Exception("Windows OCR language pack not installed. Install the English language pack in Windows Settings > Time & language > Language & region (Optional features: Basic typing / OCR).");

            int W = s.Width > 0 ? s.Width : (pi.Width > 0 ? pi.Width : 1920);
            int H = s.Height > 0 ? s.Height : (pi.Height > 0 ? pi.Height : 1080);
            int ch = (H / 2 / 2) * 2;                       // crop: bottom half of the canvas
            int outH = (int)(Math.Round(ch * (double)OutW / W / 2.0) * 2);
            if (outH < 64) outH = 64;
            string graph = $"[1:v][0:{s.Index}]overlay=eof_action=pass,crop={W}:{ch}:0:{H - ch},scale={OutW}:{outH},format=gray,negate";
            var args = new List<string>
            {
                "-v","error","-nostdin","-i",video,
                "-f","lavfi","-i",$"color=c=black:s={W}x{H}:r={Fps}",
                "-filter_complex",graph,
                "-t",((int)Math.Ceiling(pi.Duration > 0 ? pi.Duration : 10800)).ToString(),
                "-f","rawvideo","-pix_fmt","gray","-"
            };
            var psi = new ProcessStartInfo(FF.Exe("ffmpeg")) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);

            var cues = new List<Cue>();
            using var p = Process.Start(psi);
            var errTask = p.StandardError.ReadToEndAsync();
            using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
            var stream = p.StandardOutput.BaseStream;
            int fsize = OutW * outH;
            byte[] cur = new byte[fsize], prev = new byte[fsize], best = new byte[fsize];
            bool inSeg = false; int segStart = 0, bestDark = 0, idx = 0;
            double total = Math.Max(1, (pi.Duration > 0 ? pi.Duration : 7200) * Fps);

            async Task Flush(int endFrame)
            {
                string txt = await OcrFrame(engine, best, OutW, outH).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(txt))
                    cues.Add(new Cue { Start = segStart / (double)Fps, End = Math.Max(endFrame, segStart + 1) / (double)Fps, Text = txt });
            }

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int got = 0;
                while (got < fsize)
                {
                    int n = await stream.ReadAsync(cur, got, fsize - got, ct).ConfigureAwait(false);
                    if (n <= 0) break;
                    got += n;
                }
                if (got < fsize) break;
                int dark = 0;
                for (int i = 0; i < fsize; i += 3) if (cur[i] < 110) dark++;
                bool has = dark > 25;
                bool changed = false;
                if (inSeg && has)
                {
                    int diff = 0;
                    for (int i = 0; i < fsize; i += 3) if (Math.Abs(cur[i] - prev[i]) > 90) diff++;
                    changed = diff > 120;
                }
                if (inSeg && (!has || changed))
                {
                    await Flush(idx).ConfigureAwait(false);
                    inSeg = false;
                }
                if (has && !inSeg)
                {
                    inSeg = true; segStart = idx; bestDark = 0;
                }
                if (has && inSeg && dark > bestDark)
                {
                    bestDark = dark;
                    Buffer.BlockCopy(cur, 0, best, 0, fsize);
                }
                Buffer.BlockCopy(cur, 0, prev, 0, fsize);
                idx++;
                if (idx % 50 == 0) progress?.Report(Math.Min(0.99, idx / total));
            }
            if (inSeg) await Flush(idx).ConfigureAwait(false);
            try { p.WaitForExit(2000); } catch { }
            var err = await errTask.ConfigureAwait(false);
            if (cues.Count == 0 && !string.IsNullOrWhiteSpace(err)) throw new Exception("ffmpeg: " + err.Trim());
            progress?.Report(1.0);
            return cues;
        }

        static async Task<string> OcrFrame(OcrEngine engine, byte[] gray, int w, int h)
        {
            // add a white margin so the OCR engine does not clip text near the edges
            int pad = 24, W2 = w + pad * 2, H2 = h + pad * 2;
            var bgra = new byte[W2 * H2 * 4];
            for (int i = 0; i < bgra.Length; i++) bgra[i] = 255;
            for (int y = 0; y < h; y++)
            {
                int so = y * w, dof = ((y + pad) * W2 + pad) * 4;
                for (int x = 0; x < w; x++)
                {
                    byte v = gray[so + x];
                    int d = dof + x * 4;
                    bgra[d] = v; bgra[d + 1] = v; bgra[d + 2] = v; bgra[d + 3] = 255;
                }
            }
            using var bmp = SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(), BitmapPixelFormat.Bgra8, W2, H2, BitmapAlphaMode.Ignore);
            var res = await engine.RecognizeAsync(bmp);
            var sb = new StringBuilder();
            foreach (var line in res.Lines)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(line.Text);
            }
            var t = sb.ToString();
            t = Regex.Replace(t, @"(?<=\s|^)\|(?=\w)|\|(?=\s)", "I");
            t = t.Replace("‘", "'").Replace("’", "'");
            t = Regex.Replace(t, @"\s+", " ").Trim();
            return t;
        }
    }
}
