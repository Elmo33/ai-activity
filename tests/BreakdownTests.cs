using System;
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

        static void Record(Sample s, string app, double ram, double cpu, string key = null)
        {
            var owner = new Collector.Owner { App = app };
            if (key != null)
                owner.Link = new Attribution { Key = key, Title = "Task " + key, Provider = "Codex" };
            Collector.Record(s, owner, s.Total.Count + 1, "worker", cpu, ram, 0);
        }

        internal static void Run()
        {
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
                "a,b,app:ChatGPT,app:Codex,app:Helpers,app:Local tasks,other",
                "consistent row order across apps, tasks and chats");
            Check(pc[0].Linked && pc[0].Title == "Task a" && pc[0].Provider == "Codex" &&
                pc[0].Ram == 2300 && pc[0].Cpu == 30, "chat includes its helpers");
            Check(!pc[3].Linked && pc[3].Ram == 600 && pc[3].Cpu == 9 &&
                pc[4].Title == "Other AI tools", "shared rows exclude linked workers");
            Check(pc.Last().Ram == 2000 && pc.Last().Cpu == 25 &&
                Near(pc.Sum(r => r.RamShare), .65) && Near(pc.Sum(r => r.CpuShare), .75),
                "free space stays outside the stack");
            var ai = Breakdown.Create(s, false);
            Check(ai.Count == pc.Count - 1 && ai.Sum(r => r.Ram) == s.Total.Ram &&
                ai.Sum(r => r.Cpu) == s.Total.Cpu && Near(ai[0].RamShare, 2300.0 / 4500) &&
                Near(ai[0].CpuShare, .6), "AI only includes every measurement once");

            s.PC.Ram = 4400;
            s.PC.Cpu = 48;
            pc = Breakdown.Create(s, true);
            Check(pc.Last().Ram == 0 && pc.Last().Cpu == 0 && Near(pc.Sum(r => r.RamShare), .44) &&
                Near(pc.Sum(r => r.CpuShare), .48) && Near(pc[0].CpuShare, .48 * .6) &&
                Near(pc[0].RamShare, .44 * ai[0].RamShare), "counter skew preserves proportions");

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
