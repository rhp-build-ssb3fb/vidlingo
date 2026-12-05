using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace VidLingo
{
    public partial class MainWindow
    {
        string CacheKey() { var fi = new FileInfo(_videoPath); return Util.ShortHash(_videoPath + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks); }

        async Task BuildChoices()
        {
            var none = new SubChoice { Kind = SubKind.None, Label = "(none)" };
            var en = new List<SubChoice> { none };
            var ar = new List<SubChoice> { none };
            int n = 0;
            foreach (var s in _probe.Subs)
            {
                n++;
                string lang = FF.Lang2(s.Lang);
                string lbl = $"#{n} {(string.IsNullOrEmpty(s.Lang) ? "und" : s.Lang)} {s.Codec}" + (string.IsNullOrEmpty(s.Title) ? "" : " - " + s.Title) + (s.Forced ? " (forced)" : "");
                var c = new SubChoice { Kind = s.IsImage ? SubKind.OcrEmbedded : SubKind.Embedded, Stream = s, Lang = lang, Label = (s.IsImage ? "[OCR] " : "[Embedded] ") + lbl };
                en.Add(c); ar.Add(c);
            }
            // external files next to the video
            try
            {
                var dir = Path.GetDirectoryName(_videoPath);
                var stem = Path.GetFileNameWithoutExtension(_videoPath);
                foreach (var f in Directory.GetFiles(dir).OrderBy(x => x))
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".srt" && ext != ".ass" && ext != ".ssa" && ext != ".vtt") continue;
                    if (!Path.GetFileName(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase)) continue;
                    var cc = await LoadExternal(f);
                    if (cc != null) { en.Add(cc); ar.Add(cc); }
                }
            }
            catch (Exception ex) { AppPaths.Log("ext scan: " + ex.Message); }
            ar.Add(new SubChoice { Kind = SubKind.AutoTranslate, Lang = "ar", Label = "Auto-translate to Arabic (online)" });
            _enChoices = en; _arChoices = ar;
            _loadingChoice = true;
            EnBox.ItemsSource = en; ArBox.ItemsSource = ar;
            _loadingChoice = false;

            // auto pick
            SubChoice pickEn = en.FirstOrDefault(c => c.Kind == SubKind.External && c.Lang == "en")
                ?? en.FirstOrDefault(c => c.Kind == SubKind.Embedded && c.Lang == "en" && !c.Stream.Forced && !c.Label.ToLower().Contains("sdh"))
                ?? en.FirstOrDefault(c => c.Kind == SubKind.Embedded && c.Lang == "en")
                ?? en.FirstOrDefault(c => c.Kind == SubKind.OcrEmbedded && c.Lang == "en")
                ?? en.FirstOrDefault(c => c.Kind == SubKind.External && c.Lang == "")
                ?? en.FirstOrDefault(c => c.Kind == SubKind.Embedded && c.Lang == "");
            SubChoice pickAr = ar.FirstOrDefault(c => c.Kind == SubKind.External && c.Lang == "ar")
                ?? ar.FirstOrDefault(c => c.Kind == SubKind.Embedded && c.Lang == "ar")
                ?? ar.FirstOrDefault(c => c.Kind == SubKind.OcrEmbedded && c.Lang == "ar");
            if (pickAr == null && pickEn != null && _set.AutoTranslate) pickAr = ar.First(c => c.Kind == SubKind.AutoTranslate);
            if (pickEn == null) { Toast("No English subtitles found. Pick a track, load an .srt, or use [OCR] tracks.", 7000); return; }
            _loadingChoice = true;
            EnBox.SelectedItem = pickEn;
            ArBox.SelectedItem = pickAr ?? none;
            _loadingChoice = false;
            await ApplyChoice(pickEn, true);
            if (pickAr != null) await ApplyChoice(pickAr, false);
        }

        async Task<SubChoice> LoadExternal(string f)
        {
            try
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                string name = Path.GetFileName(f).ToLowerInvariant();
                string hint = name.Contains(".ar.") || name.Contains(".ara.") || name.Contains("arabic") ? "ar" : (name.Contains(".en.") || name.Contains(".eng.") || name.Contains("english") ? "en" : "");
                List<Cue> cues;
                if (ext == ".srt" || ext == ".vtt") cues = Srt.ParseFile(f, hint);
                else
                {
                    var tmp = Path.Combine(AppPaths.CacheDir, Util.ShortHash(f) + ".srt");
                    if (!await FF.ConvertToSrt(f, tmp)) return null;
                    cues = Srt.ParseFile(tmp, hint);
                }
                if (cues.Count == 0) return null;
                string lang = hint;
                if (lang == "") lang = Util.ArabicRatio(cues) > 0.5 ? "ar" : "en";
                return new SubChoice { Kind = SubKind.External, Path = f, Lang = lang, Cues = cues, Label = "[File] " + Path.GetFileName(f) + " (" + lang + ")" };
            }
            catch (Exception ex) { AppPaths.Log("ext load " + f + ": " + ex.Message); return null; }
        }

        async void LoadExternalDialog()
        {
            var dlg = new OpenFileDialog { Filter = "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sub|All files|*.*" };
            if (dlg.ShowDialog() != true) return;
            await AddSubtitleFile(dlg.FileName);
        }

        async Task AddSubtitleFile(string path)
        {
            var c = await LoadExternal(path);
            if (c == null) { Toast("Could not read the subtitle file " + Path.GetFileName(path), 4000); return; }
            bool isEn = c.Lang != "ar";
            var list = isEn ? _enChoices : _arChoices;
            int pos = Math.Max(1, list.Count - (isEn ? 0 : 1));
            list.Insert(isEn ? list.Count : pos, c);
            var box = isEn ? EnBox : ArBox;
            _loadingChoice = true; box.ItemsSource = null; box.ItemsSource = list; box.SelectedItem = c; _loadingChoice = false;
            await ApplyChoice(c, isEn);
        }

        async Task ApplyChoice(SubChoice c, bool english)
        {
            _trCts?.Cancel();
            if (c.Kind == SubKind.None)
            {
                if (english) _en = new List<Cue>(); else _ar = new List<Cue>();
                _curEn = -2; return;
            }
            try
            {
                if (c.Kind == SubKind.AutoTranslate) { StartAutoTranslate(); return; }
                if (c.Cues == null) c.Cues = await LoadCues(c);
                if (c.Cues == null || c.Cues.Count == 0) { Toast("That track has no readable subtitles.", 4000); return; }
                if (english) _en = c.Cues; else _ar = c.Cues;
                _curEn = -2;
                Toast((english ? "English" : "Arabic") + " subtitles: " + c.Cues.Count + " lines", 2500);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                AppPaths.Log("apply: " + ex);
                Toast("Subtitle error: " + ex.Message, 9000);
            }
        }

        async Task<List<Cue>> LoadCues(SubChoice c)
        {
            if (c.Cues != null) return c.Cues;
            string key = CacheKey() + "_" + c.Stream.Index;
            if (c.Kind == SubKind.Embedded)
            {
                string srt = Path.Combine(AppPaths.CacheDir, key + ".srt");
                if (!File.Exists(srt))
                {
                    Toast("Extracting subtitles...", 0);
                    if (!await FF.ExtractText(_videoPath, c.Stream.Index, srt)) throw new Exception("could not extract this subtitle track (ffmpeg missing?)");
                }
                var cues = Srt.ParseFile(srt, c.Lang);
                if (c.Lang == "") c.Lang = Util.ArabicRatio(cues) > 0.5 ? "ar" : "en";
                return cues;
            }
            // image-based: OCR
            string ocr = Path.Combine(AppPaths.CacheDir, key + ".ocr.srt");
            if (File.Exists(ocr)) return Srt.ParseFile(ocr, c.Lang);
            _loadCts?.Cancel();
            _loadCts = new CancellationTokenSource();
            var prog = new Progress<double>(p => Toast($"Reading image subtitles with OCR... {(int)(p * 100)}%  (you can keep watching)", 0));
            Toast("Reading image subtitles with OCR... 0%", 0);
            var res = await Task.Run(() => SubOcr.Run(_videoPath, c.Stream, _probe, string.IsNullOrEmpty(c.Lang) ? "en" : c.Lang, prog, _loadCts.Token));
            if (res.Count > 0) File.WriteAllText(ocr, Srt.ToSrt(res));
            return res;
        }

        void StartAutoTranslate()
        {
            if (_en.Count == 0) { Toast("Select English subtitles first.", 3000); return; }
            var src = _en;
            var target = src.Select(c => new Cue { Start = c.Start, End = c.End, Text = "" }).ToList();
            _ar = target; _curEn = -2;
            _trCts = new CancellationTokenSource();
            var ct = _trCts.Token;
            Toast("Translating subtitles to Arabic online (cached for next time)...", 3000);
            // translate lines near the playback position first, then the rest
            _ = Task.Run(async () =>
            {
                try
                {
                    int done = 0, failed = 0;
                    double now = 0;
                    Dispatcher.Invoke(() => now = (_mp?.Time ?? 0) / 1000.0);
                    var order = Enumerable.Range(0, src.Count).OrderBy(i => src[i].End < now ? 1 : 0).ThenBy(i => src[i].End < now ? -i : i).ToList();
                    var tasks = new List<Task>();
                    foreach (var i in order)
                    {
                        ct.ThrowIfCancellationRequested();
                        int idx = i;
                        tasks.Add(Task.Run(async () =>
                        {
                            var t = await Translator.ToArabic(src[idx].Text, ct);
                            if (string.IsNullOrEmpty(t)) Interlocked.Increment(ref failed);
                            else target[idx].Text = t;
                            Interlocked.Increment(ref done);
                        }, ct));
                        if (tasks.Count >= 24) { await Task.WhenAny(tasks); tasks.RemoveAll(x => x.IsCompleted); }
                        if (failed > 25 && done - failed < 3) { Dispatcher.Invoke(() => Toast("Online translation is not reachable. Check your internet connection or load an Arabic .srt.", 8000)); return; }
                    }
                    await Task.WhenAll(tasks);
                    Dispatcher.Invoke(() => Toast("Arabic translation ready.", 2500));
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { AppPaths.Log("autotr: " + ex.Message); }
            });
        }
    }
}
