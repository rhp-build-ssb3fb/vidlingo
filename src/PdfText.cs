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
                    var text = page.Text ?? "";
                    foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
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
