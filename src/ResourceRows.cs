using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ActivityHistory {
    // Fixed 0–100% scale and a real minute of wall time, even at startup.
    internal sealed class MinuteTrend : FrameworkElement {
        readonly Pen stroke;
        readonly int index;
        Frame[] samples=new Frame[0];
        internal MinuteTrend(int resource,Brush color) {
            index=resource;
            stroke=new Pen(color,1.5) {LineJoin=PenLineJoin.Round};
            stroke.Freeze();
        }
        internal void Plot(Frame[] recent) {
            samples=recent;
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc) {
            if(samples.Length<2 || ActualWidth<2 || ActualHeight<2) return;
            DateTime end=samples.Last().Time;
            Point last=new Point();
            DateTime previous=DateTime.MinValue;
            foreach(Frame f in samples) {
                var s=f.Data;
                double value=index==0?s.PC.Ram/s.Capacity:index==1?s.PC.Cpu/100:
                    index==2?s.PC.Gpu/100:s.DiskActive/100;
                if(!(value>=0) || double.IsInfinity(value)) { previous=DateTime.MinValue; continue; }
                double x=(ActualWidth-2)*(1-(end-f.Time).TotalSeconds/60);
                var pt=new Point(1+x,1+(1-Math.Min(1,value))*(ActualHeight-2));
                if((f.Time-previous).TotalSeconds<8) dc.DrawLine(stroke,last,pt);
                previous=f.Time;
                last=pt;
            }
        }
    }

    internal sealed partial class Desktop {
        sealed class ResourceRow {
            internal string Name;
            internal Button Toggle;
            internal Path Chevron;
            internal TextBlock Engine, Leader, Middle, End, Sum;
            internal Border Dot, Bar, OtherDot;
            internal StackPanel Body, Root;
            internal DockPanel Details;
            internal Grid Track, Underline, Captions;
            internal MinuteTrend Trend;
        }
        readonly ResourceRow[] resources=new ResourceRow[4];
        readonly string[] resourceNames={"Memory","CPU","GPU","Disk"};
        readonly string[] resourceIds={"Memory","Cpu","Gpu","Disk"};
        double pageHeight=716;

        T Named<T>(T control,string name) where T:FrameworkElement {
            control.Name=name;
            win.RegisterName(name,control);
            return control;
        }
        static void SetStar(Grid grid,int col,double fraction) {
            grid.ColumnDefinitions[col].Width=new GridLength(fraction>0?fraction:0,GridUnitType.Star);
        }
        static Brush Striped(Brush fill,Brush stripe,double opacity) {
            var group=new DrawingGroup();
            using(var dc=group.Open()) {
                dc.DrawRectangle(fill,null,new Rect(0,0,10,10));
                dc.PushOpacity(opacity);
                var pen=new Pen(stripe,3);
                // Continue both halves of each stripe across the tile edges.
                dc.DrawLine(pen,new Point(-3,8),new Point(8,-3));
                dc.DrawLine(pen,new Point(2,13),new Point(13,2));
                dc.Pop();
            }
            var brush=new DrawingBrush(group) {
                TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
                ViewboxUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,10,10),Viewbox=new Rect(0,0,10,10)
            };
            brush.Freeze();
            return brush;
        }

        void CreateResource(int k) {
            string id=resourceIds[k];
            var r=resources[k]=new ResourceRow {Name=resourceNames[k]};
            var panel=Find<StackPanel>("ResourcesPanel");
            panel.Children.Add(r.Root=new StackPanel());
            r.Toggle=Named(ButtonFor(r.Name,"",delegate {
                liveState.SetCollapsed(k,!liveState.Collapsed(k));
                ApplyVisibility();
                if(series.Length>0) Overview(series.Last());
            }),id+"Toggle");
            r.Toggle.Padding=new Thickness(3,0,4,0);
            r.Toggle.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var head=new DockPanel();
            r.Chevron=new Path {Stroke=ink,StrokeThickness=1.65,StrokeLineJoin=PenLineJoin.Round,
                VerticalAlignment=VerticalAlignment.Center,Width=11,Height=11,Margin=new Thickness(0,0,10,0)};
            head.Children.Add(r.Chevron);
            var name=Label(r.Name,16,ink,true);
            name.Margin=new Thickness(0,0,18,0); head.Children.Add(name);
            var more=r.Details=new DockPanel();
            var trend=r.Trend=new MinuteTrend(k,accent) {Width=116,Height=19,Margin=new Thickness(10,0,0,0)};
            DockPanel.SetDock(trend,Dock.Right);
            more.Children.Add(trend);
            var minute=Label("1 min",12,muted);
            DockPanel.SetDock(minute,Dock.Right);
            more.Children.Add(minute);
            more.Children.Add(r.Engine=Label("",12,muted));
            more.Children.Add(r.Dot=new Border {Width=10,Height=10,CornerRadius=new CornerRadius(3),
                Margin=new Thickness(8,0,7,0),VerticalAlignment=VerticalAlignment.Center});
            more.Children.Add(r.Leader=Named(Label("",13,ink,true),id+"Leader"));
            head.Children.Add(more);
            r.Toggle.Content=head;
            r.Root.Children.Add(r.Toggle);
            r.Root.Children.Add(r.Body=Named(new StackPanel(),id+"Body"));
            var strip=r.Track=new Grid { Background=(Brush)win.Resources["Track"],UseLayoutRounding=false };
            strip.SizeChanged+=delegate {strip.Clip=new RectangleGeometry(new Rect(strip.RenderSize),5,5);};
            r.Bar=Named(new Border {Child=strip},id+"Bar");
            r.Body.Children.Add(r.Bar);
            if(k==3) {
                strip.ColumnDefinitions.Add(new ColumnDefinition());
                strip.ColumnDefinitions.Add(new ColumnDefinition());
                Cell(strip,0,new Border {Background=Striped(drive,strip.Background,.23)});
                r.Dot.Visibility=Visibility.Collapsed;
            }
            r.Underline=Split(0,1);
            r.Underline.Height=2;
            r.Underline.Margin=new Thickness(0,2,0,0);
            Cell(r.Underline,0,new Border {Background=accent,CornerRadius=new CornerRadius(1)});
            r.Body.Children.Add(r.Underline);
            var captions=r.Captions=Split(1,1,1);
            Cell(captions,0,r.Sum=Named(Label("",12,k==3?drive:accent,true),id+"Sum"));
            Cell(captions,1,r.Middle=Named(Label("",12,muted),id+(k==3?"Used":"Free")));
            r.Middle.TextAlignment=TextAlignment.Center;
            r.End=Named(Label("",12,k==3?muted:otherLabel,k!=3),id+(k==3?"Free":"Other"));
            if(k==3) Right(captions,2,r.End);
            else {
                var other=new DockPanel {HorizontalAlignment=HorizontalAlignment.Right};
                r.OtherDot=new Border {Width=10,Height=10,Background=Shade("other"),CornerRadius=new CornerRadius(2),
                    Margin=new Thickness(0,0,5,0),VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
                other.Children.Add(r.OtherDot);
                other.Children.Add(r.End);
                Cell(captions,2,other);
            }
            r.Body.Children.Add(captions);
        }

        void ApplyVisibility() {
            for(int k=0;k<4;k++) {
                var r=resources[k];
                bool closed=liveState.Collapsed(k);
                r.Chevron.Data=Geometry.Parse(closed?"M3,0 L8,5 L3,10":"M0,3 L5,8 L10,3");
                r.Details.Visibility=r.Body.Visibility=closed?Visibility.Collapsed:Visibility.Visible;
                string hint=(closed?"Expand ":"Collapse ")+r.Name;
                AutomationProperties.SetName(r.Toggle,hint);
                AutomationProperties.SetItemStatus(r.Toggle,closed?"Collapsed":"Expanded");
                r.Toggle.ToolTip=hint;
            }
            Visibility show=liveState.Collapsed(0)&&liveState.Collapsed(1)&&liveState.Collapsed(2)
                ?Visibility.Collapsed:Visibility.Visible;
            Find<ScrollViewer>("LegendScroll").Visibility=Find<Border>("LegendHead").Visibility=show;
            FitColumns((Grid)Find<Border>("LegendHead").Child);
            foreach(var row in legend) FitColumns((Grid)row.Button.Content);
            SizeOverview(pageHeight);
        }
        void FitColumns(Grid grid) {
            for(int i=0;i<3;i++) {
                bool hidden=liveState.Collapsed(i);
                SetStar(grid,i+1,hidden?0:i==0?1.32:.79);
                grid.Children[i+1].Visibility=hidden?Visibility.Collapsed:Visibility.Visible;
            }
        }
        void SizeOverview(double height) {
            pageHeight=height;
            double size=Math.Max(0,Math.Min(1,(height-534)/250));
            int open=resources.Count(r=>r.Body.Visibility==Visibility.Visible);
            double extra=Math.Min(1,(4-open)*.5);
            double room=Math.Min(1,size+extra*.45);
            double gap=Math.Round(1+7*room);
            foreach(var r in resources) {
                r.Root.Margin=new Thickness(0,0,0,gap);
                r.Toggle.Height=Math.Round(21+7*room);
                r.Bar.Height=Math.Round(12+19*room);
                r.Bar.Margin=new Thickness(0,Math.Round(1+3*room),0,0);
            }
            Find<Border>("LegendHead").Padding=new Thickness(10,Math.Round(1+3*room),10,Math.Round(1+3*room));
            rowPad=Math.Round(1+5*size+extra*3);
            foreach(var row in legend) row.Button.Padding=new Thickness(9,rowPad,9,rowPad);
        }

        static string Percent(double fraction,bool precise=false) {
            if(!(fraction>=0)) return "—";
            if(fraction>0 && fraction<(precise?.0001:.01)) return precise?"<0.01%":"<1%";
            return Format.Num(fraction*100,precise?"0.##":"0")+"%";
        }
        static string Amount(double mib,bool precise=false) {
            if(!(mib>=0)) return "—";
            double mb=mib*1048576/1000000;
            if(mb>0 && mb<1) return "<1 MB";
            return mb>=1000?Format.Num(mb/1000,precise?"0.00":"0.0")+" GB":Format.Num(mb,"0")+" MB";
        }
        static string Speed(double mib) {
            if(!(mib>=0)) return "—";
            double value=mib*1048576/1000000;
            return (value>0 && value<.01?"<0.01":Format.Num(value,value<1?"0.##":"0.#"))+" MB/s";
        }

        void ShowResource(int k,Sample s,Frame[] recent) {
            var r=resources[k];
            if(liveState.Collapsed(k)) return;
            r.Trend.Plot(recent);
            if(k==3) {
                r.Engine.Text=string.IsNullOrEmpty(s.DiskName)?"Whole drive":s.DiskName+"  ·  Whole drive";
                double active=s.DiskActive/100;
                SetStar(r.Track,0,active);
                SetStar(r.Track,1,active>=0?1-active:1);
                r.Sum.Text=active>=0?Percent(active)+" active":"Drive activity unavailable";
                r.Middle.Text="Read  "+Speed(s.DiskRead);
                r.End.Text="Write  "+Speed(s.DiskWrite);
                r.Track.ToolTip="Physical drive activity for the busiest drive";
            } else {
                double cap=k==0?s.Capacity:100;
                double used=k==0?s.PC.Ram:k==1?s.PC.Cpu:s.PC.Gpu;
                double ai=k==0?s.Total.Ram:k==1?s.Total.Cpu:s.Total.OnEngine;
                bool noApps=s.Total.Count==0 && s.PC.Count>0;
                bool known=cap>0 && used>=0;
                double sum=0;
                LiveRow leader=null;
                foreach(var row in legend) {
                    if(row.Key=="other" || !(row.Shares[k]>0)) continue;
                    sum+=row.Shares[k];
                    if(leader==null || row.Shares[k]>leader.Shares[k]) leader=row;
                }
                SetStar(r.Underline,0,sum);
                SetStar(r.Underline,1,1-sum);
                string engine=k==2?s.GpuEngine:"";
                r.Engine.Text=leader==null?engine:(string.IsNullOrEmpty(engine)?"":engine+"  ·  ")+"Largest AI share";
                r.Dot.Visibility=leader==null?Visibility.Collapsed:Visibility.Visible;
                r.Dot.Background=r.Leader.Foreground=leader==null?ink:Shade(leader.Key);
                r.Leader.Text=leader==null?"":leader.Title.Text;
                r.Toggle.ToolTip=(leader==null?"":"Largest AI share   ·   "+leader.Title.Text+Environment.NewLine)+
                    (k==2?"Busiest GPU engine   ·   ":"")+"Collapse "+r.Name;
                if(noApps) ai=0;
                r.Sum.Text=ai>=0 && cap>0 && (!whole || known)?
                    "AI  "+Percent(whole?sum:ai/cap)+(k==0?"  ·  "+Amount(ai):""):"AI  —";
                double free=known?Math.Max(0,1-used/cap):0;
                var other=whole?legend.Last():null;
                double share=other==null?double.NaN:other.Shares[k];
                bool showOther=whole && known && share>=0;
                r.Middle.Text=!whole && noApps?"No AI apps detected":
                    !known?r.Name+" unavailable":whole?(k==0?Amount(free*cap):Percent(free))+" free":
                    ai==0?"No AI activity":k==2?"Share of GPU use by AI":"Share of "+r.Name+" use by AI";
                r.Middle.ToolTip=whole && known?(k==0?Amount(used):Percent(used/cap))+" used":null;
                r.OtherDot.Visibility=showOther?Visibility.Visible:Visibility.Collapsed;
                r.End.Text=showOther?"Other PC activity  "+Percent(share)+(k==0?"  ·  "+Amount(other.Data.Ram):""):"";
                // Follow the free space without letting labels overlap on narrow windows.
                double center=showOther?Math.Max(.32,Math.Min(.68,sum+free/2)):.5;
                double half=showOther?.08:1.0/6;
                SetStar(r.Captions,0,center-half);
                SetStar(r.Captions,1,half*2);
                SetStar(r.Captions,2,1-center-half);
            }
            AutomationProperties.SetName(r.Track,r.Name+"  "+r.Sum.Text+"  "+r.Middle.Text+"  "+r.End.Text);
        }
    }
}
