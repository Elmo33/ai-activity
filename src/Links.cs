using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ActivityHistory
{
    internal sealed class Attribution
    {
        public string Key, Title, Provider;
        public bool IsJob;
        public DateTime StartedUtc;
    }

    internal sealed class Job
    {
        public string Label, State, Key;
        public DateTime SinceUtc;
        public int Pid;
    }

    internal sealed class Snapshot
    {
        public readonly Dictionary<int, Attribution> Roots = new Dictionary<int, Attribution>();
        public readonly List<Job> Jobs = new List<Job>();
    }

    // Only the sampler thread owns this object. Cache launch identifiers, never
    // command lines. Threads in the desktop app server have no individual PID.
    internal sealed class Links
    {
        internal sealed class ProcessStamp
        {
            public string Name;
            public DateTime Start;
        }

        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly Regex Resume = new Regex(
            "^\\s*(?:\"[^\"]*\"|\\S+)\\s+(?:exec\\s+)?resume\\s+(?:\"(?<id>[a-fA-F0-9-]{36})\"|(?<id>[a-fA-F0-9-]{36}))(?=\\s|$)",
            RegexOptions.CultureInvariant);
        readonly JavaScriptSerializer json = new JavaScriptSerializer { RecursionLimit = 12 };
        readonly string home, codex, claude;
        readonly Func<int, ProcessStamp> lookup;
        readonly int osSession;
        readonly Dictionary<int, Attribution> launches = new Dictionary<int, Attribution>();
        readonly Dictionary<string, string> titles = new Dictionary<string, string>();
        DateTime scanned, indexed;

        public Links() : this(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AI Activity"),
            ConfigRoot("CODEX_HOME", ".codex"), ConfigRoot("CLAUDE_CONFIG_DIR", ".claude"), null)
        {
        }

        internal Links(string home, string codex, string claude, Func<int, ProcessStamp> lookup)
        {
            this.home = home;
            this.codex = codex;
            this.claude = claude;
            using (Process self = Process.GetCurrentProcess()) osSession = self.SessionId;
            this.lookup = lookup ?? LocalProcess;
            if (lookup != null) scanned = DateTime.MaxValue; // Synthetic process source.
        }

        static string ConfigRoot(string variable, string folder)
        {
            string path = Environment.GetEnvironmentVariable(variable);
            if (String.IsNullOrWhiteSpace(path))
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folder);
            return path.IndexOfAny(Path.GetInvalidPathChars()) < 0 ? path : "";
        }

        ProcessStamp LocalProcess(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (p.SessionId != osSession || p.HasExited) return null;
                    return new ProcessStamp { Name = p.ProcessName.ToLowerInvariant(), Start = p.StartTime.ToUniversalTime() };
                }
            }
            catch (Exception) { return null; } // Protected process or raced with exit.
        }

        // Also check intermediate components. A redirected jobs directory must
        // never turn local monitoring into a network request.
        internal static bool LocalPath(string path)
        {
            if (String.IsNullOrEmpty(path) || !Regex.IsMatch(path, @"^[A-Za-z]:[\\/]") ||
                path.IndexOf(':', 2) >= 0 || path.IndexOfAny(new[] {'\r', '\n'}) >= 0) return false;
            try
            {
                string full = Path.GetFullPath(path);
                string part = Path.GetPathRoot(full);
                if (new DriveInfo(part).DriveType != DriveType.Fixed) return false;
                foreach (string component in full.Substring(part.Length).Split('\\'))
                {
                    if (component.Length == 0) continue;
                    part = Path.Combine(part, component);
                    if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) return false;
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        static string ReadFile(string path, int limit)
        {
            if (!LocalPath(path)) return null;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                long n = file.Length;
                if (n <= 0 || n > limit) return null;
                byte[] bytes = new byte[(int)n];
                int read = 0;
                while (read < bytes.Length)
                {
                    int count = file.Read(bytes, read, bytes.Length - read);
                    if (count == 0) return null;
                    read += count;
                }
                return Utf8.GetString(bytes).TrimStart('\uFEFF');
            }
        }

        static string Field(Dictionary<string, object> data, string key)
        {
            object value;
            return data.TryGetValue(key, out value) ? value as string : null;
        }

        static long Number(Dictionary<string, object> data, string key)
        {
            object value;
            long number;
            return data.TryGetValue(key, out value) &&
                Int64.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.None,
                    CultureInfo.InvariantCulture, out number) ? number : -1;
        }

        static string Id(string value)
        {
            Guid id;
            return value != null && value.Length == 36 && Guid.TryParseExact(value, "D", out id) &&
                id != Guid.Empty ? id.ToString("D") : null;
        }

        static string Clean(string value, int limit)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            value = Regex.Replace(value, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]+", " ").Trim();
            if (value.Length == 0) return null;
            if (value.Length <= limit) return value;
            return value.Substring(0, Char.IsHighSurrogate(value[limit - 1]) ? limit - 1 : limit);
        }

        internal static string ResumeId(string command)
        {
            if (String.IsNullOrEmpty(command)) return null;
            Match match = Resume.Match(command);
            return match.Success ? Id(match.Groups["id"].Value) : null;
        }

        // Match only the initial command and a literal session ID. Never
        // extract IDs from prompts, paths, flags, or an app-server process.
        void ScanLaunches(DateTime now)
        {
            if (now < scanned) return;
            scanned = now.AddSeconds(10);
            launches.Clear();
            string query = "SELECT ProcessId,CreationDate,CommandLine FROM Win32_Process WHERE Name='codex.exe'" +
                " AND SessionId=" + osSession.ToString(CultureInfo.InvariantCulture) + " AND CommandLine LIKE '% resume %'";
            try
            {
                using (var search = new ManagementObjectSearcher(query))
                {
                    search.Options.Timeout = TimeSpan.FromSeconds(2);
                    using (var rows = search.Get())
                    {
                        foreach (ManagementObject row in rows)
                        using (row)
                        {
                            string id = ResumeId(row["CommandLine"] as string);
                            if (id == null) continue;
                            int pid = Convert.ToInt32(row["ProcessId"]);
                            ProcessStamp proc = lookup(pid);
                            if (proc == null || proc.Name != "codex") continue;
                            DateTime created = ManagementDateTimeConverter.ToDateTime((string)row["CreationDate"]).ToUniversalTime();
                            if (Math.Abs((created - proc.Start).TotalMilliseconds) > 1) continue;
                            launches[pid] = Link("codex", id, null, proc.Start, false);
                        }
                    }
                }
            }
            catch (Exception) { /* WMI is optional. Job markers still work. */ }
        }

        void IndexTitles()
        {
            try
            {
                string file = Path.Combine(codex, "session_index.jsonl");
                if (!LocalPath(file)) { titles.Clear(); indexed = DateTime.MinValue; return; }
                DateTime modified = File.GetLastWriteTimeUtc(file);
                if (modified == indexed) return;
                string content = ReadFile(file, 4 * 1024 * 1024);
                titles.Clear();
                indexed = modified;
                if (content == null) return;
                using (var reader = new StringReader(content))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Length > 8192) continue;
                        try
                        {
                            var item = json.Deserialize<Dictionary<string, object>>(line);
                            string id = Id(Field(item, "id"));
                            string title = Clean(Field(item, "thread_name"), 120);
                            if (id != null && title != null) titles[id] = title;
                        }
                        catch (Exception) { /* Incomplete or unrecognized index entry. */ }
                    }
                }
            }
            catch (Exception) { titles.Clear(); indexed = DateTime.MinValue; }
        }

        Attribution Link(string provider, string id, string name, DateTime start, bool job)
        {
            string key = "", display = "";
            if (id != null)
            {
                key = provider + ":" + id;
                display = provider == "codex" ? "Codex" : "Claude Code";
                if (provider == "codex") titles.TryGetValue(id, out name);
                if (String.IsNullOrEmpty(name)) name = display + " · " + id.Substring(id.Length - 8);
            }
            return new Attribution { Key = key, Title = name ?? "", Provider = display, StartedUtc = start, IsJob = job };
        }

        // Bounded scans and per-record isolation keep malformed, stale or
        // disappearing records from taking down the system counters.
        void ReadDirectory(string path, Action<int, Dictionary<string, object>> read)
        {
            if (!LocalPath(path)) return;
            try
            {
                int remaining = 512;
                foreach (string file in Directory.EnumerateFiles(path, "*.json"))
                {
                    if (--remaining < 0) break;
                    try
                    {
                        int pid;
                        if (!Int32.TryParse(Path.GetFileNameWithoutExtension(file), out pid) || pid <= 0 ||
                            Path.GetFileName(file) != pid.ToString(CultureInfo.InvariantCulture) + ".json") continue;
                        string content = ReadFile(file, 32768);
                        if (content == null) continue;
                        var data = json.Deserialize<Dictionary<string, object>>(content);
                        if (data != null && Number(data, "pid") == pid) read(pid, data);
                    }
                    catch (Exception) { /* Invalid metadata or process exited. */ }
                }
            }
            catch (Exception) { /* Directory missing or access restricted. */ }
        }

        public Snapshot Read()
        {
            var result = new Snapshot();
            DateTime now = DateTime.UtcNow;
            IndexTitles();
            ScanLaunches(now);
            foreach (var launch in launches)
            {
                ProcessStamp proc = lookup(launch.Key);
                if (proc != null && proc.Name == "codex" && proc.Start == launch.Value.StartedUtc)
                    result.Roots[launch.Key] = launch.Value;
            }

            var names = new Dictionary<string, string>();
            ReadDirectory(Path.Combine(claude, "sessions"), delegate(int pid, Dictionary<string, object> record)
            {
                string domain = Field(record, "pidDomain") ?? "";
                if (!Regex.IsMatch(domain, @"^win(?:32|dows)(:|$)")) return;
                string id = Id(Field(record, "sessionId"));
                long fileTime = Number(record, "procStart");
                if (id == null || fileTime <= 0) return;
                ProcessStamp proc = lookup(pid);
                if (proc == null || proc.Name != "claude" ||
                    Math.Abs((DateTime.FromFileTimeUtc(fileTime) - proc.Start).TotalMilliseconds) > 1) return;
                string title = Clean(Field(record, "name"), 120);
                names[id] = title;
                result.Roots[pid] = Link("claude", id, title, proc.Start, false);
            });

            Action<int, Dictionary<string, object>> addJob = delegate(int pid, Dictionary<string, object> record)
            {
                if (result.Roots.ContainsKey(pid)) return;
                string state = Field(record, "state");
                string label = Field(record, "label");
                if ((state != "waiting" && state != "running") || String.IsNullOrWhiteSpace(label) ||
                    label.Length > 60 || Regex.IsMatch(label, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]")) return;
                label = label.Trim();
                string provider = Field(record, "provider");
                string session = Field(record, "session");
                string id = Id(session);
                if (!((provider == "" && session == "") ||
                    ((provider == "claude" || provider == "codex") && id != null))) return;
                DateTime started = Epoch.AddMilliseconds(Number(record, "started"));
                DateTime since = Epoch.AddMilliseconds(Number(record, "since"));
                if (since < started || since > now.AddSeconds(1)) return;
                ProcessStamp proc = lookup(pid);
                if (proc == null || !(proc.Name == "aitrack" || proc.Name == "aiactivity" || proc.Name == "node") ||
                    proc.Start > started.AddMilliseconds(1) || proc.Start < started.AddSeconds(-30)) return;
                string title = null;
                if (provider == "claude") names.TryGetValue(id, out title);
                Attribution link = Link(provider, id, title, proc.Start, true);
                result.Roots[pid] = link;
                result.Jobs.Add(new Job { Label = label, State = state, Key = link.Key, SinceUtc = since, Pid = pid });
            };
            ReadDirectory(Path.Combine(home, "jobs"), addJob);
            try
            {
                string extra = ReadFile(Path.Combine(home, "jobs-path.txt"), 4096);
                if (!String.IsNullOrWhiteSpace(extra)) ReadDirectory(extra.Trim(), addJob);
            }
            catch (Exception) { /* Optional second task source is unavailable. */ }
            result.Jobs.Sort((a, b) => a.SinceUtc.CompareTo(b.SinceUtc));
            return result;
        }
    }
}
