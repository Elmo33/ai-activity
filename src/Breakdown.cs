using System;
using System.Collections.Generic;
using System.Linq;

namespace ActivityHistory
{
    internal sealed class Slice
    {
        internal string Key, Title, Provider;
        internal bool Linked;
        internal double Ram, Cpu;
        internal double RamShare, CpuShare;
    }

    internal static class Breakdown
    {
        internal static List<Slice> Create(Sample sample, bool whole)
        {
            // Use one partition of the process tree. Adding sample.Apps here
            // would count linked workers again under their app names.
            var rows = new List<Slice>();
            foreach (var group in sample.Groups.Values.Where(g => g.Linked)
                .OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                rows.Add(new Slice {
                    Key = group.Key, Title = group.Title, Provider = group.Provider, Linked = true,
                    Ram = group.Total.Ram, Cpu = group.Total.Cpu
                });
            }

            var apps = sample.Groups.Values.Where(g => !g.Linked)
                .SelectMany(g => g.Workers).ToLookup(w => w.App);
            foreach (string app in Sample.Names)
            {
                if (!apps.Contains(app)) continue;
                var usage = new Usage();
                foreach (var worker in apps[app])
                    usage.Include(worker.Usage.Cpu, worker.Usage.Ram, double.NaN);
                rows.Add(new Slice {
                    Key = "app:" + app, Title = app == "Helpers" ? "Other AI tools" : app,
                    Provider = app == "Codex" || app == "Claude" ? "Shared" : "",
                    Ram = usage.Ram, Cpu = usage.Cpu
                });
            }

            double ram = rows.Where(r => !double.IsNaN(r.Ram)).Sum(r => r.Ram);
            double cpu = rows.Where(r => !double.IsNaN(r.Cpu)).Sum(r => r.Cpu);
            if (whole)
            {
                rows.Add(new Slice {
                    Key = "other", Title = "Other PC activity", Provider = "",
                    Ram = Math.Max(0, sample.PC.Ram - ram),
                    Cpu = Math.Max(0, sample.PC.Cpu - cpu)
                });
            }
            foreach (var row in rows)
            {
                row.RamShare = whole ? Share(row.Ram, ram, sample.PC.Ram, sample.Capacity)
                                     : Fraction(row.Ram, ram);
                row.CpuShare = whole ? Share(row.Cpu, cpu, sample.PC.Cpu, 100)
                                     : Fraction(row.Cpu, cpu);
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
