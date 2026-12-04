using System;
using System.Globalization;
using System.Linq;
using System.Speech.Synthesis;

namespace VidLingo
{
    // Offline pronunciation through the Windows built-in speech engine.
    public static class Tts
    {
        static SpeechSynthesizer _s;
        public static void Speak(string text)
        {
            try
            {
                if (_s == null)
                {
                    _s = new SpeechSynthesizer();
                    try { _s.SelectVoiceByHints(VoiceGender.NotSet, VoiceAge.NotSet, 0, new CultureInfo("en-US")); } catch { }
                    _s.Rate = -1;
                }
                _s.SpeakAsyncCancelAll();
                _s.SpeakAsync(text);
            }
            catch (Exception ex) { AppPaths.Log("tts: " + ex.Message); }
        }
    }
}
