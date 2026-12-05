using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace VidLingo
{
    public static class Srt
    {
        static readonly Regex TimeLine = new Regex(
            @"(\d{1,2}):(\d{2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d{1,2}):(\d{2}):(\d{2})[,.](\d{1,3})",
            RegexOptions.Compiled);
        static readonly Regex ShortTime = new Regex(
            @"(\d{1,2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d{1,2}):(\d{2})[,.](\d{1,3})",
            RegexOptions.Compiled);

        static double T(string h, string m, string s, string ms)
        {
            ms = ms.PadRight(3, '0');
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return int.Parse(h, ci) * 3600 + int.Parse(m, ci) * 60 + int.Parse(s, ci) + int.Parse(ms, ci) / 1000.0;
        }

        public static string ReadText(string path, string langHint)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch
            {
                try
                {
                    return Encoding.GetEncoding(langHint == "ar" ? 1256 : 1252).GetString(bytes);
                }
                catch { return Compat.Latin1.GetString(bytes); }
            }
        }

        public static List<Cue> ParseFile(string path, string langHint = "")
        {
            return Parse(ReadText(path, langHint));
        }

        static readonly Regex AssTag = new Regex(@"\{[^}]*\}", RegexOptions.Compiled);

        // .ass / .ssa files carry their timing in Dialogue lines whose column order is set by a
        // Format line, so they need their own pass before the srt/vtt reader sees the text.
        public static List<Cue> ParseAss(string text)
        {
            var cues = new List<Cue>();
            var lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            string[] fmt = { "layer", "start", "end", "style", "name", "marginl", "marginr", "marginv", "effect", "text" };
            bool inEvents = false;
            var ci = CultureInfo.InvariantCulture;
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    inEvents = line.ToLowerInvariant().StartsWith("[events]");
                    continue;
                }
                if (!inEvents) continue;
                if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
                {
                    fmt = line.Substring(7).Split(',');
                    for (int k = 0; k < fmt.Length; k++) fmt[k] = fmt[k].Trim().ToLowerInvariant();
                    continue;
                }
                if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = line.Substring(9).Split(new[] { ',' }, fmt.Length);
                int iStart = Array.IndexOf(fmt, "start"), iEnd = Array.IndexOf(fmt, "end"), iText = Array.IndexOf(fmt, "text");
                if (iStart < 0 || iEnd < 0 || iText < 0 || iText >= parts.Length) continue;
                double st, en;
                if (!TryAssTime(parts[iStart], out st) || !TryAssTime(parts[iEnd], out en)) continue;
                var body = AssTag.Replace(parts[iText], " ").Replace("\\N", " ").Replace("\\n", " ").Replace("\\h", " ");
                var t = Util.CleanSubText(body.Trim());
                if (t.Length > 0 && en > st) cues.Add(new Cue { Start = st, End = en, Text = t });
            }
            cues.Sort((a, b) => a.Start.CompareTo(b.Start));
            return cues;
        }

        // h:mm:ss.cc, where the fraction may have one, two or three digits.
        static bool TryAssTime(string s, out double seconds)
        {
            seconds = 0;
            var p = s.Trim().Split(':');
            if (p.Length != 3) return false;
            double h, m, sec;
            var ci = CultureInfo.InvariantCulture;
            if (!double.TryParse(p[0], NumberStyles.Integer, ci, out h)) return false;
            if (!double.TryParse(p[1], NumberStyles.Integer, ci, out m)) return false;
            if (!double.TryParse(p[2], NumberStyles.Float, ci, out sec)) return false;
            seconds = h * 3600 + m * 60 + sec;
            return true;
        }

        public static List<Cue> Parse(string text)
        {
            if (text.IndexOf("[Events]", StringComparison.OrdinalIgnoreCase) >= 0 &&
                text.IndexOf("Dialogue:", StringComparison.OrdinalIgnoreCase) >= 0)
                return ParseAss(text);
            var cues = new List<Cue>();
            var lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            int i = 0;
            while (i < lines.Length)
            {
                var m = TimeLine.Match(lines[i]);
                double st, en;
                if (m.Success)
                {
                    st = T(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value);
                    en = T(m.Groups[5].Value, m.Groups[6].Value, m.Groups[7].Value, m.Groups[8].Value);
                }
                else
                {
                    var m2 = ShortTime.Match(lines[i]);
                    if (!m2.Success) { i++; continue; }
                    st = T("0", m2.Groups[1].Value, m2.Groups[2].Value, m2.Groups[3].Value);
                    en = T("0", m2.Groups[4].Value, m2.Groups[5].Value, m2.Groups[6].Value);
                }
                i++;
                var sb = new StringBuilder();
                while (i < lines.Length && lines[i].Trim().Length > 0 && !TimeLine.IsMatch(lines[i]))
                {
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(lines[i].Trim());
                    i++;
                }
                var t = Util.CleanSubText(sb.ToString());
                if (t.Length > 0 && en > st) cues.Add(new Cue { Start = st, End = en, Text = t });
            }
            cues.Sort((a, b) => a.Start.CompareTo(b.Start));
            return cues;
        }

        public static string ToSrt(List<Cue> cues)
        {
            var sb = new StringBuilder();
            int n = 1;
            foreach (var c in cues)
            {
                sb.AppendLine((n++).ToString(System.Globalization.CultureInfo.InvariantCulture));
                sb.AppendLine(F(c.Start) + " --> " + F(c.End));
                sb.AppendLine(c.Text);
                sb.AppendLine();
            }
            return sb.ToString();
        }
        static string F(double s)
        {
            var t = TimeSpan.FromSeconds(s);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}", (int)t.TotalHours, t.Minutes, t.Seconds, t.Milliseconds);
        }
    }
}
