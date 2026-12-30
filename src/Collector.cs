using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ActivityHistory
{
    // One PDH query for all resources. This class uses process basenames
    // and IDs only. The caller supplies any verified chat and task links.
    internal sealed class Collector : IDisposable
    {
        const double MiB = 1048576.0;
        const uint Format = 0x200 | 0x8000; // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100
        const uint MoreData = 0x800007d2;
        readonly int monitor, session, cores;
        IntPtr query, ids, parents, ages, cpu, ram, io, engines, pcCpu, pcDisk;
        IntPtr diskIdle, diskRead, diskWrite;
        bool primed;

        [StructLayout(LayoutKind.Sequential)]
        struct Value { public uint Status; public double Number; }

        [StructLayout(LayoutKind.Sequential)]
        struct Entry { public IntPtr Name; public Value Data; }

        [StructLayout(LayoutKind.Sequential)]
        struct Memory
        {
            public uint Size, Load;
            public ulong Total, Available, Page, AvailablePage, Virtual, AvailableVirtual, Extended;
        }

        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref Memory data);

        [DllImport("kernel32.dll")]
        static extern bool ProcessIdToSessionId(int pid, out int sid);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhOpenQuery(string source, IntPtr context, out IntPtr q);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhAddEnglishCounter(IntPtr q, string path, IntPtr context, out IntPtr h);

        [DllImport("pdh.dll")]
        static extern uint PdhCollectQueryData(IntPtr q);

        [DllImport("pdh.dll")]
        static extern uint PdhCloseQuery(IntPtr q);

        [DllImport("pdh.dll")]
        static extern uint PdhGetFormattedCounterValue(IntPtr h, uint format, IntPtr type, out Value result);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhGetFormattedCounterArray(IntPtr h, uint format, ref uint bytes,
            out uint count, IntPtr data);

        internal Collector()
        {
            using (Process p = Process.GetCurrentProcess())
            {
                monitor = p.Id;
                session = p.SessionId;
            }

            cores = Math.Max(1, Environment.ProcessorCount);
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0)
            {
                query = IntPtr.Zero;
                return;
            }

            // V2 includes the PID in the instance name. On systems with only
            // the older counters the ID Process field still identifies each row.
            string prefix = @"\Process V2(*)\";
            ids = Add(prefix + "Process ID");
            if (ids == IntPtr.Zero)
            {
                prefix = @"\Process(*)\";
                ids = Add(prefix + "ID Process");
            }
            parents = Add(prefix + "Creating Process ID");
            ages = Add(prefix + "Elapsed Time");
            cpu = Add(prefix + "% Processor Time");
            ram = Add(prefix + "Working Set - Private");
            io = Add(prefix + "IO Data Bytes/sec");
            engines = Add(@"\GPU Engine(*)\Utilization Percentage");
            pcCpu = Add(@"\Processor(_Total)\% Processor Time");
            pcDisk = Add(@"\PhysicalDisk(_Total)\Disk Bytes/sec");
            diskIdle = Add(@"\PhysicalDisk(*)\% Idle Time");
            diskRead = Add(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
            diskWrite = Add(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
        }

        IntPtr Add(string path)
        {
            IntPtr h;
            return PdhAddEnglishCounter(query, path, IntPtr.Zero, out h) == 0 ? h : IntPtr.Zero;
        }

        static bool Valid(Value v)
        {
            return v.Status <= 1 && v.Number >= 0 && !double.IsInfinity(v.Number);
        }

        static double Single(IntPtr h)
        {
            Value value;
            if (h == IntPtr.Zero || PdhGetFormattedCounterValue(h, Format, IntPtr.Zero, out value) != 0)
                return double.NaN;
            return Valid(value) ? value.Number : double.NaN;
        }

        static readonly int EntrySize = Marshal.SizeOf(typeof(Entry));

        static Dictionary<string, double> Values(IntPtr h)
        {
            var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (h == IntPtr.Zero) return result;
            // Windows can add a new instance between sizing and filling the buffer.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                uint size = 0, count;
                if (PdhGetFormattedCounterArray(h, Format, ref size, out count, IntPtr.Zero) != MoreData ||
                    size == 0 || size > 64 * 1024 * 1024) break;

                IntPtr buffer = Marshal.AllocHGlobal((int)size);
                try
                {
                    uint code = PdhGetFormattedCounterArray(h, Format, ref size, out count, buffer);
                    if (code == MoreData) continue;
                    if (code != 0 || count > size / EntrySize) break;
                    for (int i = 0; i < count; i++)
                    {
                        var item = (Entry)Marshal.PtrToStructure(IntPtr.Add(buffer, i * EntrySize), typeof(Entry));
                        if (item.Name != IntPtr.Zero && Valid(item.Data))
                            result[Marshal.PtrToStringUni(item.Name)] = item.Data.Number;
                    }
                    break;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            return result;
        }

        internal sealed class Node
        {
            internal readonly string Name, Instance;
            internal readonly int Parent;
            internal readonly double Age;

            internal Node(string instance, int parent, double age)
            {
                Instance = instance;
                Parent = parent;
                Age = age;
                // Process V2 uses name:pid. Older counters use name#ordinal.
                int suffix = Math.Max(instance.LastIndexOf(':'), instance.LastIndexOf('#'));
                int number;
                string name = suffix > 0 && int.TryParse(instance.Substring(suffix + 1), out number)
                    ? instance.Substring(0, suffix) : instance;
                int slash = Math.Max(name.LastIndexOf('\\'), name.LastIndexOf('/'));
                if (slash >= 0) name = name.Substring(slash + 1);
                Name = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? name.Substring(0, name.Length - 4) : name;
            }
        }

        // Without an explicit task root, do not claim arbitrary applications
        // (e.g. the user's browser) launched from an assistant or a shell.
        static readonly HashSet<string> Workers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "node", "node_repl", "python", "python3", "pythonw", "deno", "bun", "uv", "uvx", "git", "rg",
            "cmd", "powershell", "pwsh", "bash", "sh", "conhost", "msedgewebview2", "webviewhost",
            "mcp-server", "esbuild", "npx", "npm", "ffmpeg", "ffprobe", "tsx", "tsc", "cargo", "rustc",
            "dotnet", "msbuild", "java", "javac", "go", "ruby", "php", "postgres", "pg_ctl", "psql"
        };

        static string Named(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "chatgpt":
                case "openai.chatgpt":
                    return "ChatGPT";
                case "codex":
                case "codex-cli":
                case "openai.codex":
                case "codex-x86_64-pc-windows-msvc":
                case "codex-aarch64-pc-windows-msvc":
                    return "Codex";
                case "claude":
                case "claude-code":
                case "claude desktop":
                case "anthropic.claude":
                    return "Claude";
                case "codex-code-mode-host":
                case "codex-windows-sandbox":
                case "codex-command-runner":
                case "codex-computer-use-swift":
                case "codex-windows-sandbox-service":
                    return "Helpers";
                default:
                    return null;
            }
        }

        internal sealed class Owner
        {
            internal string App;
            internal Attribution Link;
        }

        // Missing or stale links never transfer a chat's name to a new process.
        // Recheck identity after PDH samples, since discovery can run earlier.
        internal static Dictionary<int, Attribution> ActiveLinks(Dictionary<int, Attribution> links,
            Dictionary<int, Node> tree, int session)
        {
            var active = new Dictionary<int, Attribution>();
            if (links == null) return active;
            foreach (var pair in links)
            {
                if (!tree.ContainsKey(pair.Key) || pair.Value == null) continue;
                try
                {
                    using (var p = Process.GetProcessById(pair.Key))
                    {
                        DateTime start = pair.Value.StartedUtc;
                        if (p.SessionId == session && !p.HasExited &&
                            (start == default(DateTime) || p.StartTime.ToUniversalTime() == start))
                            active.Add(pair.Key, pair.Value);
                    }
                }
                catch (ArgumentException) { }         // The process has exited.
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }             // Access denied or process disappeared.
            }
            return active;
        }

        // The nearest explicit job determines the app bucket even when a nested
        // process has a familiar name. A job without its own identifier remains
        // unassigned instead of inheriting a guessed session.
        internal static Owner Resolve(int pid, Dictionary<int, Node> tree,
            Dictionary<int, Attribution> links, int self)
        {
            string app = null;
            Attribution link = null;
            bool allowed = true, child = false, job = false;
            Node node;
            for (int depth = 0; pid > 0 && depth < 128 && tree.TryGetValue(pid, out node); depth++)
            {
                if (pid == self) return null;
                Attribution match;
                if (!job && links != null && links.TryGetValue(pid, out match))
                {
                    if (match.IsJob)
                    {
                        app = "Local tasks";
                        link = match;
                        job = true;
                    }
                    else if (allowed && link == null)
                    {
                        link = match;
                    }
                }

                if (allowed)
                {
                    string named = Named(node.Name);
                    if (named != null)
                    {
                        if (app == null) app = child ? "Helpers" : named;
                        // An application launched by another application is not
                        // automatically part of the launcher's chat.
                        allowed = named == "Helpers";
                    }
                    else if (!Workers.Contains(node.Name)) allowed = false;
                }

                Node parent;
                if (node.Parent == pid || !tree.TryGetValue(node.Parent, out parent)) break;
                // The creating PID can point to an unrelated newer process.
                if (double.IsNaN(node.Age) || double.IsNaN(parent.Age) || parent.Age < node.Age) break;
                pid = node.Parent;
                child = true;
            }

            if (link != null && app == null) app = "Helpers";
            return app == null ? null : new Owner { App = app, Link = link };
        }

        static Group FindGroup(Sample sample, Owner owner)
        {
            Attribution link = owner.Link;
            bool linked = link != null && !string.IsNullOrWhiteSpace(link.Key) &&
                link.Key != "shared" && link.Key != "unassigned";
            bool shared = owner.App != "Helpers" && owner.App != "Local tasks" && link == null;
            string key = linked ? link.Key : shared ? "shared" : "unassigned";
            Group group;
            if (sample.Groups.TryGetValue(key, out group)) return group;
            group = new Group
            {
                Key = key,
                Linked = linked,
                Title = linked ? link.Title : shared ? "Shared apps" : "Unassigned",
                Provider = linked ? link.Provider : shared ? "Desktop and app server" : "No confirmed chat"
            };
            sample.Groups.Add(key, group);
            return group;
        }

        // GPU engine counters come last and need the same destinations as CPU
        // and RAM. Resolve the ownership of a given PID just once.
        internal static Usage[] Record(Sample sample, Owner owner, int pid, string name,
            double cpu, double ram, double io)
        {
            var group = FindGroup(sample, owner);
            var worker = new Worker { Pid = pid, Name = name, App = owner.App };
            group.Workers.Add(worker);
            var targets = new[] { sample.Total, sample.Apps[owner.App], group.Total, worker.Usage };
            foreach (Usage target in targets) target.Include(cpu, ram, io);
            return targets;
        }

        static double Lookup(Dictionary<string, double> map, string name)
        {
            double value;
            return map.TryGetValue(name, out value) ? value : double.NaN;
        }

        // A physical drive may have several volumes or no drive letter.
        // Only show a letter for a single volume. Never show a mount path.
        static string DiskLabel(string instance)
        {
            string[] parts = instance.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            uint number;
            if (parts.Length == 0 || !uint.TryParse(parts[0], NumberStyles.None,
                CultureInfo.InvariantCulture, out number)) return null;
            if (parts.Length == 2 && Regex.IsMatch(parts[1], @"\A[A-Za-z]:\z"))
                return parts[1].ToUpperInvariant();
            return "Disk " + number.ToString(CultureInfo.InvariantCulture);
        }

        internal static void Disk(Sample sample, Dictionary<string, double> idle,
            Dictionary<string, double> read, Dictionary<string, double> write)
        {
            string best = null;
            foreach (var pair in idle)
            {
                string label = DiskLabel(pair.Key);
                if (label == null || !(pair.Value >= 0) || double.IsInfinity(pair.Value)) continue;
                double active = Math.Max(0, 100 - pair.Value);
                if (best != null && (active < sample.DiskActive ||
                    (active == sample.DiskActive && string.CompareOrdinal(pair.Key, best) >= 0))) continue;
                best = pair.Key;
                sample.DiskName = label;
                sample.DiskActive = active;
            }
            if (best == null) return;
            sample.DiskRead = Lookup(read, best) / MiB;
            sample.DiskWrite = Lookup(write, best) / MiB;
        }

        // Sum work sharing the same GPU engine, then choose the busiest engine.
        // Taking max per PID or summing percentages across engines distorts totals.
        internal static void Graphics(Sample sample, Dictionary<int, Usage[]> targets,
            Dictionary<string, double> data)
        {
            var totals = new Dictionary<Usage, Dictionary<string, double>>();
            double peak = 0;
            string busiest = null;
            foreach (var entry in data)
            {
                string key = entry.Key;
                if (!key.StartsWith("pid_", StringComparison.OrdinalIgnoreCase)) continue;
                int end = key.IndexOf('_', 4), pid;
                int type = key.IndexOf("_engtype_", StringComparison.OrdinalIgnoreCase);
                if (end < 5 || type <= end || !int.TryParse(key.Substring(4, end - 4), out pid) ||
                    pid < 0 || !(entry.Value >= 0) || double.IsInfinity(entry.Value)) continue;
                string engine = key.Substring(end, type - end);
                double load = entry.Value > 0 ? Accumulate(totals, sample.PC, engine, entry.Value) : 0;
                if (load > peak || (load == peak && (busiest == null || string.CompareOrdinal(engine, busiest) < 0)))
                {
                    busiest = engine;
                    peak = load;
                    string kind = key.Substring(type + "_engtype_".Length);
                    sample.GpuEngine = Regex.IsMatch(kind, @"\A[A-Za-z0-9][A-Za-z0-9 _.-]{0,23}\z")
                        ? kind.Replace('_', ' ') : "";
                }
                if (entry.Value == 0) continue;
                Usage[] destinations;
                if (targets.TryGetValue(pid, out destinations))
                    foreach (Usage target in destinations)
                        Accumulate(totals, target, engine, entry.Value);
            }

            if (busiest == null) return;
            sample.PC.Gpu = sample.PC.OnEngine = Math.Min(100, peak);
            // Scale all contributors together if independent process counters
            // overshoot 100%, including the untracked portion of this engine.
            double scale = peak > 100 ? 100 / peak : 1;
            foreach (var destinations in targets.Values)
                foreach (Usage usage in destinations)
                {
                    if (double.IsNaN(usage.Gpu)) usage.Gpu = 0;
                    Dictionary<string, double> bins;
                    double contribution;
                    usage.OnEngine = totals.TryGetValue(usage, out bins) && bins.TryGetValue(busiest, out contribution)
                        ? contribution * scale : 0;
                }
        }

        static double Accumulate(Dictionary<Usage, Dictionary<string, double>> totals,
            Usage usage, string engine, double value)
        {
            Dictionary<string, double> bins;
            if (!totals.TryGetValue(usage, out bins))
                totals.Add(usage, bins = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase));
            double prior;
            bins.TryGetValue(engine, out prior);
            bins[engine] = prior + value;
            if (double.IsNaN(usage.Gpu) || usage.Gpu < bins[engine])
                usage.Gpu = Math.Min(100.0, bins[engine]);
            return bins[engine];
        }

        internal Sample Read(Dictionary<int, Attribution> links)
        {
            var sample = new Sample();
            var mem = new Memory { Size = (uint)Marshal.SizeOf(typeof(Memory)) };
            if (GlobalMemoryStatusEx(ref mem))
            {
                sample.Capacity = mem.Total / MiB;
                sample.PC.Ram = (mem.Total - mem.Available) / MiB;
            }
            if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0)
            {
                primed = false;
                return sample;
            }
            // Rate counters require consecutive valid observations.
            bool rates = primed;
            primed = true;
            if (rates)
            {
                sample.PC.Cpu = Math.Min(100.0, Single(pcCpu));
                sample.PC.Io = Single(pcDisk) / MiB;
                Disk(sample, Values(diskIdle), Values(diskRead), Values(diskWrite));
            }
            var parentIds = Values(parents);
            var lifetime = Values(ages);
            var tree = new Dictionary<int, Node>();
            foreach (var item in Values(ids))
            {
                if (item.Value <= 0 || item.Value > int.MaxValue) continue;
                double parent;
                parentIds.TryGetValue(item.Key, out parent);
                tree[(int)item.Value] = new Node(item.Key, (int)parent, Lookup(lifetime, item.Key));
            }
            sample.PC.Count = tree.Count;
            var active = ActiveLinks(links, tree, session);
            var targets = new Dictionary<int, Usage[]>();
            var cpuRates = rates ? Values(cpu) : null;
            var ioRates = rates ? Values(io) : null;
            var memory = Values(ram);
            foreach (var pair in tree)
            {
                Owner owner = Resolve(pair.Key, tree, active, monitor);
                int sid;
                if (owner == null || !ProcessIdToSessionId(pair.Key, out sid) || sid != session) continue;
                string key = pair.Value.Instance;
                double c = rates ? Lookup(cpuRates, key) / cores : double.NaN;
                double r = Lookup(memory, key) / MiB;
                double i = rates ? Lookup(ioRates, key) / MiB : double.NaN;
                targets.Add(pair.Key, Record(sample, owner, pair.Key, pair.Value.Name, c, r, i));
            }
            if (rates) Graphics(sample, targets, Values(engines));
            sample.Time = DateTime.Now;
            return sample;
        }

        public void Dispose()
        {
            if (query != IntPtr.Zero)
            {
                PdhCloseQuery(query);
                query = IntPtr.Zero;
            }
        }
    }
}
