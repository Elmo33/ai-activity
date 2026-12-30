using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ActivityHistory
{
    internal static class TrackTests
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CommandLineToArgvW(string commandLine, out int argc);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        private static void CheckArguments()
        {
            string[] args = { "test.exe", "", "two words", "a\"b", "end\\", "a\\\"b", "x\\\\", "&|>$%*" };
            int count;
            IntPtr argv = CommandLineToArgvW(Track.Arguments(args, 0), out count);
            Check(argv != IntPtr.Zero, "Command-line parsing failed.");
            try
            {
                Check(args.Length == count, "Argument count changed.");
                for (int i = 0; i < count; ++i)
                    Check(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) == args[i],
                          "Argument did not round-trip.");
            }
            finally { LocalFree(argv); }
        }

        private static string ReadMarker(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                Check(stream.ReadByte() == '{', "Marker must be UTF-8 without a BOM.");
                stream.Position = 0;
                using (var reader = new StreamReader(stream, new UTF8Encoding(false, true)))
                    return reader.ReadToEnd();
            }
        }

        internal static void Run()
        {
            CheckArguments();
            Check(!Track.ValidLabel("  ") && !Track.ValidLabel("test\u202E") &&
                  !Track.ValidLabel("one\ntwo") && !Track.ValidLabel(new string('x', 61)), "Invalid label accepted.");
            Check(Track.ValidLabel("Compilación") && Track.ValidLabel(new string('x', 60)), "Valid label rejected.");
            Check(Track.Resolve("cmd.exe", ".;relative;") == null, "Implicit current-directory lookup.");
            Check(Track.Resolve("cmd", Environment.SystemDirectory) == Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                  "Native program lookup failed.");
            string dir = Path.Combine(Path.GetTempPath(), "AIActivity.Tests." + Guid.NewGuid().ToString("N"));
            string id = Guid.NewGuid().ToString("D");
            string file;
            using (var self = Process.GetCurrentProcess()) file = Path.Combine(dir, self.Id + ".json");
            Directory.CreateDirectory(dir);
            try
            {
                using (Track.OpenMarker(dir, "a \" \\ b", id, null))
                {
                    string marker = ReadMarker(file);
                    Check(marker.Contains("\"label\":\"a \\\" \\\\ b\""), "JSON string escaping failed.");
                    Check(marker.Contains(id) && marker.Contains("\"provider\":\"codex\""), "Missing Codex identity.");
                }
                Check(!File.Exists(file), "Marker left after completion.");
                using (Track.OpenMarker(dir, "Test", "invalid", id))
                    Check(ReadMarker(file).Contains("\"provider\":\"claude\""), "Missing Claude identity.");
                using (Track.OpenMarker(dir, "Test", id, id))
                    Check(!ReadMarker(file).Contains(id), "Ambiguous session was assigned.");
                using (Track.OpenMarker(dir, "Test", "bad-id", "also-invalid"))
                    Check(ReadMarker(file).Contains("\"session\":\"\""), "Invalid identity leaked.");

                string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                var args = new[] { "Checks", "--", ps, "-NoProfile", "-NonInteractive", "-Command", "exit 37" };
                Check(Track.Run(args, dir, null, null) == 37 && !File.Exists(file), "Exit code or cleanup failed.");
                var previous = Console.Error;
                var warnings = new StringWriter();
                try
                {
                    Console.SetError(warnings);
                    File.WriteAllText(file, "existing");
                    Check(Track.Run(args, dir, null, null) == 37, "A marker collision prevented execution.");
                    Check(File.ReadAllText(file) == "existing", "Overwrote an existing file.");
                    File.Delete(file);
                    Check(Track.Run(args, "relative", null, null) == 37, "Bad marker directory interrupted work.");
                    args[2] = Path.Combine(dir, "missing.exe");
                    Check(Track.Run(args, dir, null, null) == 127 && !File.Exists(file), "Missing executable handling failed.");
                }
                finally { Console.SetError(previous); }
                Check(warnings.ToString().Contains("monitoring unavailable") &&
                      warnings.ToString().Contains("executable not found"), "Diagnostics missing.");
            }
            finally
            {
                File.Delete(file);
                Directory.Delete(dir);
            }
        }
    }
}
