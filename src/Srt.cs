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

        public static List<Cue> Parse(string text)
        {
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
