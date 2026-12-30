using System;
using System.Collections.Generic;
using System.Linq;

namespace ActivityHistory
{
    internal sealed class Slice
    {
        internal string Key, Title, Provider;
        internal bool Linked;
        internal double Ram, Cpu, Gpu, Io;
        internal double RamShare, CpuShare, GpuShare;
    }

    internal static class Breakdown
    {
        internal static string Family(Slice row)
        {
            // A linked chat belongs to its provider even when the worker is a helper.
            switch (row.Linked ? row.Provider : row.Key)
            {
                case "ChatGPT":
                case "Codex":
                case "app:ChatGPT":
                case "app:Codex": return "ChatGPT";
                case "Claude":
                case "Claude Code":
                case "app:Claude": return "Claude";
                default: return "";
            }
        }

        static int Position(Slice row)
        {
            switch (Family(row))
            {
                case "ChatGPT":
                    if (row.Linked) return 1;
                    return row.Key == "app:ChatGPT" ? 0 : 2;
                case "Claude": return row.Linked ? 4 : 3;
                default: return row.Linked ? 5 : 6;
            }
        }

        internal static List<Slice> Create(Sample sample, bool whole)
        {
            // Use one partition of the process tree. Adding sample.Apps here
            // would count linked workers again under their app names.
            var rows = new List<Slice>();
            foreach (var group in sample.Groups.Values.Where(g => g.Linked))
            {
                rows.Add(new Slice {
                    Key = group.Key, Title = group.Title, Provider = group.Provider, Linked = true,
                    Ram = group.Total.Ram, Cpu = group.Total.Cpu,
                    Gpu = group.Total.OnEngine, Io = group.Total.Io
                });
            }

            var apps = sample.Groups.Values.Where(g => !g.Linked)
                .SelectMany(g => g.Workers).ToLookup(w => w.App);
            foreach (string app in Sample.Names)
            {
                if (!apps.Contains(app)) continue;
                var usage = new Usage();
                foreach (var worker in apps[app])
                    usage.Include(worker.Usage.Cpu, worker.Usage.Ram, worker.Usage.Io, worker.Usage.OnEngine);
                var row = new Slice {
                    Key = "app:" + app, Title = app == "Helpers" ? "Other AI tools" : app,
                    Ram = usage.Ram, Cpu = usage.Cpu, Gpu = usage.OnEngine, Io = usage.Io
                };
                row.Provider = Family(row) == "" ? "" : "Shared";
                rows.Add(row);
            }

            // Use the same order for every stack and its legend, independent of load.
            rows = rows.OrderBy(Position).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
            double ram = rows.Where(r => !double.IsNaN(r.Ram)).Sum(r => r.Ram);
            double cpu = rows.Where(r => !double.IsNaN(r.Cpu)).Sum(r => r.Cpu);
            double gpu = rows.Where(r => !double.IsNaN(r.Gpu)).Sum(r => r.Gpu);
            if (whole)
            {
                rows.Add(new Slice {
                    Key = "other", Title = "Other PC activity", Provider = "",
                    Ram = Math.Max(0, sample.PC.Ram - ram),
                    Cpu = Math.Max(0, sample.PC.Cpu - cpu),
                    Gpu = Math.Max(0, sample.PC.OnEngine - gpu),
                    // Physical drive traffic and process I/O are different counters.
                    Io = double.NaN
                });
            }
            foreach (var row in rows)
            {
                row.RamShare = whole ? Share(row.Ram, ram, sample.PC.Ram, sample.Capacity)
                                     : Fraction(row.Ram, ram);
                row.CpuShare = whole ? Share(row.Cpu, cpu, sample.PC.Cpu, 100)
                                     : Fraction(row.Cpu, cpu);
                row.GpuShare = whole ? Share(row.Gpu, gpu, sample.PC.OnEngine, 100)
                                     : Fraction(row.Gpu, gpu);
            }
            return rows;
        }

        static double Fraction(double value, double total)
        {
            return value == 0 ? 0 : value / total;
        }

        static double Share(double value, double tracked, double used, double capacity)
        {
            if (!(capacity > 0) || !(used >= 0)) return double.NaN;
            // Windows takes independent measurements. When process readings
            // briefly exceed the system reading, preserve their proportions
            // within the used area and leave the measured free area intact.
            used = Math.Min(used, capacity);
            return tracked > used ? (value / tracked) * (used / capacity) : value / capacity;
        }
    }
}
