using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace ActivityHistory
{
    internal static class LiveStateTests
    {
        static void Check(bool success, string message)
        {
            if (!success) throw new Exception("Live state: " + message);
        }

        static void Settings()
        {
            int stored = 0, writes = 0;
            Func<LiveState> open = () => new LiveState(() => stored, x => { stored = x; writes++; });
            var state = open();
            state.SetCollapsed(0, true);
            state.SetCollapsed(3, true);
            state.SetCollapsed(3, true);
            Check(stored == 9 && writes == 2, "independent settings, no redundant writes");
            state = open();
            Check(state.Collapsed(0) && !state.Collapsed(1) && !state.Collapsed(2) &&
                state.Collapsed(3), "choices survive reopening");
            state.SetCollapsed(0, false);
            Check(stored == 8 && open().Collapsed(3), "expanding leaves the other rows alone");
            stored = 255;
            Check(!open().Collapsed(0), "invalid settings fall back to expanded rows");
            state = new LiveState(() => { throw new UnauthorizedAccessException(); },
                x => { throw new UnauthorizedAccessException(); });
            Check(!state.Collapsed(2), "restricted settings start expanded");
            state.SetCollapsed(2, true);
            Check(state.Collapsed(2), "restricted settings still work for this session");
        }

        static Frame Reading(DateTime time, double gpu, bool valid = true)
        {
            var data = new Sample { Time = time };
            data.PC.Count = valid ? 100 : 0;
            data.PC.Gpu = gpu;
            return new Frame(data, new List<Job>());
        }

        static void Signals()
        {
            var state = new LiveState(false);
            var start = new DateTime(2026, 1, 1, 12, 0, 0);
            for (int i = 0; i <= 10; i += 2)
            {
                state.Observe(Reading(start.AddSeconds(i), 91));
                Check(state.GpuBusy == (i == 10), "wait for ten continuous seconds");
            }
            state.Observe(Reading(start.AddSeconds(12), 90));
            Check(!state.GpuBusy, "exactly 90% clears the warning");
            state.Observe(Reading(start.AddSeconds(14), 95));
            state.Observe(Reading(start.AddSeconds(16), double.NaN));
            for (int i = 18; i <= 26; i += 2) state.Observe(Reading(start.AddSeconds(i), 98));
            Check(!state.GpuBusy, "missing GPU reading restarts the interval");
            state.Observe(Reading(start.AddSeconds(30), 99));
            Check(!state.GpuBusy, "gap breaks continuity");
            for (int i = 32; i <= 40; i += 2) state.Observe(Reading(start.AddSeconds(i), 98));
            Check(state.GpuBusy, "warning returns after another continuous interval");
            state.Observe(Reading(start.AddSeconds(42), 98, false));
            Check(!state.GpuBusy && state.LastSuccess == start.AddSeconds(40) &&
                !state.Delayed(start.AddSeconds(47)) && state.Delayed(start.AddSeconds(48)),
                "failed poll cannot refresh the latest successful reading");
            state.Observe(Reading(start.AddSeconds(50), double.NaN));
            Check(!state.Delayed(start.AddSeconds(51)), "recovery without a GPU counter");
            state.Observe(Reading(start.AddSeconds(52), 99));
            state.Observe(Reading(start, 99));
            for (int i = 2; i <= 10; i += 2) state.Observe(Reading(start.AddSeconds(i), 99));
            Check(state.GpuBusy, "sampling recovers after backwards clock change");
        }

        internal static void Run()
        {
            Settings();
            Signals();
            foreach (bool dark in new[] { false, true })
            {
                foreach (var provider in new[] { null, "Codex", "Claude Code" })
                {
                    var colors = new HashSet<Color>();
                    for (int i = 0; i < 128; i++)
                    {
                        var brush = (SolidColorBrush)LiveState.ChatColor(i, dark, provider);
                        Check(brush.IsFrozen && colors.Add(brush.Color), "distinct stable chat colors");
                    }
                    if (provider == null)
                        Check(colors.Contains((Color)ColorConverter.ConvertFromString(dark ? "#22E2BA" : "#007566")),
                            "teal remains available for chats");
                }
            }
        }
    }
}
