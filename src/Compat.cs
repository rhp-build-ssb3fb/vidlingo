using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace VidLingo
{
    // Small helpers for APIs that .NET Framework 4.8 lacks.
    public static class Compat
    {
        public static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"', '\n' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (var c in a)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0; sb.Append(c);
            }
            sb.Append('\\', bs * 2);
            sb.Append('"');
            return sb.ToString();
        }

        public static void SetArgs(ProcessStartInfo psi, IEnumerable<string> args)
        {
            var sb = new StringBuilder();
            foreach (var a in args) { if (sb.Length > 0) sb.Append(' '); sb.Append(Quote(a)); }
            psi.Arguments = sb.ToString();
        }

        public static void KillTree(Process p)
        {
            try
            {
                var k = Process.Start(new ProcessStartInfo("taskkill", "/T /F /PID " + p.Id) { CreateNoWindow = true, UseShellExecute = false });
                k?.WaitForExit(3000);
            }
            catch { try { p.Kill(); } catch { } }
        }

        public static Task WaitForExitAsync(this Process p)
        {
            var tcs = new TaskCompletionSource<bool>();
            p.EnableRaisingEvents = true;
            p.Exited += (s, e) => tcs.TrySetResult(true);
            if (p.HasExited) tcs.TrySetResult(true);
            return tcs.Task;
        }

        public static byte[] Sha1(byte[] data) { using (var s = SHA1.Create()) return s.ComputeHash(data); }
        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", ""); }
        public static readonly Encoding Latin1 = Encoding.GetEncoding(28591);
    }
}
