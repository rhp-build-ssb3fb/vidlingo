using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VidLingo
{
    // Helper process: VidLingoOcr.exe <video> <streamIndex> <width> <height> <durationSec> <lang> <out.srt>
    public static class OcrProgram
    {
        public static async Task<int> Main(string[] a)
        {
            try
            {
                var inv = CultureInfo.InvariantCulture;
                var s = new StreamInfo { Index = int.Parse(a[1], inv), Width = int.Parse(a[2], inv), Height = int.Parse(a[3], inv) };
                var pi = new ProbeInfo { Duration = double.Parse(a[4], inv), Width = s.Width, Height = s.Height };
                var prog = new SyncProgress(p => Console.WriteLine("P " + p.ToString("0.000", inv)));
                var cues = await SubOcr.Run(a[0], s, pi, a[5], prog, CancellationToken.None);
                File.WriteAllText(a[6], Srt.ToSrt(cues), new UTF8Encoding(false));
                Console.WriteLine("DONE " + cues.Count);
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("ERR " + e.Message);
                return 1;
            }
        }
        class SyncProgress : IProgress<double>
        {
            readonly Action<double> _a;
            public SyncProgress(Action<double> a) { _a = a; }
            public void Report(double v) { _a(v); }
        }
    }
}
