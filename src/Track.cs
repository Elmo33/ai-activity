using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace ActivityHistory
{
    // Console entry point, built separately from the graphical application.
    internal static class Track
    {
        private const string Usage = "Usage: AITrack.exe \"Task label\" -- program.exe [arguments]";

        public static int Main(string[] args)
        {
            if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
            {
                Console.WriteLine(Usage);
                return 0;
            }
            if (args.Length < 3 || args[1] != "--" || !ValidLabel(args[0]))
            {
                Console.Error.WriteLine(Usage);
                return 2;
            }
            // Ctrl+C is delivered to the console group. Let the child handle it
            // and wait for its actual exit code instead of closing the marker.
            Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs e) { e.Cancel = true; };
            return Run(args, Environment.GetEnvironmentVariable("AI_ACTIVITY_JOBS"),
                       Environment.GetEnvironmentVariable("CODEX_THREAD_ID"),
                       Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID"));
        }

        internal static bool ValidLabel(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 60) return false;
            for (int i = 0; i < text.Length; ++i)
            {
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(text, i);
                if (category == UnicodeCategory.Control || category == UnicodeCategory.Format ||
                    category == UnicodeCategory.LineSeparator || category == UnicodeCategory.ParagraphSeparator ||
                    category == UnicodeCategory.Surrogate) return false;
                if (char.IsSurrogatePair(text, i)) ++i;
            }
            return true;
        }

        // Windows passes a single command line to a new process. Quote every
        // argument, doubling backslashes before quotes and the closing delimiter.
        internal static string Arguments(string[] args, int start)
        {
            var result = new StringBuilder();
            for (int i = start; i < args.Length; ++i)
            {
                if (i > start) result.Append(' ');
                result.Append('"');
                int slashes = 0;
                foreach (char c in args[i])
                {
                    if (c == '\\') { ++slashes; continue; }
                    result.Append('\\', c == '"' ? 2 * slashes + 1 : slashes);
                    result.Append(c);
                    slashes = 0;
                }
                result.Append('\\', 2 * slashes).Append('"');
            }
            return result.ToString();
        }

        private static bool Absolute(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && path.Length >= 3 &&
                   path[1] == ':' && (path[2] == '\\' || path[2] == '/') &&
                   ((path[0] >= 'a' && path[0] <= 'z') || (path[0] >= 'A' && path[0] <= 'Z'));
        }

        internal static string Resolve(string command, string searchPath)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            if (!command.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) command += ".exe";
            if (Path.GetFileName(command) != command)
            {
                string path = Path.GetFullPath(command);
                return File.Exists(path) ? path : null;
            }
            // No implicit current-directory search, PATHEXT, file associations or shell.
            foreach (string entry in (searchPath ?? "").Split(';'))
            {
                string dir = entry.Trim().Trim('"');
                if (!Absolute(dir)) continue;
                string candidate = Path.Combine(dir, command);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            return null;
        }

        private static string Session(string id)
        {
            Guid value;
            return id != null && id.Length == 36 && Guid.TryParseExact(id, "D", out value) &&
                value != Guid.Empty ? value.ToString("D") : "";
        }

        private static string PrepareDirectory(string directory)
        {
            if (!Absolute(directory) || directory.IndexOf(':', 2) != -1)
                throw new IOException("Use an absolute local directory.");
            string full = Path.GetFullPath(directory);
            string root = Path.GetPathRoot(full);
            if (new DriveInfo(root).DriveType != DriveType.Fixed)
                throw new IOException("Use a local fixed drive.");
            // Validate every component before creating the next one. A redirected
            // parent must not silently send task markers to a network location.
            string path = root;
            foreach (string part in full.Substring(root.Length).Split('\\'))
            {
                if (part.Length == 0) continue;
                path = Path.Combine(path, part);
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Use a regular directory.");
            }
            return full;
        }

        internal static FileStream OpenMarker(string directory, string label, string codex, string claude)
        {
            if (!ValidLabel(label)) throw new ArgumentException("Invalid label.");
            if (string.IsNullOrEmpty(directory))
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) throw new IOException("No local application data directory.");
                directory = Path.Combine(local, "AI Activity", "jobs");
            }
            directory = PrepareDirectory(directory);
            string a = Session(codex), b = Session(claude);
            // Nested agents may carry IDs for both providers. Avoid guessing.
            string provider = a != "" && b == "" ? "codex" : b != "" && a == "" ? "claude" : "";
            string id = provider == "codex" ? a : provider == "claude" ? b : "";
            using (Process self = Process.GetCurrentProcess())
            {
                long started = new DateTimeOffset(self.StartTime).ToUnixTimeMilliseconds();
                long since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                string escaped = label.Replace("\\", "\\\\").Replace("\"", "\\\"");
                string json = string.Format(CultureInfo.InvariantCulture,
                    "{{\"pid\":{0},\"started\":{1},\"since\":{2},\"label\":\"{3}\"," +
                    "\"state\":\"running\",\"provider\":\"{4}\",\"session\":\"{5}\"}}",
                    self.Id, started, since, escaped, provider, id);
                var data = new UTF8Encoding(false, true).GetBytes(json);
                string path = Path.Combine(directory, self.Id.ToString(CultureInfo.InvariantCulture) + ".json");
                // Exclusive creation protects unrelated files. Windows closes the
                // handle and deletes its marker on both normal and abnormal exits.
                var marker = new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                    FileShare.Read | FileShare.Delete, 4096, FileOptions.DeleteOnClose);
                try
                {
                    marker.Write(data, 0, data.Length);
                    marker.Flush();
                    return marker;
                }
                catch { marker.Dispose(); throw; }
            }
        }

        internal static int Run(string[] args, string directory, string codex, string claude)
        {
            try
            {
                string exe = Resolve(args[2], Environment.GetEnvironmentVariable("PATH"));
                if (exe == null)
                {
                    Console.Error.WriteLine("AITrack: executable not found. Specify an .exe or its full path.");
                    return 127;
                }
                FileStream marker = null;
                try { marker = OpenMarker(directory, args[0], codex, claude); }
                catch (Exception)
                {
                    Console.Error.WriteLine("AITrack: monitoring unavailable. Running the command anyway.");
                }
                using (marker)
                using (Process child = Process.Start(new ProcessStartInfo(exe, Arguments(args, 3))
                {
                    UseShellExecute = false
                }))
                {
                    if (child == null) return 126;
                    child.WaitForExit();
                    return child.ExitCode;
                }
            }
            catch (Exception e)
            {
                if (!(e is Win32Exception || e is IOException || e is ArgumentException ||
                      e is UnauthorizedAccessException || e is InvalidOperationException ||
                      e is NotSupportedException)) throw;
                Console.Error.WriteLine("AITrack: unable to run the executable.");
                return 126;
            }
        }
    }
}
