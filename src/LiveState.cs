using System;
using System.Windows.Media;
using Microsoft.Win32;

namespace ActivityHistory
{
    internal sealed class LiveState
    {
        const string Settings = @"HKEY_CURRENT_USER\Software\AI Activity";
        const string Rows = "CollapsedRows";
        readonly Action<int> save;
        int collapsed;
        readonly DateTime started = DateTime.Now;
        DateTime? highSince;
        internal DateTime LastSuccess { get; private set; }
        internal bool GpuBusy { get; private set; }

        internal LiveState(bool persist)
            : this(persist ? new Func<object>(() => Registry.GetValue(Settings, Rows, 0)) : null,
                persist ? new Action<int>(mask => Registry.SetValue(Settings, Rows, mask, RegistryValueKind.DWord)) : null)
        {
        }

        internal LiveState(Func<object> read, Action<int> write)
        {
            save = write;
            if (read == null) return;
            try
            {
                object value = read();
                if (value is int && (int)value >= 0 && (int)value <= 15) collapsed = (int)value;
            }
            catch (Exception) { /* Default to expanded on restricted accounts. */ }
        }

        static int Bit(int index)
        {
            if (index < 0 || index > 3) throw new ArgumentOutOfRangeException("index");
            return 1 << index;
        }

        internal bool Collapsed(int index) { return (collapsed & Bit(index)) != 0; }

        internal void SetCollapsed(int index, bool value)
        {
            int bit = Bit(index);
            int next = value ? collapsed | bit : collapsed & ~bit;
            if (collapsed == next) return;
            collapsed = next;
            if (save == null) return;
            try { save(collapsed); }
            catch (Exception) { /* The choice remains active for this window. */ }
        }

        internal bool Delayed(DateTime now)
        {
            return (now - (LastSuccess == DateTime.MinValue ? started : LastSuccess)).TotalSeconds >= 8;
        }

        internal void Observe(Frame frame)
        {
            var pc = frame.Data.PC;
            bool success = pc.Count > 0;
            // A missed two-second poll or a clock reset breaks the continuous interval.
            if (!success || !(pc.Gpu > 90) || frame.Time <= LastSuccess ||
                (frame.Time - LastSuccess).TotalSeconds >= 4) highSince = null;
            if (success)
            {
                LastSuccess = frame.Time;
                if (pc.Gpu > 90 && highSince == null) highSince = frame.Time;
            }
            GpuBusy = highSince.HasValue && (frame.Time - highSince.Value).TotalSeconds >= 10;
        }

        static readonly string[] Dark = { "#22E2BA", "#FF993C", "#FFE35B", "#FF7865", "#99A4FF", "#DCA18E" };
        static readonly string[] Light = { "#007566", "#B35003", "#8D6700", "#C83316", "#485BD5", "#965548" };

        internal static Brush ChatColor(int id, bool dark)
        {
            Color color;
            if (id < Dark.Length)
                color = (Color)ColorConverter.ConvertFromString((dark ? Dark : Light)[id]);
            else
            {
                // Walk the six RGB hue sectors by the golden angle. The channel
                // bounds differ from the fixed app colors in both themes.
                double hue = (5.1 + (id - Dark.Length) * 2.2917960675) % 6;
                color = Color.FromRgb(Channel(hue, dark), Channel(hue + 4, dark), Channel(hue + 2, dark));
            }
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        static byte Channel(double hue, bool dark)
        {
            double strength = Math.Max(0, Math.Min(1, Math.Abs(hue % 6 - 3) - 1));
            // These colors also carry small text on normal, hovered and selected rows.
            return (byte)Math.Round(dark ? 159 + 86 * strength : 33 + 77 * strength);
        }
    }
}
