using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ActivityHistory {
    internal sealed class Frame {
        public readonly Sample Data;
        public readonly List<Job> Jobs;

        public Frame(Sample data, List<Job> jobs) {
            Data = data;
            Jobs = jobs;
        }
        public DateTime Time { get { return Data.Time; } }
        public Usage Read(string key) {
            if (key == null) return Data.Total;
            if (key == "pc") return Data.PC;
            Group group;
            Usage usage;
            if (Data.Groups.TryGetValue(key, out group)) return group.Total;
            return Data.Apps.TryGetValue(key, out usage) ? usage : new Usage();
        }
    }

    internal sealed class History {
        readonly List<Frame> frames = new List<Frame>();
        public void Add(Frame item) {
            if (frames.Count > 0 && frames.Last().Time >= item.Time) frames.Clear();
            frames.Add(item);
            frames.RemoveAll(x => x.Time < item.Time.AddMinutes(-15));
            if (frames.Count > 480) frames.RemoveRange(0, frames.Count - 480);
        }
        public Frame[] Range(int minutes) {
            if (frames.Count == 0) return new Frame[0];
            DateTime start = frames.Last().Time.AddMinutes(-minutes);
            return frames.Where(x => x.Time >= start).ToArray();
        }
        public static int Peak(Frame[] items, string key, int field) {
            int best = -1;
            double top = -1;
            for (int i = 0; i < items.Length; i++) {
                double v = items[i].Read(key).At(field);
                if (v >= top) { top = v; best = i; }
            }
            return best;
        }
        public static int Nearest(Frame[] frames, DateTime when) {
            int pos = 0;
            while (pos + 1 < frames.Length &&
                 Math.Abs((frames[pos+1].Time-when).Ticks) <= Math.Abs((frames[pos].Time-when).Ticks)) pos++;
            return pos;
        }
    }

    internal static class Format {
        public static readonly string[] Names = { "CPU", "GPU", "RAM", "App I/O" };
        public static string Num(double n, string pattern) { return n.ToString(pattern, CultureInfo.InvariantCulture); }
        public static string Size(double mib) {
            if (double.IsNaN(mib) || mib < 0) return "—";
            if (mib > 0 && mib < .5) return "<1 MiB";
            return mib >= 1024 ? Num(mib/1024, "0.00")+" GiB" : Num(mib,"0")+" MiB";
        }
        public static string Value(double v, int field) {
            if (double.IsNaN(v)) return "—";
            if (field == 2) return Size(v);
            if (field == 3) return Num(v, v < 1 ? "0.00" : "0.0")+" MiB/s";
            return Num(v,"0.#")+"%";
        }
        public static string Elapsed(TimeSpan t) {
            if (t.TotalSeconds < 0) return "0:00";
            return (int)t.TotalMinutes+":"+t.Seconds.ToString("00");
        }
    }

    // The lines stop across sleep or missing readings. Horizontal position is
    // wall time, so gaps stay visible and the cursor selects a real sample.
    internal sealed class Chart : FrameworkElement {
        Frame[] frames = new Frame[0];
        string key;
        int field, cursor;
        Brush color, grid;
        string[] groups;
        Func<string, Brush> shade;
        public Action<int> Selected;
        public bool Small;

        public Chart() {
            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                if (Selected == null) return;
                Focus(); CaptureMouse(); Choose(e.GetPosition(this).X);
            };
            MouseMove += delegate(object s, MouseEventArgs e) {
                if (IsMouseCaptured) Choose(e.GetPosition(this).X);
            };
            MouseLeftButtonUp += delegate { if (IsMouseCaptured) ReleaseMouseCapture(); };
            KeyDown += delegate(object s, KeyEventArgs e) {
                if (Selected == null || frames.Length == 0) return;
                switch(e.Key) {
                    case Key.Left: Selected(Math.Max(0,cursor-1)); break;
                    case Key.Right: Selected(Math.Min(cursor+1,frames.Length-1)); break;
                    case Key.Home: Selected(0); break;
                    case Key.End: Selected(frames.Length-1); break;
                    default: return;
                }
                e.Handled = true;
            };
            IsKeyboardFocusedChanged += delegate { InvalidateVisual(); };
        }

        void Choose(double x) {
            if (frames.Length == 0 || ActualWidth <= 0) return;
            var t = frames[0].Time.AddTicks((long)((frames.Last().Time - frames[0].Time).Ticks *
                Math.Min(1,Math.Max(0,x / ActualWidth))));
            Selected(History.Nearest(frames,t));
        }
        public void Plot(Frame[] values, int metric, string owner, Brush ink, Brush lines,
                         int index = -1, string[] layers = null, Func<string,Brush> palette = null) {
            frames=values; field=metric; key=owner; color=ink; grid=lines; cursor=index;
            groups=layers; shade=palette; InvalidateVisual();
        }
        double X(int i) {
            if (frames.Length < 2) return ActualWidth/2;
            return 2 + (ActualWidth-4) * (frames[i].Time - frames[0].Time).TotalSeconds /
                (frames.Last().Time - frames[0].Time).TotalSeconds;
        }

        protected override void OnRender(DrawingContext dc) {
            if (color == null || ActualHeight < 6 || ActualWidth < 6) return;
            var box = new Rect(RenderSize);
            dc.DrawRectangle(Brushes.Transparent,IsKeyboardFocused ? new Pen(color,1) : null,box);
            if (!Small) {
                for (int n=0;n<4;n++) {
                    double y=4+(ActualHeight-8)*n/3;
                    dc.DrawLine(new Pen(grid,1){DashStyle=DashStyles.Dash},new Point(0,y),new Point(ActualWidth,y));
                }
            }
            if (frames.Length==0) return;
            double[] values = frames.Select(x=>x.Read(key).At(field)).ToArray();
            double max = Math.Max(.001, values.Where(v=>!double.IsNaN(v)).DefaultIfEmpty(0).Max());
            double[] floor = new double[frames.Length];
            if (groups == null) {
                Layer(dc,floor,values,max,color,true);
            } else {
                // Additive layers apply only to private RAM. A missing group
                // contributes no pages, but a missing total breaks all layers.
                foreach (string k in groups) {
                    var top = new double[frames.Length];
                    for(int i=0;i<frames.Length;i++) {
                        Group g;
                        double ram=frames[i].Data.Groups.TryGetValue(k,out g)?g.Total.Ram:0;
                        top[i]=double.IsNaN(values[i])?double.NaN:floor[i]+(double.IsNaN(ram)?0:ram);
                    }
                    Layer(dc,floor,top,max,shade(k),false);
                    floor=top;
                }
            }
            if (cursor>=0 && cursor<frames.Length) {
                double x=X(cursor);
                dc.DrawLine(new Pen(color,2),new Point(x,1),new Point(x,ActualHeight-1));
                dc.DrawEllipse(color,null,new Point(x,5),4,4);
            }
        }
        void Layer(DrawingContext dc,double[] bottom,double[] top,double max,Brush ink,bool stroke) {
            var fill=ink.Clone();
            fill.Opacity=stroke ? .13 : .88;
            fill.Freeze();
            double h=ActualHeight-4, scale=(ActualHeight-9)/max;
            for(int i=0;i<top.Length;i++) {
                if (double.IsNaN(top[i])) continue;
                int start=i;
                while(i+1<top.Length && !double.IsNaN(top[i+1]) &&
                      (frames[i+1].Time-frames[i].Time).TotalSeconds<8) i++;
                if (start==i) {
                    if (stroke || top[i]>bottom[i])
                        dc.DrawEllipse(ink,null,new Point(X(i),h-scale*top[i]),2,2);
                    continue;
                }
                var shape=new StreamGeometry();
                using(var ctx=shape.Open()) {
                    ctx.BeginFigure(new Point(X(start),h-scale*top[start]),true,false);
                    for(int j=start+1;j<=i;j++) ctx.LineTo(new Point(X(j),h-scale*top[j]),stroke,true);
                    for(int j=i;j>=start;j--) ctx.LineTo(new Point(X(j),h-scale*bottom[j]),false,false);
                }
                shape.Freeze();
                dc.DrawGeometry(fill,stroke?new Pen(ink,Small?1.6:2):null,shape);
            }
        }
    }
}
