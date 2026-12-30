using System;
using System.Collections.Generic;
using System.Linq;

namespace ActivityHistory
{
    internal static class BreakdownTests
    {
        static void Check(bool success, string message)
        {
            if (!success) throw new Exception("Breakdown: " + message);
        }

        static bool Near(double a, double b)
        {
            return Math.Abs(a - b) < 1e-10;
        }

        static void Record(Sample s, string app, double ram, double cpu, string key = null, string provider = "Codex")
        {
            var owner = new Collector.Owner { App = app };
            if (key != null)
                owner.Link = new Attribution { Key = key, Title = "Task " + key, Provider = provider };
            Collector.Record(s, owner, s.Total.Count + 1, "worker", cpu, ram, 0);
        }

        static void EngineAndIo()
        {
            var sample = new Sample();
            var shared = new Collector.Owner { App = "Codex" };
            var linked = new Collector.Owner { App = "Codex", Link = new Attribution { Key = "task", Provider = "Codex" } };
            var targets = new Dictionary<int, Usage[]> {
                { 1, Collector.Record(sample, linked, 1, "codex", 0, 100, 8) },
                { 2, Collector.Record(sample, shared, 2, "codex", 0, 100, 2) },
                { 3, Collector.Record(sample, shared, 3, "codex", 0, 100, 3) }
            };
            sample.PC.Io = 10;
            var missing = Breakdown.Create(sample, true);
            Check(missing.All(r => double.IsNaN(r.Gpu) && double.IsNaN(r.GpuShare)),
                "unknown engine counters stay unknown");
            Collector.Graphics(sample, targets, new Dictionary<string, double> {
                { "pid_1_luid_0_phys_0_eng_0_engtype_3D", 10 },
                { "pid_2_luid_0_phys_0_eng_0_engtype_3D", 30 },
                { "pid_3_luid_0_phys_0_eng_0_engtype_3D", 10 },
                { "pid_4_luid_0_phys_0_eng_0_engtype_3D", 30 },
                { "pid_1_luid_0_phys_0_eng_1_engtype_Copy", 65 }
            });
            var pc = Breakdown.Create(sample, true);
            Check(pc.Count == 3 && pc[0].Gpu == 10 && pc[1].Gpu == 40 && pc[2].Gpu == 30 &&
                Near(pc.Sum(r => r.GpuShare), .8), "one GPU engine without overlap");
            Check(pc[0].Io == 8 && pc[1].Io == 5 && double.IsNaN(pc[2].Io),
                "app I/O is never subtracted from physical disk throughput");
            var ai = Breakdown.Create(sample, false);
            Check(ai.Count == 2 && Near(ai[0].GpuShare, .2) && Near(ai[1].GpuShare, .8),
                "AI shares use contributions to the system engine, not independent peaks");
        }

        static void CompactOrder()
        {
            var s = new Sample { Capacity = 10000 };
            s.PC.Ram = 6500;
            s.PC.Cpu = 75;
            Record(s, "Helpers", 100, 1);
            Record(s, "Local tasks", 200, 1);
            Record(s, "Local tasks", 150, 2, "a", "Other");
            Record(s, "Claude", 850, 8, "claude-z", "Claude Code");
            Record(s, "Codex", 500, 7, "codex-z");
            Record(s, "Helpers", 300, 3, "claude-a", "Claude Code");
            Record(s, "Local tasks", 125, 4, "codex-a");
            var chats = Breakdown.Create(s, false);
            Check(string.Join(",", chats.Select(r => r.Key)) ==
                "codex-a,codex-z,claude-a,claude-z,a,app:Helpers,app:Local tasks",
                "chats without desktop apps keep their order and have no artificial parent readings");
            Record(s, "Claude", 600, 5);
            Record(s, "Codex", 250, 6);
            Record(s, "ChatGPT", 950, 7);
            foreach (bool whole in new[] { false, true })
            {
                var rows = Breakdown.Create(s, whole);
                Check(string.Join(",", rows.Select(r => r.Key)) ==
                    "app:ChatGPT,codex-a,codex-z,app:Codex,app:Claude,claude-a,claude-z,a,app:Helpers,app:Local tasks" +
                    (whole ? ",other" : ""), "stack and legend follow app and chat order in both scales");
                Check(rows.Take(4).All(r => Breakdown.Family(r) == "ChatGPT") &&
                    rows.Skip(4).Take(3).All(r => Breakdown.Family(r) == "Claude") &&
                    rows.Skip(7).All(r => Breakdown.Family(r) == ""),
                    "a linked worker follows its provider and unrelated tasks stay separate");
                Check(rows[0].Provider == "Shared" && rows[3].Provider == "Shared" && rows[4].Provider == "Shared" &&
                    rows[0].Ram == 950 && rows[3].Ram == 250 && rows[4].Ram == 600,
                    "shared readings exclude every linked worker");
                Check(rows.Where(r => r.Key != "other").Sum(r => r.Ram) == s.Total.Ram &&
                    rows.Where(r => r.Key != "other").Sum(r => r.Cpu) == s.Total.Cpu,
                    "grouped rows count each process once");
            }
        }

