using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Node = ActivityHistory.Collector.Node;

namespace ActivityHistory
{
    internal static class CollectorTests
    {
        static void Check(bool success, string message)
        {
            if (!success) throw new Exception("Collector: " + message);
        }

        static void Ownership()
        {
            var tree = new Dictionary<int, Node>
            {
                { 1, new Node("ChatGPT:1", 0, 100) },
                { 2, new Node("codex.exe:2", 1, 90) },
                { 3, new Node("codex-code-mode-host:3", 2, 80) },
                { 4, new Node("node:4", 3, 70) },
                { 5, new Node("CLAUDE#1", 0, 20) },
                { 6, new Node("claude:6", 5, 15) },
                { 7, new Node("python:7", 6, 10) },
                { 8, new Node("chrome:8", 2, 8) },
                { 9, new Node("cmd:9", 8, 5) },
                { 10, new Node("monitor:10", 2, 60) },
                { 11, new Node("codex:11", 10, 40) },
                { 12, new Node("python:12", 2, 500) },
                { 13, new Node("AITrack:13", 2, 8) },
                { 14, new Node("chrome:14", 13, 3) },
                { 15, new Node("claude:15", 14, 1) },
                { 16, new Node("node:16", 0, 10) },
                { 17, new Node("node:17", 2, double.NaN) },
                { 18, new Node("codex-unrelated:18", 0, 10) },
                { 19, new Node("cmd:19", 2, 1) },
                { 20, new Node("Claude:20", 2, 2) },
                { 21, new Node("pwsh:21", 20, 1) }
            };
            var links = new Dictionary<int, Attribution>
            {
                { 2, new Attribution { Key = "chat1" } },
                { 6, new Attribution { Key = "chat2" } },
                { 13, new Attribution { Key = "chat3", IsJob = true } },
                { 19, new Attribution { Key = "", IsJob = true } }
            };
            string[] expected =
            {
                null, "ChatGPT", "Codex", "Helpers", "Helpers", "Claude", "Claude", "Helpers",
                null, null, null, null, null, "Local tasks", "Local tasks", "Local tasks",
                null, null, null, "Local tasks", "Claude", "Helpers"
            };
            var sample = new Sample();
            for (int i = 1; i < expected.Length; i++)
            {
                var owner = Collector.Resolve(i, tree, links, 10);
                Check((owner == null ? null : owner.App) == expected[i], "app for process " + i);
                if (owner != null) Collector.Record(sample, owner, i, tree[i].Name, 0, i, 0);
            }

            Check(sample.Groups["chat1"].Total.Ram == 9, "include explicit Codex worker chain");
            Check(sample.Groups["chat2"].Total.Ram == 13, "include Claude Code worker chain");
            Check(sample.Groups["chat3"].Total.Ram == 42, "prefer task over the parent chat");
            Check(sample.Groups["shared"].Total.Ram == 26, "keep independent primary apps separate");
            Check(sample.Groups["unassigned"].Total.Ram == 40, "unlinked workers and tasks");
            Check(!sample.Groups["unassigned"].Linked && !sample.Groups["shared"].Linked,
                "unknown memory cannot count as linked");
            Check(sample.Total.Ram == 130 && sample.Total.Count == 13, "count each process once");
            Check(sample.Apps.Values.Sum(x => x.Ram > 0 ? x.Ram : 0) == sample.Total.Ram &&
                sample.Groups.Values.Sum(x => x.Total.Ram) == sample.Total.Ram, "app and chat totals agree");
            Check(new Node(@"C:\tools\MyApp.exe:11", 1, 1).Name == "MyApp", "basename only");
        }

        static void Identity()
        {
            using (var me = Process.GetCurrentProcess())
            {
                var tree = new Dictionary<int, Node> { { me.Id, new Node("test", 0, 1) } };
                var stamp = new Attribution { Key = "chat1", StartedUtc = me.StartTime.ToUniversalTime() };
                var links = new Dictionary<int, Attribution> { { me.Id, stamp } };
                Check(Collector.ActiveLinks(links, tree, me.SessionId).Count == 1, "same process");
                Check(Collector.ActiveLinks(links, tree, -1).Count == 0, "another desktop session");
                stamp.StartedUtc = stamp.StartedUtc.AddSeconds(-1);
                Check(Collector.ActiveLinks(links, tree, me.SessionId).Count == 0, "recycled PID");
            }
        }

        static void Counters()
        {
            var sample = new Sample();
            var first = new Collector.Owner { App = "ChatGPT" };
            var second = new Collector.Owner
            {
                App = "Codex",
                Link = new Attribution { Key = "chat1", Title = "Example", Provider = "Codex" }
            };
            var targets = new Dictionary<int, Usage[]>
            {
                { 1, Collector.Record(sample, first, 1, "ChatGPT", double.NaN, 300, double.NaN) },
                { 2, Collector.Record(sample, second, 2, "codex", 5, 400, 1) },
                { 3, Collector.Record(sample, second, 3, "codex", 10, 50, 2) }
            };
            Check(double.IsNaN(sample.Apps["ChatGPT"].Cpu), "unavailable CPU differs from zero");
            Check(sample.Total.Cpu == 15 && sample.Total.Ram == 750 && sample.Total.Io == 3,
                "aggregate valid values only");
            Check(sample.Groups["chat1"].Total.Io == 3 && sample.Groups["chat1"].Workers.Count == 2,
                "workers in one chat aggregate together");
            Collector.Graphics(sample, targets, new Dictionary<string, double>());
            Check(double.IsNaN(sample.PC.Gpu) && double.IsNaN(sample.Total.Gpu), "unavailable GPU");
            Collector.Graphics(sample, targets, new Dictionary<string, double>
            {
                { "pid_1_luid_0_phys_0_eng_0_engtype_3D", 12 },
                { "pid_2_luid_0_phys_0_eng_0_engtype_3D", 15 },
                { "pid_3_luid_0_phys_0_eng_0_engtype_3D", 3 },
                { "pid_3_luid_0_phys_0_eng_1_engtype_Video", 25 },
                { "pid_9_luid_0_phys_0_eng_1_engtype_Video", 20 },
                { "pid_3_luid_1_phys_0_eng_1_engtype_Video", 10 },
                { "invalid", 100 }
            });
            Check(sample.PC.Gpu == 45 && sample.Total.Gpu == 30, "busiest engine across processes");
            Check(sample.Apps["Codex"].Gpu == 25 && double.IsNaN(sample.Apps["Claude"].Gpu),
                "engine aggregation and absent apps");
            var chat = sample.Groups["chat1"];
            Check(chat.Total.Gpu == 25 && chat.Workers[0].Usage.Gpu == 15 &&
                chat.Workers[1].Usage.Gpu == 25, "GPU use per chat and process");
        }

        internal static void Run()
        {
            Ownership();
            Identity();
            Counters();
        }
    }
}
