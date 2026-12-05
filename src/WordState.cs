using System;

namespace VidLingo
{
    /// <summary>The five word states Language Reactor uses, and their highlight colours.</summary>
    public static class WordState
    {
        public const string Known = "known";
        public const string Suggested = "suggested";
        public const string Marked = "marked";
        public const string DontLearn = "dontlearn";
        public const string Special = "special";

        public static readonly string[] All = { Known, Suggested, Marked, DontLearn, Special };

        public static string Label(string s)
        {
            switch (s)
            {
                case Known: return "Known";
                case Suggested: return "Suggested";
                case Marked: return "Review later";
                case DontLearn: return "Don't learn";
                case Special: return "Special";
                default: return "";
            }
        }

        public static string ArLabel(string s)
        {
            switch (s)
            {
                case Known: return "أعرفها";
                case Suggested: return "مقترحة";
                case Marked: return "للمراجعة اللاحقة";
                case DontLearn: return "لا أتعلمها";
                case Special: return "خاصة";
                default: return "";
            }
        }

        /// <summary>Colour for a highlighted subtitle word. Null means plain white.</summary>
        public static string Color(string s)
        {
            switch (s)
            {
                case Known: return "#66BB6A";
                case Marked: return "#B388FF";
                case DontLearn: return "#7A7F99";
                case Special: return "#4DD0E1";
                default: return null;
            }
        }

        public static bool Valid(string s) { return !string.IsNullOrEmpty(s) && Array.IndexOf(All, s) >= 0; }

        /// <summary>The shared store's closed set is known / tolearn / dontlearn / none.
        /// Special has no shared value yet, so it is written as no state and stays local.</summary>
        public static string ToShared(string s)
        {
            switch (s)
            {
                case Known: return SharedVocab.Known;
                case Marked: return SharedVocab.ToLearn;
                case DontLearn: return SharedVocab.DontLearn;
                default: return SharedVocab.None;
            }
        }

        public static string FromShared(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "known": return Known;
                case "tolearn": return Marked;
                case "dontlearn": return DontLearn;
                default: return "";
            }
        }
    }
}
