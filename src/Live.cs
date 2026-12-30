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
            public TextBlock Name;
            public bool Nested, Primary;
            public Run Title, Source, Transfer;
            public TextBlock[] Values=new TextBlock[3];
            public Button[] Pieces=new Button[3];
            public double[] Shares=new double[3];
            public Slice Data;
        }
        readonly List<LiveRow> legend=new List<LiveRow>();
        bool whole=true;
        string pinned, hover;
        TextBlock basis;
        double rowPad=5;

        static Grid LegendGrid() { return Split(2.65,1.32,.79,.79); }
        void CreateOverview() {
            for(int i=0;i<4;i++) CreateResource(i);
            var head=LegendGrid();
            Cell(head,0,basis=Label("",12,muted,true));
            for(int i=0;i<3;i++) Right(head,i+1,Label(resourceNames[i],12,muted));
            Find<Border>("LegendHead").Child=head;
            Find<Button>("WholeLaptop").Click+=delegate { Scale(true); };
            Find<Button>("AIOnly").Click+=delegate { Scale(false); };
            var busy=Find<Button>("GpuBusy");
            busy.Foreground=Text("Delay").Foreground=amber;
            busy.Click+=delegate { field=1; Switch(1); };
            ApplyVisibility();
            Scale(true);
        }

        internal void ShowHealth(DateTime now) {
            var busy=Find<Button>("GpuBusy");
            var delay=Text("Delay");
            bool late=liveState.Delayed(now);
            delay.Visibility=late?Visibility.Visible:Visibility.Collapsed;
            delay.Text=!late?"":liveState.LastSuccess==DateTime.MinValue?"Waiting for Windows readings…":
                "Readings delayed  ·  Last update "+liveState.LastSuccess.ToString("HH:mm:ss");
            bool warn=!late && !liveState.Collapsed(2) && liveState.GpuBusy && series.Length>0;
            busy.Visibility=warn?Visibility.Visible:Visibility.Collapsed;
            busy.Content=warn?"GPU busy  ·  "+Percent(series.Last().Data.PC.Gpu/100)+"    ›  Apps":"";
        }

        void Scale(bool laptop) {
            whole=laptop;
            foreach(string name in new[]{"WholeLaptop","AIOnly"}) {
                var button=Find<Button>(name);
                bool active=whole==(name=="WholeLaptop");
                button.Foreground=active?paper:muted;
                button.Background=active?accent:Brushes.Transparent;
                // Keep the inverse label on its filled background while hovering.
                if(active) button.Resources["Hover"]=accent;
                else button.Resources.Remove("Hover");
                button.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
                AutomationProperties.SetItemStatus(button,active?"Selected":"");
            }
            pinned=hover=null;
            if(series.Length>0) Overview(series.Last());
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
            basis.Text=parts.Any(p=>p.Linked)?"Apps and chats":"Apps and background tools";
            if(resources[0].Track.ColumnDefinitions.Count==0 ||
                !parts.Select(x=>x.Key).SequenceEqual(legend.Select(x=>x.Key))) BuildLegend(parts);
            var sums=new double[3];
            for(int i=0;i<parts.Count;i++) {
                var part=parts[i];
                var row=legend[i];
                row.Data=part;
                row.Title.Text=part.Linked?LiveTitle(frame,sample.Groups[part.Key]):part.Title;
                var source=part.Linked && masked?"":part.Provider;
                row.Source.Text=string.IsNullOrEmpty(source)?"":"  ·  "+source;
                row.Shares[0]=part.RamShare;
                row.Shares[1]=part.CpuShare;
                row.Shares[2]=part.GpuShare;
                string detail=row.Title.Text+row.Source.Text;
                if(!liveState.Collapsed(0)) detail+="   ·   "+Amount(part.Ram);
                if(!liveState.Collapsed(1)) detail+="   ·   CPU "+Format.Value(part.Cpu,0);
                if(!liveState.Collapsed(2)) detail+="   ·   GPU "+Format.Value(part.Gpu,1);
                if(!liveState.Collapsed(3) && part.Io>=0)
                    detail+=Environment.NewLine+"App I/O including network   ·   "+Speed(part.Io);
                row.Button.ToolTip=detail;
                for(int k=0;k<3;k++) {
                    var value=row.Shares[k];
                    if(value>0) sums[k]+=value;
                    SetStar(resources[k].Track,Grid.GetColumn(row.Pieces[k]),value);
                    row.Pieces[k].ToolTip=detail;
                    AutomationProperties.SetName(row.Pieces[k],resourceNames[k]+", "+row.Title.Text+", "+Percent(value));
                }
            }
            // In whole-laptop mode the final slice is Other PC activity.
            // Reserve the column immediately before it for free capacity.
            int gap=whole?parts.Count-1:parts.Count;
            for(int k=0;k<3;k++) SetStar(resources[k].Track,gap,1-sums[k]);
            var recent=history.Range(1);
            for(int k=0;k<4;k++) ShowResource(k,sample,recent);
            Highlight();
            ShowJobs(frame);
            ShowHealth(isPreview?frame.Time:DateTime.Now);
        }

        void SelectRow(LiveRow row) {
            pinned=pinned==row.Key?null:row.Key;
            hover=null;
            Highlight();
            if(pinned!=null) row.Button.BringIntoView();
        }

        void BuildLegend(List<Slice> parts) {
            var panel=Find<StackPanel>("Legend");
            string focused=legend.Where(r=>r.Button.IsKeyboardFocused).Select(r=>r.Key).FirstOrDefault();
            if(!parts.Any(p=>p.Key==pinned)) pinned=null;
            hover=null;
            legend.Clear();
            panel.Children.Clear();
            for(int k=0;k<3;k++) {
                resources[k].Track.Children.Clear();
                resources[k].Track.ColumnDefinitions.Clear();
            }
            string priorFamily=null;
            bool hasParent=false;
            foreach(var part in parts) {
                string key=part.Key;
                string family=Breakdown.Family(part);
                bool primary=family!="" && key=="app:"+family;
                if(family!=priorFamily) hasParent=false;
                bool nested=hasParent && !primary;
                if(primary) hasParent=true;
                Brush hue=Shade(key);
                var row=new LiveRow {
                    Key=key, Primary=primary, Nested=nested,
                    Name=Label("",primary?15:nested?13:14,key=="other"?otherLabel:hue,!nested),
                    Title=new Run(), Source=new Run {Foreground=muted,FontSize=12,FontWeight=FontWeights.Normal},
                    Transfer=new Run {Foreground=muted,FontSize=12,FontWeight=FontWeights.Normal}
                };
                row.Name.Inlines.Add(row.Title);
                row.Name.Inlines.Add(row.Source);
                row.Name.Inlines.Add(row.Transfer);
                var name=new DockPanel {Margin=new Thickness(nested?22:0,0,0,0)};
                name.Children.Add(new Border {Background=hue,Width=nested?9:11,Height=nested?9:11,CornerRadius=new CornerRadius(3),
                    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)});
                name.Children.Add(row.Name);
                var grid=LegendGrid();
                Cell(grid,0,name);
                for(int k=0;k<3;k++) {
                    var strip=resources[k].Track;
                    strip.ColumnDefinitions.Add(new ColumnDefinition());
                    var piece=new Button {Style=(Style)win.Resources["SliceButton"],Background=hue};
                    piece.Click+=delegate {SelectRow(row);};
                    Cell(strip,key=="other"?legend.Count+1:legend.Count,piece);
                    row.Pieces[k]=piece;
                    Right(grid,k+1,row.Values[k]=Label("",12,primary?ink:muted,primary));
                }
                if(nested) Cell(grid,0,new Border {Width=1,Background=rule,HorizontalAlignment=HorizontalAlignment.Left,
                    Margin=new Thickness(5,0,0,0),IsHitTestVisible=false});
                FitColumns(grid);
                var button=ButtonFor("","",delegate {SelectRow(row);});
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Content=grid;
                button.Tag=key;
                button.Padding=new Thickness(9,rowPad,9,rowPad);
                button.MouseEnter+=delegate {hover=key; Highlight();};
                button.MouseLeave+=delegate {hover=null; Highlight();};
                row.Button=button;
                if(legend.Count>0 && (family!=priorFamily || key=="other"))
                    panel.Children.Add(new Border {Height=1,Background=rule});
                priorFamily=family;
                panel.Children.Add(button);
                legend.Add(row);
                if(key==focused) button.Focus();
            }
            for(int k=0;k<3;k++) resources[k].Track.ColumnDefinitions.Add(new ColumnDefinition());
        }
        void Highlight() {
            string focus=pinned??hover;
            foreach(var row in legend) {
                if(row.Data==null) continue;
                bool chosen=row.Key==pinned;
                bool active=row.Key==focus;
                row.Transfer.Text=chosen && !liveState.Collapsed(3) && row.Data.Io>=0?
                    "   ·   App I/O "+Speed(row.Data.Io):"";
                string label=row.Title.Text+row.Source.Text+row.Transfer.Text;
                for(int k=0;k<3;k++) {
                    row.Pieces[k].Opacity=focus==null || active?1:.19;
                    string value=Percent(row.Shares[k],chosen);
                    if(k==0 && chosen && row.Data.Ram>=0) value=Amount(row.Data.Ram,true)+"  ·  "+value;
                    row.Values[k].Text=value;
                    row.Values[k].Foreground=active || row.Primary?ink:muted;
                    if(!liveState.Collapsed(k)) label+=", "+resourceNames[k]+" "+value;
                }
                row.Button.Background=chosen?soft:Brushes.Transparent;
                row.Name.FontWeight=active?FontWeights.Bold:row.Nested?FontWeights.Normal:FontWeights.SemiBold;
                AutomationProperties.SetName(row.Button,label);
                AutomationProperties.SetItemStatus(row.Button,chosen?"Selected":"");
            }
        }

        string JobText(Frame frame,Job[] jobs,bool waiting) {
            if(jobs.Length==0) return "";
            var job=jobs[0];
            Group group;
            string name=waiting && job.Key!=null && frame.Data.Groups.TryGetValue(job.Key,out group) && group.Linked
                ? LiveTitle(frame,group) : masked?"Local task":job.Label;
            return (waiting?"◷  Waiting     ":"▶  Running     ")+name+"    "+Format.Elapsed(frame.Time.ToUniversalTime()-job.SinceUtc)+
                (jobs.Length>1?"   +"+(jobs.Length-1):"");
        }

        void ShowJobs(Frame frame) {
            var jobs=frame.Jobs.OrderBy(j=>j.SinceUtc);
            string waiting=JobText(frame,jobs.Where(j=>j.State=="waiting").ToArray(),true);
            string active=JobText(frame,jobs.Where(j=>j.State=="running").ToArray(),false);
            var left=Text("JobSummary");
            var right=Text("ActiveJob");
            left.Foreground=waiting!=""?amber:active!=""?accent:muted;
            left.Text=waiting!=""?waiting:active!=""?active:
                frame.Data.PC.Count==0?"Windows counters unavailable. Retrying…":"No checks waiting";
            right.Text=waiting!=""?active:"";
            right.Foreground=accent;
            left.ToolTip=left.Text;
            right.ToolTip=right.Text;
            Find<ColumnDefinition>("RunningColumn").Width=right.Text==""?new GridLength(0):new GridLength(1,GridUnitType.Star);
        }
    }
}
