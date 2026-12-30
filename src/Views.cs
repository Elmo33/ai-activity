using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ActivityHistory {
    internal sealed partial class Desktop {
        static TextBlock Label(string s,double font,Brush color,bool weight=false) {
            return new TextBlock { Text=s,FontSize=font,Foreground=color,
                FontWeight=weight?FontWeights.SemiBold:FontWeights.Normal,
                VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis };
        }
        static Button ButtonFor(string name,string hint,Action act) {
            var b=new Button {ToolTip=hint,Margin=new Thickness(1,0,1,0)};
            AutomationProperties.SetName(b,name);
            b.Click+=delegate { act(); };
            return b;
        }
        static void Cell(Grid grid,int col,FrameworkElement child) {
            Grid.SetColumn(child,col);
            grid.Children.Add(child);
        }
        static Grid Split(params double[] widths) {
            var g=new Grid();
            foreach(double size in widths)
                g.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(size,GridUnitType.Star)});
            return g;
        }
        void Mark(Button b,bool active) {
            b.Background=active?soft:Brushes.Transparent;
            b.Foreground=active?accent:muted;
            b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
        }
        void CreateMeters() {
            foreach(int i in new[]{2,0,1,3}) {
                int k=i;
                string name=(i==3?"":"AI ")+Format.Names[i];
                var b=ButtonFor(name,details[i],delegate { field=k; Render(); });
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.Padding=new Thickness(12,1,12,1);
                var content=new StackPanel();
                content.Children.Add(Label(name,13,muted));
                var tile=Split(1.3,1);
                tile.Height=43;
                totals[i]=Label("—",23,ink,true);
                Cell(tile,0,totals[i]);
                sparks[i]=new Chart { Small=true,Height=34 };
                Cell(tile,1,sparks[i]);
                content.Children.Add(tile);
                system[i]=Label("",12,muted);
                content.Children.Add(system[i]);
                b.Content=content;
                Find<UniformGrid>("Metrics").Children.Add(b);
            }
        }
        void ShowMeters(Frame last) {
            Brush[] colors={palette[1],palette[3],palette[0],amber};
            for(int i=0;i<4;i++) {
                string v=Format.Value(last.Data.Total.At(i),i);
                totals[i].Text=v;
                totals[i].FontSize=v.Length>10?15:v.Length>8?18:22;
                totals[i].Foreground=i==field?accent:ink;
                system[i].Text=i==2?Format.Size(last.Data.Capacity-last.Data.PC.Ram)+" available on PC":
                    (i==3?"PC disk  ·  ":"Whole PC  ·  ")+Format.Value(last.Data.PC.At(i),i);
                sparks[i].Plot(series,i,null,colors[i],rule);
            }
        }

        string Title(Group g) {
            int id;
            if(masked && g.Linked) return g.Provider+" chat "+(aliases.TryGetValue(g.Key,out id)?id.ToString():"");
            return g.Title;
        }
        Brush Shade(string key) {
            Brush result;
            return shades.TryGetValue(key,out result)?result:accent;
        }
        void AddText(Panel panel,string s,double font,Brush color,bool bold=false,int bottom=0) {
            var label=Label(s,font,color,bold);
            label.Margin=new Thickness(0,0,0,bottom);
            label.ToolTip=s;
            panel.Children.Add(label);
        }
        void Pair(Panel panel,string left,string right,Brush color) {
            var line=new DockPanel { Margin=new Thickness(0,5,0,5) };
            var val=Label(right,13,ink,true);
            DockPanel.SetDock(val,Dock.Right);
            line.Children.Add(val);
            var label=Label(left,13,color);
            label.ToolTip=left;
            label.Margin=new Thickness(0,0,9,0);
            line.Children.Add(label);
            panel.Children.Add(line);
        }
        static void Right(Grid row,int col,TextBlock text) {
            text.TextAlignment=TextAlignment.Right;
            Cell(row,col,text);
        }
        void Columns(string[] titles) {
            var header=view==1?Split(1.5,.75,.75,.95,1):Split(2.15,1.05,.72,1);
            header.Margin=new Thickness(10,0,10,0);
            for(int i=0;i<titles.Length;i++) {
                var t=Label(titles[i],12,muted);
                if (i==0) Cell(header,0,t);
                else Right(header,i,t);
            }
            Find<Border>("Columns").Child=header;
        }

        void Render() {
            series=history.Range(minutes);
            for(int i=0;i<tabs.Length;i++) Mark(tabs[i],view==i);
            for(int i=0;i<ranges.Count;i++) Mark(ranges[i],windows[i]==minutes);
            if(series.Length==0) return;
            Frame last=series.Last();
            if(inspected!=null && !series.Contains(inspected)) inspected=null;
            Frame current=inspected??last;
            Text("Status").Text=last.Data.PC.Count==0?"Counters unavailable":
                last.Data.Total.Count+" processes   ·   "+last.Time.ToString("HH:mm:ss");
            ShowMeters(last);
            var rows=Find<StackPanel>("Rows");
            var info=Find<StackPanel>("Info");
            var focus=System.Windows.Input.Keyboard.FocusedElement as Button;
            string focusKey=focus==null?null:focus.Tag as string;
            rows.Children.Clear(); info.Children.Clear();
            if(view==1) AppsView(last,rows,info);
            else GroupsView(current,rows,info);
            if(focusKey!=null) {
                var next=rows.Children.OfType<Button>().FirstOrDefault(b=>(string)b.Tag==focusKey);
                if(next!=null) next.Focus();
            }
            Queue(current);
        }

        void AppsView(Frame f,StackPanel rows,StackPanel info) {
            Text("Heading").Text="Apps and local tasks";
            Text("Coverage").Text="One count per process. Task memory is listed under Local tasks.";
            Columns(new[]{"Process group","CPU","GPU","RAM","I/O  MiB/s"});
            foreach(var k in Sample.Names.Concat(new[]{"pc"})) {
                string name=k=="pc"?"Whole PC":k;
                var usage=f.Read(k);
                var b=ButtonFor(name,k=="pc"?"Physical disk throughput in the I/O column":"Show "+name+" history",
                    delegate { selected=selected==k?null:k; Render(); });
                b.Tag=k;
                b.Padding=new Thickness(10,14,10,14);
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                Mark(b,selected==k);
                var row=Split(1.5,.75,.75,.95,1);
                Cell(row,0,Label(name+(k=="pc"?"":"  ("+usage.Count+")"),13,selected==k?accent:ink,true));
                for(int j=0;j<4;j++) Right(row,j+1,Label(Format.Value(usage.At(j),j).Replace(" MiB/s",""),13,ink));
                b.Content=row; rows.Children.Add(b);
            }
            AddText(info,"History",12,muted);
            AddText(info,selected=="pc"?"Whole PC":selected??"All monitored apps",18,ink,true,14);
            Trace(info,f,selected);
            var data=f.Read(selected);
            for(int i=0;i<4;i++) Pair(info,i==3 && selected=="pc"?"Physical disk":Format.Names[i],Format.Value(data.At(i),i),muted);
        }

        void GroupsView(Frame f,StackPanel rows,StackPanel info) {
            bool past=view==2;
            Text("Heading").Text=past?"Memory by chat":"Chats";
            Columns(past?new[]{"Chat or group",f.Time.ToString("HH:mm:ss"),"CPU","RAM now"}:
                new[]{"Chat and task","RAM  ↓","CPU",minutes+"m peak"});
            var groups=f.Data.Groups.Values.OrderByDescending(g=>g.Linked).ThenByDescending(g=>g.Total.Ram).ToList();
            double linked=groups.Where(g=>g.Linked && !double.IsNaN(g.Total.Ram)).Sum(g=>g.Total.Ram);
            double total=f.Data.Total.Ram;
            Text("Coverage").Text=total>0 ? Format.Num(linked*100/total,"0.#")+"% of AI RAM linked to chats   ·   "+
                Format.Size(Math.Max(0,total-linked))+" shared or unassigned":"Waiting for a private RAM reading";
            if(!groups.Any(g=>g.Linked)) {
                string hint=f.Data.PC.Count==0?"Windows counters unavailable. Retrying…":
                    groups.Count==0?"Waiting for ChatGPT, Codex, Claude or a tracked task…":
                    "No confirmed chat IDs. Use AITrack to link local tasks.";
                AddText(rows,hint,13,muted,false,8);
            }
            if(selected==null || !f.Data.Groups.ContainsKey(selected)) selected=groups.Count==0?null:groups[0].Key;
            // Compare finished and newly started work without pretending that
            // a task existed on both sides of the time cursor.
            var displayGroups=groups.AsEnumerable();
            if (past) displayGroups=groups.Concat(series.Last().Data.Groups.Values
                .Where(g=>!f.Data.Groups.ContainsKey(g.Key))).OrderByDescending(g=>g.Linked);
            bool shared=false;
            foreach(var g in displayGroups) {
                var reading=f.Read(g.Key);
                if(!shared && !g.Linked && !past) {
                    AddText(rows,"Outside individual chats",12,muted,false,4); shared=true;
                }
                string title=Title(g);
                var job=f.Jobs.FirstOrDefault(x=>x.Key==g.Key);
                var identity=g.Provider;
                if(job!=null) identity+="  ·  "+(job.State=="waiting"?"Queued":masked?"Running":job.Label);
                bool active=!past && selected==g.Key;
                var row=Split(2.15,1.05,.72,1);
                var name=new DockPanel();
                name.Children.Add(new Border {Background=Shade(g.Key),Width=9,Height=9,CornerRadius=new CornerRadius(3),
                    Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center});
                var labels=new StackPanel {VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)};
                labels.Children.Add(Label(title,13,active?accent:ink,true));
                if(!past) labels.Children.Add(Label(identity,12,muted));
                name.Children.Add(labels);
                Cell(row,0,name);
                var memory=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
                var amount=Label(Format.Size(reading.Ram),13,past||active?accent:ink,true);
                amount.TextAlignment=TextAlignment.Right;
                memory.Children.Add(amount);
                if(!past && total>0 && !double.IsNaN(g.Total.Ram)) {
                    double fraction=Math.Min(1,g.Total.Ram/total);
                    var bar=Split(fraction,1-fraction);
                    bar.Height=5;bar.Margin=new Thickness(4,4,0,0);bar.Background=rule;
                    Cell(bar,0,new Border {Background=Shade(g.Key)});
                    memory.Children.Add(bar);
                }
                Cell(row,1,memory);
                Right(row,2,Label(Format.Value(reading.Cpu,0),13,ink));
                int pos=past?series.Length-1:History.Peak(series,g.Key,2);
                Right(row,3,Label(pos<0?"—":Format.Size(series[pos].Read(g.Key).Ram),13,ink));
                if(past) {
                    row.Margin=new Thickness(10,6,10,6); row.ToolTip=title+"  ·  "+identity; rows.Children.Add(row);
                } else {
                    string key=g.Key;
                    var b=ButtonFor(title,title+"  ·  "+identity,delegate {
                        selected=key; Find<ScrollViewer>("InfoScroll").ScrollToHome(); Render();
                    });
                    b.Tag=key; b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    b.Padding=new Thickness(10,9,10,9); b.Content=row;
                    Mark(b,active); rows.Children.Add(b);
                }
            }
            if(past) { Past(f,info,groups); return; }
            if(selected==null) {
                AddText(info,"Local monitoring",18,ink,true,12);
                AddText(info,"No active processes detected",13,muted);
                return;
            }
            Group focus=f.Data.Groups[selected];
            AddText(info,focus.Provider,12,muted);
            AddText(info,Title(focus),18,ink,true,12);
            Trace(info,f,selected);
            AddText(info,"Processes  ·  "+focus.Workers.Count,14,ink,true,4);
            foreach(var w in focus.Workers.OrderByDescending(w=>w.Usage.Ram))
                Pair(info,w.Name+"   ·   "+w.Pid,Format.Size(w.Usage.Ram),muted);
        }

        void Trace(StackPanel info,Frame f,string key) {
            int peak=History.Peak(series,key,field);
            double v=f.Read(key).At(field);
            string measure=field==3 && key=="pc"?"Disk":Format.Names[field];
            string pct=field==2 && key!="pc" && key!=null && f.Data.Total.Ram>0 && !double.IsNaN(v)?
                "   ·   "+Format.Num(100*v/f.Data.Total.Ram,"0.#")+"% of AI RAM":"";
            AddText(info,measure+pct,12,muted);
            AddText(info,Format.Value(v,field),25,ink,true);
            var graph=new Chart {Height=Math.Min(180,Math.Max(76,(win.ActualHeight>0?win.ActualHeight:win.Height)*.15))};
            graph.Plot(series,field,key,key==null?accent:Shade(key),rule);
            info.Children.Add(graph);
            Pair(info,series[0].Time.ToString("HH:mm:ss")+"  –  "+f.Time.ToString("HH:mm:ss"),
                "Peak "+(peak<0?"—":Format.Value(series[peak].Read(key).At(field),field)),muted);
        }

        void Past(Frame f,StackPanel info,List<Group> groups) {
            int index=Array.IndexOf(series,f);
            string when=f.Time.ToString("HH:mm:ss");
            string measure=Format.Names[field];
            Text("Moment").Text=(field==3?"":"AI ")+measure+"   ·   "+when+"   ·   "+Format.Value(f.Data.Total.At(field),field);
            Text("From").Text=series[0].Time.ToString("HH:mm:ss");
            Text("To").Text=series.Last().Time.ToString("HH:mm:ss");
            Mark(Find<Button>("Now"),inspected==null);
            Mark(Find<Button>("Jump"),index==History.Peak(series,null,field) && inspected!=null);
            string[] layers=field==2?series.SelectMany(x=>x.Data.Groups.Keys).Distinct()
                .OrderBy(k=>k=="shared"?0:k=="unassigned"?1:2)
                .ThenByDescending(k=>aliases.ContainsKey(k)?aliases[k]:0).ToArray():null;
            timeline.Plot(series,field,null,field==2?ink:accent,rule,index,layers,Shade);
            AddText(info,"Whole PC  ·  "+when,12,muted);
            AddText(info,Format.Size(f.Data.Capacity-f.Data.PC.Ram)+" available",18,ink,true,5);
            Pair(info,"RAM used",Format.Size(f.Data.PC.Ram)+" / "+Format.Size(f.Data.Capacity),muted);
            Pair(info,"CPU",Format.Value(f.Data.PC.Cpu,0),muted);
            Pair(info,"GPU",Format.Value(f.Data.PC.Gpu,1),muted);
            Pair(info,"Disk",Format.Value(f.Data.PC.Io,3),muted);
            var largest=groups.FirstOrDefault(g=>g.Linked);
            if(largest!=null) {
                AddText(info,"Largest chat at "+when,12,muted);
                Pair(info,Title(largest),Format.Size(largest.Total.Ram),ink);
            }
        }
        void Queue(Frame f) {
            var active=f.Jobs.Where(j=>j.State=="running").OrderBy(j=>j.SinceUtc).ToArray();
            var waiting=f.Jobs.Where(j=>j.State=="waiting").OrderBy(j=>j.SinceUtc).ToArray();
            Text("Counts").Text=active.Length+" running   ·   "+waiting.Length+" queued";
            TaskList(f,active,"Running",accent);
            TaskList(f,waiting,"Waiting",amber);
        }
        void TaskList(Frame f,Job[] subset,string name,Brush color) {
            var panel=Find<StackPanel>(name);
            panel.Children.Clear();
            AddText(panel,name=="Running"?name:"Queued",12,color,true);
            if(subset.Length==0) AddText(panel,name=="Running"?"No active tasks":"Queue empty",13,muted);
            foreach(var job in subset) {
                Group g;
                string title=job.Key!=null && f.Data.Groups.TryGetValue(job.Key,out g) && g.Linked?Title(g):"Unassigned";
                Pair(panel,(masked?"Task":job.Label)+"  ·  "+title,
                    Format.Elapsed(f.Time.ToUniversalTime()-job.SinceUtc),ink);
            }
        }
    }
}
