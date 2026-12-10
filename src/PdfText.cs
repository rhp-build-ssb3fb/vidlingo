using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VidLingo
{
    /// <summary>
    /// Pulls the text out of a PDF so a document can become a lesson. PdfPig does the parsing;
    /// this only turns pages into lines and keeps the reading order.
    /// </summary>
    public static class PdfText
    {
        public static List<string> Extract(string path)
        {
            var lines = new List<string>();
            using (var doc = UglyToad.PdfPig.PdfDocument.Open(path))
            {
                foreach (var page in doc.GetPages())
                {
                    foreach (var raw in PageLines(page))
                    {
                        var t = raw.Trim();
                        if (t.Length == 0) continue;
                        // A PDF line often breaks mid-sentence on soft wraps; join short tails to the
                        // line above so the lesson gets sentences, not fragments.
                        if (lines.Count > 0 && !EndsSentence(lines[lines.Count - 1]) && !StartsNewBlock(t))
                            lines[lines.Count - 1] = lines[lines.Count - 1] + " " + t;
                        else
                            lines.Add(t);
                    }
                }
            }
            return lines;
        }

        /// <summary>
        /// One visual line per group of words that sit on the same baseline, read left to right.
        /// PdfPig's page text runs whole pages together, so the word boxes are what keep the lines apart.
        /// </summary>
        static List<string> PageLines(UglyToad.PdfPig.Content.Page page)
        {
            var lines = new List<string>();
            List<UglyToad.PdfPig.Content.Word> words;
            try { words = new List<UglyToad.PdfPig.Content.Word>(page.GetWords()); }
            catch { words = new List<UglyToad.PdfPig.Content.Word>(); }

            if (words.Count == 0)
            {
                var text = page.Text ?? "";
                foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                    lines.Add(raw);
                return lines;
            }

            words.Sort((a, b) =>
            {
                int byY = b.BoundingBox.Bottom.CompareTo(a.BoundingBox.Bottom);
                return byY != 0 ? byY : a.BoundingBox.Left.CompareTo(b.BoundingBox.Left);
            });

            var band = new List<UglyToad.PdfPig.Content.Word>();
            double bandBottom = double.NaN;
            foreach (var w in words)
            {
                // Words on one line share a baseline; a small tolerance covers jitter in the PDF.
                if (band.Count == 0 || Math.Abs(w.BoundingBox.Bottom - bandBottom) <= 4.0)
                {
                    if (band.Count == 0) bandBottom = w.BoundingBox.Bottom;
                    band.Add(w);
                    continue;
                }
                lines.Add(Join(band));
                band.Clear();
                bandBottom = w.BoundingBox.Bottom;
                band.Add(w);
            }
            if (band.Count > 0) lines.Add(Join(band));
            return lines;
        }

        static string Join(List<UglyToad.PdfPig.Content.Word> band)
        {
            band.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
            var sb = new StringBuilder();
            foreach (var w in band)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(w.Text);
            }
            return sb.ToString();
        }

        static bool EndsSentence(string s)
        {
            if (s.Length == 0) return true;
            var c = s[s.Length - 1];
            return c == '.' || c == '!' || c == '?' || c == ':' || c == ';' || c == ')' || c == '"';
        }

        static bool StartsNewBlock(string s)
        {
            if (s.Length == 0) return true;
            var c = s[0];
            if (char.IsUpper(c)) return true;
            if (c >= 0x0600 && c <= 0x06FF) return true;
            if (char.IsDigit(c)) return true;
            return false;
        }
    }
}
