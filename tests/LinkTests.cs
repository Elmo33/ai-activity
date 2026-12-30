using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ActivityHistory
{
    internal static class LinkTests
    {
        const string Thread = "a0000000-1111-2222-3333-444455556666";
        const string Session = "b0000000-1111-2222-3333-444455557777";

        static void Check(bool passed, string message)
        {
            if (!passed) throw new Exception("Session discovery: " + message);
        }

        public static void Run()
        {
            Check(Links.ResumeId("\"C:\\Program Files\\Codex\\codex.exe\" resume " + Thread) == Thread,
                "quoted executable path");
            Check(Links.ResumeId("codex.exe exec resume \"" + Thread + "\"") == Thread, "non-interactive resume");
            Check(Links.ResumeId("codex.exe app-server resume " + Thread) == null, "shared backend");
            Check(Links.ResumeId("codex.exe exec \"please resume " + Thread + "\"") == null, "prompt text");
            Check(Links.ResumeId("codex.exe resume " + Thread + "-suffix") == null, "partial UUID");
            Check(Links.ResumeId("codex.exe resume --last") == null, "implicit ID");
            Check(!Links.LocalPath(@"\\host\share\jobs") && !Links.LocalPath("jobs"), "nonlocal roots");

            var json = new JavaScriptSerializer();
            string root = Path.Combine(Path.GetTempPath(), "activity-links-" + Guid.NewGuid().ToString("N"));
            string jobs = Path.Combine(root, "jobs"), sessions = Path.Combine(root, "sessions");
            string extra = Path.Combine(root, "external");
            var created = new HashSet<string>();
            Action<string, string> write = delegate(string path, string body)
            {
                created.Add(path);
                File.WriteAllText(path, body, new UTF8Encoding(false));
            };
            DateTime stamp = DateTime.UtcNow.AddSeconds(-5);
            long start = new DateTimeOffset(stamp).ToUnixTimeMilliseconds();
            var processes = new Dictionary<int, Links.ProcessStamp>();
            var discovery = new Links(root, root, root, delegate(int pid)
            {
                Links.ProcessStamp item;
                return processes.TryGetValue(pid, out item) ? item : null;
            });
            try
            {
                Directory.CreateDirectory(jobs);
                Directory.CreateDirectory(sessions);
                Directory.CreateDirectory(extra);
                write(Path.Combine(root, "session_index.jsonl"), "{malformed}\n" +
                    json.Serialize(new { id = Thread, thread_name = "Earlier" }) + "\n" +
                    json.Serialize(new { id = Thread, thread_name = "Check map" }));
                write(Path.Combine(root, "jobs-path.txt"), extra);
                write(Path.Combine(extra, "11.json"), json.Serialize(new {
                    pid = 11, started = start, since = start + 100, label = "Tests", state = "waiting",
                    provider = "codex", session = Thread
                }));
                write(Path.Combine(sessions, "12.json"), json.Serialize(new {
                    pid = 12, sessionId = Session, name = "Review\u202eUI", pidDomain = "win32:local",
                    procStart = stamp.ToFileTimeUtc().ToString(System.Globalization.CultureInfo.InvariantCulture)
                }));
                write(Path.Combine(jobs, "13.json"), json.Serialize(new {
                    pid = 13, started = start, since = start, label = "Bundle", state = "running",
                    provider = "claude", session = Session
                }));
                processes[11] = new Links.ProcessStamp { Name = "node", Start = stamp };
                processes[12] = new Links.ProcessStamp { Name = "claude", Start = stamp };
                processes[13] = new Links.ProcessStamp { Name = "aitrack", Start = stamp };
                var sample = discovery.Read();
                Check(sample.Jobs.Count == 2 && sample.Roots.Count == 3, "linked roots");
                Check(sample.Roots[11].Title == "Check map" && sample.Roots[11].StartedUtc == stamp,
                    "latest indexed title and actual process start");
                Check(sample.Jobs[1].State == "waiting" && sample.Jobs[1].Pid == 11, "queue and ordering");
                Check(sample.Roots[12].Key == sample.Roots[13].Key && !sample.Roots[12].IsJob &&
                    sample.Roots[13].IsJob && sample.Roots[13].Title == "Review UI", "Claude parent and job");

                processes[11].Start = stamp.AddSeconds(1);
                processes[12].Start = stamp.AddSeconds(-1);
                processes[13].Name = "unrelated";
                Check(discovery.Read().Roots.Count == 0, "recycled PIDs and unexpected executable");
                processes[11].Start = stamp.AddMinutes(-1);
                Check(discovery.Read().Jobs.Count == 0, "marker too far from process creation");
                processes[11].Start = stamp;
                write(Path.Combine(root, "jobs-path.txt"), extra + "\n" + root);
                Check(discovery.Read().Jobs.Count == 0, "multiple paths rejected");
                write(Path.Combine(root, "jobs-path.txt"), jobs);
                write(Path.Combine(jobs, "13.json"), "{bad");
                write(Path.Combine(jobs, "14.json"), json.Serialize(new {
                    pid = 11, started = start, since = start, label = "Tests", state = "running",
                    provider = "codex", session = Thread
                }));
                Check(discovery.Read().Roots.Count == 0, "bad JSON and mismatched filename");
                write(Path.Combine(jobs, "11.json"), json.Serialize(new {
                    pid = 11, started = start, since = start, label = "Tests", state = "running",
                    provider = "codex", session = ""
                }));
                Check(discovery.Read().Roots.Count == 0, "partial session metadata");
                write(Path.Combine(jobs, "11.json"), json.Serialize(new {
                    pid = 11, started = start, since = start, label = "Hidden\u202e", state = "running",
                    provider = "codex", session = Thread
                }));
                Check(discovery.Read().Roots.Count == 0, "control character in label");
                write(Path.Combine(jobs, "11.json"), json.Serialize(new {
                    pid = 11, started = start, since = start + 900000, label = "Tests", state = "running",
                    provider = "codex", session = Thread
                }));
                Check(discovery.Read().Roots.Count == 0, "future state timestamp");

                // Real wrapper format and delete-on-close file sharing.
                using (Process self = Process.GetCurrentProcess())
                {
                    processes[self.Id] = new Links.ProcessStamp { Name = "aitrack", Start = self.StartTime.ToUniversalTime() };
                    using (Track.OpenMarker(jobs, "Build", null, null))
                    {
                        sample = discovery.Read();
                        Check(sample.Jobs.Count == 1 && sample.Jobs[0].Key == "", "unlinked job and duplicate sources");
                    }
                    Check(discovery.Read().Jobs.Count == 0, "closed marker removed");
                    using (Track.OpenMarker(jobs, " Build ", Session, null))
                    {
                        sample = discovery.Read();
                        Check(sample.Roots[self.Id].Title.EndsWith("55557777"), "missing title fallback");
                        Check(sample.Jobs[0].Label == "Build", "trimmed wrapper label");
                    }
                }
            }
            finally
            {
                foreach (string file in created) File.Delete(file);
                foreach (string dir in new[] { extra, sessions, jobs, root })
                    if (Directory.Exists(dir)) Directory.Delete(dir);
            }
        }
    }
}
