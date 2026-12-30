using System;
using System.Collections.Generic;

namespace ActivityHistory
{
    // Missing counters stay unknown until there is a valid observation.
    internal sealed class Usage
    {
        internal int Count;
        internal double Cpu = double.NaN;
        internal double Gpu = double.NaN;
        internal double Ram = double.NaN;
        internal double Io = double.NaN;

        internal double At(int field)
        {
            switch (field)
            {
                case 0: return Cpu;
                case 1: return Gpu;
                case 2: return Ram;
                case 3: return Io;
                default: throw new ArgumentOutOfRangeException("field");
            }
        }

        static double Add(double current, double value)
        {
            if (double.IsNaN(value)) return current;
            return double.IsNaN(current) ? value : current + value;
        }

        internal void Include(double cpu, double ram, double io)
        {
            Count++;
            Cpu = Math.Min(100.0, Add(Cpu, cpu));
            Ram = Add(Ram, ram);
            Io = Add(Io, io);
        }
    }

    internal sealed class Worker
    {
        internal int Pid;
        internal string Name;
        internal string App;
        internal Usage Usage = new Usage();
    }

    internal sealed class Group
    {
        internal string Key;
        internal string Title;
        internal string Provider;
        internal bool Linked;
        internal Usage Total = new Usage();
        internal List<Worker> Workers = new List<Worker>();
    }

    internal sealed class Sample
    {
        internal static readonly string[] Names = { "ChatGPT", "Codex", "Claude", "Helpers", "Local tasks" };
        internal DateTime Time = DateTime.Now;
        internal double Capacity = double.NaN;
        internal Usage PC = new Usage();
        internal Usage Total = new Usage();

        // Apps and Groups are two separate views of the same processes.
        // Every tracked PID belongs to one app and one group per sample.
        internal Dictionary<string, Usage> Apps = new Dictionary<string, Usage>();
        internal Dictionary<string, Group> Groups = new Dictionary<string, Group>();

        internal Sample()
        {
            foreach (string name in Names) Apps.Add(name, new Usage());
        }
    }
}