        internal static void Run()
        {
            EngineAndIo();
            CompactOrder();
            var s = new Sample { Capacity = 10000 };
            s.PC.Ram = 6500;
            s.PC.Cpu = 75;
            Record(s, "Helpers", 100, 1);
            Record(s, "Local tasks", 200, 1, "b");
            Record(s, "Codex", 500, 7);
            Record(s, "Codex", 2000, 20, "a");
            Record(s, "Helpers", 300, 10, "a");
            Record(s, "ChatGPT", 800, 4);
            Record(s, "Codex", 100, 2);
            Record(s, "Local tasks", 500, 5);
            var pc = Breakdown.Create(s, true);
            Check(string.Join(",", pc.Select(r => r.Key)) ==
                "app:ChatGPT,a,b,app:Codex,app:Helpers,app:Local tasks,other",
                "consistent row order across apps, tasks and chats");
            Check(pc[1].Linked && pc[1].Title == "Task a" && pc[1].Provider == "Codex" &&
                pc[1].Ram == 2300 && pc[1].Cpu == 30, "chat includes its helpers");
            Check(!pc[3].Linked && pc[3].Ram == 600 && pc[3].Cpu == 9 &&
                pc[4].Title == "Other AI tools", "shared rows exclude linked workers");
            Check(pc.Last().Ram == 2000 && pc.Last().Cpu == 25 &&
                Near(pc.Sum(r => r.RamShare), .65) && Near(pc.Sum(r => r.CpuShare), .75),
                "free space stays outside the stack");
            var ai = Breakdown.Create(s, false);
            Check(ai.Count == pc.Count - 1 && ai.Sum(r => r.Ram) == s.Total.Ram &&
                ai.Sum(r => r.Cpu) == s.Total.Cpu && Near(ai[1].RamShare, 2300.0 / 4500) &&
                Near(ai[1].CpuShare, .6), "AI only includes every measurement once");

            s.PC.Ram = 4400;
            s.PC.Cpu = 48;
            pc = Breakdown.Create(s, true);
            Check(pc.Last().Ram == 0 && pc.Last().Cpu == 0 && Near(pc.Sum(r => r.RamShare), .44) &&
                Near(pc.Sum(r => r.CpuShare), .48) && Near(pc[1].CpuShare, .48 * .6) &&
                Near(pc[1].RamShare, .44 * ai[1].RamShare), "counter skew preserves proportions");

            var empty = new Sample { Capacity = 2000 };
            empty.PC.Ram = 800;
            Check(Breakdown.Create(empty, false).Count == 0, "no invented AI activity");
            var other = Breakdown.Create(empty, true).Single();
            Check(Near(other.RamShare, .4) && double.IsNaN(other.CpuShare), "first system sample");
            Record(empty, "Claude", 0, double.NaN);
            var first = Breakdown.Create(empty, false).Single();
            Check(first.RamShare == 0 && double.IsNaN(first.CpuShare), "unknown differs from idle");
            empty.Capacity = 0;
            Check(Breakdown.Create(empty, true).All(r => double.IsNaN(r.RamShare)),
                "capacity unavailable");
        }
    }
}
