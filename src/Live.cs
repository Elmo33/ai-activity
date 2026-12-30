using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ActivityHistory {
    internal sealed partial class Desktop {
        // Keep the controls alive between samples. Hover, keyboard focus and
        // selection belong to an identity, even when its share changes.
        sealed class LiveRow {
            public string Key;
            public Button Button;
            public TextBlock Name, Memory, Cpu;
            public Run Title, Source;
            public Border MemoryPiece, CpuPiece;
        }

        readonly List<LiveRow> legend=new List<LiveRow>();
        readonly Grid memoryStrip=new Grid(), cpuStrip=new Grid();
        bool whole=true;
        string pinned, hover;
        TextBlock basis;
        double rowPad=9;

        void CreateOverview() {
            SetupStrip(memoryStrip,"MemoryBar");
            SetupStrip(cpuStrip,"CpuBar");
            var head=Split(1.65,1,1);
            basis=Label("",12,muted);
            Cell(head,0,basis);
            Right(head,1,Label("Memory",12,muted));
            Right(head,2,Label("CPU",12,muted));
            Find<Border>("LegendHead").Child=head;
            Find<Button>("WholeLaptop").Click+=delegate { Scale(true); };
            Find<Button>("AIOnly").Click+=delegate { Scale(false); };
            Scale(true);
        }

        void Scale(bool laptop) {
            whole=laptop;
            basis.Text=whole?"Share of laptop capacity":"Share of AI use";
            foreach(string name in new[]{"WholeLaptop","AIOnly"}) {
                var button=Find<Button>(name);
                bool active=whole==(name=="WholeLaptop");
                button.Foreground=active?ink:muted;
                button.Background=active?paper:Brushes.Transparent;
                button.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
                AutomationProperties.SetItemStatus(button,active?"Selected":"");
            }
            pinned=hover=null;
            if(series.Length>0) Overview(series.Last());
        }

        void SetupStrip(Grid strip,string name) {
            strip.Background=(Brush)win.Resources["Track"];
            strip.UseLayoutRounding=false;
            strip.SizeChanged+=delegate {
                strip.Clip=new RectangleGeometry(new Rect(strip.RenderSize),7,7);
            };
            Find<Border>(name).Child=strip;
        }

        void SizeOverview(double height) {
            // Shrink the gaps before requiring scrolling on smaller laptops.
            double size=Math.Max(0,Math.Min(1,(height-540)/400));
            double gap=Math.Round(7+23*size);
            foreach(var name in new[]{"MemoryBar","CpuBar"}) {
                var bar=Find<Border>(name);
                bar.Height=Math.Round(24+32*size);
                double spacing=Math.Round(4+8*size);
                bar.Margin=new Thickness(0,spacing,0,spacing);
            }
            Find<StackPanel>("Processor").Margin=new Thickness(0,gap,0,0);
            Find<Border>("LegendHead").Margin=new Thickness(0,gap,0,4);
            rowPad=Math.Round(3+12*size);
            foreach(var row in legend) row.Button.Padding=new Thickness(9,rowPad,9,rowPad);
        }

        static string Percent(double fraction) {
            if(double.IsNaN(fraction)) return "—";
            if(fraction>0 && fraction<.01) return "<1%";
            return Format.Num(fraction*100,"0")+"%";
        }
        static string Amount(double mib) {
            if(!(mib>=0)) return "—";
            double mb=mib*1048576/1000000;
            if(mb>0 && mb<1) return "<1 MB";
            return mb>=1000?Format.Num(mb/1000,"0.0")+" GB":Format.Num(mb,"0")+" MB";
        }

        void Captions(Sample s) {
            double mem=whole?s.PC.Ram:s.Total.Ram;
            double cpu=whole?s.PC.Cpu:s.Total.Cpu;
            bool ramKnown=mem>=0 && (!whole || s.Capacity>0);
            bool noApps=!whole && s.Total.Count==0 && s.PC.Count>0;
            Text("MemoryUsed").Text=noApps?"No AI apps detected":!ramKnown?"Memory unavailable":
                Amount(mem)+(whole?" used":" across AI apps");
            Text("MemoryFree").Text=whole && ramKnown?Amount(Math.Max(0,s.Capacity-mem))+" free":"";
            Text("CpuUsed").Text=noApps?"":!(cpu>=0)?"Waiting for CPU reading…":
                Percent(cpu/100)+(whole?" used":" of laptop CPU");
            Text("CpuFree").Text=whole && cpu>=0?Percent(1-cpu/100)+" free":"";
            AutomationProperties.SetName(memoryStrip,"Memory "+Text("MemoryUsed").Text+" "+Text("MemoryFree").Text);
            AutomationProperties.SetName(cpuStrip,"CPU "+Text("CpuUsed").Text+" "+Text("CpuFree").Text);
        }

        string LiveTitle(Frame frame,Group group) {
            if(masked || group.Key.Length<8 ||
                group.Title!=group.Provider+" · "+group.Key.Substring(group.Key.Length-8)) return Title(group);
            // A launcher label is more useful on Live than an ID suffix.
            var job=frame.Jobs.FirstOrDefault(x=>x.Key==group.Key);
            return job!=null ? job.Label : "Chat "+aliases[group.Key];
        }

        void Overview(Frame frame) {
            var sample=frame.Data;
            var parts=Breakdown.Create(sample,whole);
            Captions(sample);
            if(memoryStrip.ColumnDefinitions.Count==0 ||
                !parts.Select(x=>x.Key).SequenceEqual(legend.Select(x=>x.Key))) BuildLegend(parts);
            double memory=0,cpu=0;
            for(int i=0;i<parts.Count;i++) {
                var part=parts[i];
                var row=legend[i];
                string title=part.Linked?LiveTitle(frame,sample.Groups[part.Key]):part.Title;
                string source=part.Linked && masked?"":part.Provider;
                row.Title.Text=title;
                row.Source.Text=string.IsNullOrEmpty(source)?"":"  ·  "+source;
                row.Memory.Text=Percent(part.RamShare);
                row.Cpu.Text=Percent(part.CpuShare);
                string label=title+row.Source.Text;
                string detail=label+"   ·   "+Amount(part.Ram)+"   ·   "+Format.Value(part.Cpu,0)+" CPU";
                row.MemoryPiece.ToolTip=row.CpuPiece.ToolTip=row.Button.ToolTip=detail;
                AutomationProperties.SetName(row.Button,label+", memory "+row.Memory.Text+", CPU "+row.Cpu.Text);
                memory+=PartWidth(memoryStrip,i,part.RamShare);
                cpu+=PartWidth(cpuStrip,i,part.CpuShare);
            }
            PartWidth(memoryStrip,parts.Count,1-memory);
            PartWidth(cpuStrip,parts.Count,1-cpu);
            Highlight();
            ShowJobs(frame);
        }

        static double PartWidth(Grid strip,int index,double share) {
            // Last column is the unused capacity. Never give a tiny process
            // an artificial minimum width, or draw an unknown reading as load.
            double value=share>0?share:0;
            strip.ColumnDefinitions[index].Width=new GridLength(value,GridUnitType.Star);
            return value;
        }
        static Border Piece(Grid strip,Brush color) {
            strip.ColumnDefinitions.Add(new ColumnDefinition());
            var block=new Border { Background=color };
            Cell(strip,strip.ColumnDefinitions.Count-1,block);
            return block;
        }
        void BuildLegend(List<Slice> parts) {
            var panel=Find<StackPanel>("Legend");
            string focused=legend.Where(r=>r.Button.IsKeyboardFocused).Select(r=>r.Key).FirstOrDefault();
            if(!parts.Any(p=>p.Key==pinned)) pinned=null;
            hover=null;
            legend.Clear();
            panel.Children.Clear();
            foreach(var strip in new[]{memoryStrip,cpuStrip}) {
                strip.Children.Clear();
                strip.ColumnDefinitions.Clear();
            }
            foreach(var part in parts) {
                string key=part.Key;
                Brush hue=Shade(key);
                var row=new LiveRow {
                    Key=key, MemoryPiece=Piece(memoryStrip,hue), CpuPiece=Piece(cpuStrip,hue),
                    Name=Label("",14,key=="other"?muted:ink),
                    Title=new Run(), Source=new Run {Foreground=muted,FontSize=12},
                    Memory=Label("",12,muted), Cpu=Label("",12,muted)
                };
                row.Name.Inlines.Add(row.Title);
                row.Name.Inlines.Add(row.Source);
                var name=new DockPanel();
                name.Children.Add(new Border {Background=hue,Width=11,Height=11,CornerRadius=new CornerRadius(3),
                    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)});
                name.Children.Add(row.Name);
                var grid=Split(1.65,1,1);
                Cell(grid,0,name);
                Right(grid,1,row.Memory);
                Right(grid,2,row.Cpu);
                var button=ButtonFor("","",delegate {
                    pinned=pinned==key?null:key;
                    hover=null;
                    Highlight();
                });
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Content=grid;
                button.Tag=key;
                button.Padding=new Thickness(9,rowPad,9,rowPad);
                button.MouseEnter+=delegate { hover=key; Highlight(); };
                button.MouseLeave+=delegate { hover=null; Highlight(); };
                row.Button=button;
                if(key=="other" && legend.Count>0)
                    panel.Children.Add(new Border {Height=1,Background=rule,Margin=new Thickness(0,3,0,2)});
                panel.Children.Add(button);
                legend.Add(row);
                if(key==focused) button.Focus();
            }
            memoryStrip.ColumnDefinitions.Add(new ColumnDefinition());
            cpuStrip.ColumnDefinitions.Add(new ColumnDefinition());
        }
        void Highlight() {
            string focus=hover??pinned;
            foreach(var row in legend) {
                bool chosen=row.Key==pinned;
                row.MemoryPiece.Opacity=row.CpuPiece.Opacity=focus==null || row.Key==focus?1:.19;
                row.Button.Background=chosen?(Brush)win.Resources["Base"]:Brushes.Transparent;
                row.Name.FontWeight=chosen?FontWeights.SemiBold:FontWeights.Normal;
                AutomationProperties.SetItemStatus(row.Button,chosen?"Selected":"");
            }
        }

        void ShowJobs(Frame frame) {
            var jobs=frame.Jobs;
            int queued=jobs.Count(j=>j.State=="waiting");
            var first=jobs.OrderByDescending(j=>j.State=="waiting").ThenBy(j=>j.SinceUtc).FirstOrDefault();
            var text=Text("JobSummary");
            text.Foreground=Find<System.Windows.Shapes.Path>("Clock").Stroke=queued>0?amber:muted;
            if(first==null) {
                text.Text=frame.Data.PC.Count==0?"Windows counters unavailable. Retrying…":"No checks waiting";
            } else {
                Group group;
                string name=first.Key!=null && frame.Data.Groups.TryGetValue(first.Key,out group) && group.Linked
                    ? LiveTitle(frame,group) : masked?"Local task":first.Label;
                text.Text=name+(queued>0?"   ·   Waiting ":"   ·   Running ")+
                    Format.Elapsed(frame.Time.ToUniversalTime()-first.SinceUtc);
                if(queued>1) text.Text+="   ·   "+(queued-1)+" more waiting";
                if(jobs.Count>Math.Max(queued,1)) text.Text+="   ·   "+(jobs.Count-queued)+" running";
            }
            text.ToolTip=text.Text;
        }
    }
}
