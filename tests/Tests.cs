using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ActivityHistory {
    // All UI tests and public screenshots use invented data. There is no live
    // sampler, registry access or UI activation in these fixtures.
    internal static class Tests {
        static readonly DateTime Start=new DateTime(2026,1,1,14,25,0);
        static void Check(bool ok,string message) {
            if(!ok) throw new InvalidOperationException(message);
        }
        static void Add(Sample s,string key,string title,string provider,double ram,double cpu,
                        params string[] names) {
            bool linked=key!="shared" && key!="unassigned";
            var group=new Group { Key=key,Title=title,Provider=provider,Linked=linked };
            s.Groups.Add(key,group);
            for(int i=0;i<names.Length;i++) {
                string app=linked?"Local tasks":key=="shared"?Sample.Names[i]:"Helpers";
                var worker=new Worker {Pid=1000+100*s.Groups.Count+i,Name=names[i],App=app};
                double part=i==0 ? .65 : i==1 ? .25 : .10;
                foreach(var u in new[]{worker.Usage,group.Total,s.Total,
                    s.Apps[app]})
                    u.Include(cpu*part,ram*part,ram*part*.0021);
                group.Workers.Add(worker);
            }
        }
        static Frame MakeFrame(int n) {
            var s=new Sample {Time=Start.AddSeconds(5*n),Capacity=32358};
            double spike=Math.Exp(-Math.Pow((n-43)/3.2,2));
            double load=n>=34?1:0;
            double first=154+load*(2304+2560*spike+100*Math.Sin(n*Math.PI/5));
            double second=1229+Math.Sin(n*Math.PI/6)*68+760*Math.Exp(-Math.Pow((n-18)/2.5,2));
            Add(s,"one","Fix image uploads","Codex",first,1+load*(20+35*spike),"node","postgres","pwsh");
            Add(s,"two","Polish the map","Claude Code",second,3+Math.Sin(n*.6),"node","claude","esbuild");
            if(n>=52) Add(s,"three","Check invite links","Codex",80,0,"node","cmd","pwsh");
            Add(s,"shared","Shared apps","Desktop and app server",2594,2,"ChatGPT","codex","Claude");
            Add(s,"unassigned","Unassigned","No confirmed chat",160,1,"node","pwsh","conhost");
            s.GpuEngine="3D";
            foreach(var group in s.Groups.Values) {
                group.Total.OnEngine=group.Key=="shared"?13:group.Key=="one"?2:group.Key=="two"?1:0;
                foreach(var worker in group.Workers)
                    worker.Usage.OnEngine=group.Total.OnEngine*worker.Usage.Ram/group.Total.Ram;
            }
            s.Total.Gpu=s.Total.OnEngine=16;
            s.DiskActive=22+15*Math.Sin(n*.6);
            s.DiskName="C:"; s.DiskRead=6; s.DiskWrite=9;
            s.PC.Cpu=s.Total.Cpu+17; s.PC.Count=250; s.PC.Gpu=18; s.PC.Ram=17817+s.Total.Ram; s.PC.Io=s.Total.Io+8;
            s.PC.Gpu=s.PC.OnEngine=34+10*Math.Sin(n*.65);
            var jobs=new List<Job>();
            if(n>=34) jobs.Add(new Job {Key="one",State="running",Label="Database tests",SinceUtc=Start.AddSeconds(170).ToUniversalTime()});
            if(n>=52) jobs.Add(new Job {Key="three",State="waiting",Label="TypeScript",SinceUtc=Start.AddSeconds(260).ToUniversalTime()});
            return new Frame(s,jobs);
        }
        static void HistoryChecks() {
            var h=new History();
            for(int i=0;i<=60;i++) h.Add(MakeFrame(i));
            Frame[] all=h.Range(5);
            Check(all.Length==61 && h.Range(1).Length==13,"Time range selection");
            int peak=History.Peak(all,null,2);
            Check(peak==43 && all[peak].Jobs.Count==1,"Peak and matching jobs");
            Check(History.Peak(all,"absent",2)==-1,"Missing sample cannot count as zero");
            Check(History.Nearest(all,Start.AddSeconds(214))==43,"Timeline hit testing");
            h.Add(MakeFrame(240));
            Check(h.Range(15).Length==2,"Bounded history");
            h.Add(MakeFrame(0));
            Check(h.Range(15).Length==1,"Reset when time goes backwards");
            Check(Format.Value(double.NaN,0)=="—" && Format.Size(1024)=="1.00 GiB","Formatting and missing data");
        }
        static void Draw(Window win,string file,int width,int height) {
            var visual=(FrameworkElement)win.Content;
            visual.Measure(new Size(width,height));
            visual.Arrange(new Rect(0,0,width,height));
            visual.UpdateLayout();
            visual.Measure(new Size(width,height));
            visual.Arrange(new Rect(0,0,width,height));
            visual.UpdateLayout();
            var img=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            img.Render(visual);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(img));
            using(var output=File.Create("out/"+file+".png")) encoder.Save(output);
        }
        static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }

        static double Luminance(Brush brush) {
            var c=((SolidColorBrush)brush).Color;
            return .2126*c.ScR+.7152*c.ScG+.0722*c.ScB;
        }
        static void CheckContrast(Brush text,Brush surface) {
            double a=Luminance(text), b=Luminance(surface);
            Check((Math.Max(a,b)+.05)/(Math.Min(a,b)+.05)>=4.5,
                "Label contrast for "+text+" on "+surface);
        }
        static void ColorChecks(Desktop ui,Window window,bool dark) {
            var paper=ui.Find<Grid>("Page").Background;
            Check(((SolidColorBrush)paper).Color==(Color)ColorConverter.ConvertFromString(dark?"#1B1E22":"#F6F7F8"),
                "Keep a neutral gray page behind the chat colors");
            var rows=ui.Find<StackPanel>("Legend").Children.OfType<Button>().ToList();
            Check(String.Join(",",rows.Select(r=>(string)r.Tag))==
                "app:ChatGPT,one,three,app:Codex,app:Claude,two,app:Helpers,other",
                "Each app immediately precedes its linked chats");
            Check(((Grid)rows[1].Content).Children[0].TranslatePoint(new Point(),rows[1]).X>
                  ((Grid)rows[0].Content).Children[0].TranslatePoint(new Point(),rows[0]).X &&
                  ((Grid)rows[5].Content).Children[0].TranslatePoint(new Point(),rows[5]).X>
                  ((Grid)rows[4].Content).Children[0].TranslatePoint(new Point(),rows[4]).X,
                  "Indent the Codex and Claude chats under their respective apps");
            var expected=dark?new[]{"#35D4A1","#9FA7FF","#E6C5FF","#B58AFF","#F39271","#FFBF98"}:
                new[]{"#007256","#494FC5","#734D8E","#7043DB","#A74226","#723726"};
            Click(rows.First());
            var surfaces=new[]{paper,(Brush)window.Resources["Hover"],rows.First().Background};
            Click(rows.First());
            foreach(var provider in new[]{null,"Codex","Claude Code"})
                for(int i=0;i<128;i++)
                    foreach(var surface in surfaces) CheckContrast(LiveState.ChatColor(i,dark,provider),surface);
            foreach(var id in new[]{"Memory","Cpu","Gpu"}) {
                var bar=(Grid)ui.Find<Border>(id+"Bar").Child;
                var leader=ui.Find<TextBlock>(id+"Leader");
                for(int i=0;i<rows.Count;i++) {
                    var name=(DockPanel)((Grid)rows[i].Content).Children[0];
                    var title=(TextBlock)name.Children[1];
                    var swatch=((Border)name.Children[0]).Background;
                    Check(swatch==((Button)bar.Children[i]).Background,"Legend and bar have one fill");
                    if(i<expected.Length)
                        Check(((SolidColorBrush)swatch).Color==(Color)ColorConverter.ConvertFromString(expected[i]),
                            "Fixed app colors and related chat shades");
                    foreach(var surface in surfaces) CheckContrast(title.Foreground,surface);
                    if((string)rows[i].Tag=="other") {
                        Check(swatch is DrawingBrush && swatch.IsFrozen && bar.Background is SolidColorBrush,
                            "Striped PC activity and plain free capacity");
                    } else {
                        Check(title.Foreground==swatch,"Name matches its bars across all resources");
                        if(title.Text.StartsWith(leader.Text,StringComparison.Ordinal))
                            Check(leader.Foreground==swatch,"Largest contributor matches its slice");
                    }
                }
            }
            foreach(var id in new[]{"AIOnly","WholeLaptop"}) {
                var scope=ui.Find<Button>(id);
                Click(scope);
                Check(scope.Background==window.Resources["Accent"],"Selected scope is filled");
                CheckContrast(scope.Foreground,scope.Background);
            }
        }

        static void WholeBar(Grid bar,double used) {
            var gap=bar.ColumnDefinitions[bar.ColumnDefinitions.Count-2];
            var right=bar.Children.OfType<Button>().Last();
            var left=bar.Children.OfType<Button>().First();
            Check(Math.Abs(gap.ActualWidth/bar.ActualWidth-(1-used))<.003,
                "Free capacity is the gap before other PC activity");
            Check(right.Background is DrawingBrush && right.ActualWidth>0 &&
                Math.Abs(right.TranslatePoint(new Point(right.ActualWidth,0),bar).X-bar.ActualWidth)<1 &&
                Math.Abs(left.TranslatePoint(new Point(),bar).X)<1,
                "AI anchored left and PC activity anchored right");
        }

        static void DropdownChecks(Desktop ui,Window window,bool dark) {
            string[] ids={"Memory","Cpu","Gpu","Disk"};
            var legend=ui.Find<StackPanel>("Legend");
            var header=(Grid)ui.Find<Border>("LegendHead").Child;
            // Walk all sixteen configurations. Each click changes one row.
            int prior=0;
            for(int step=1;step<=16;step++) {
                int state=step==16?0:step^(step>>1);
                int bit=Array.IndexOf(new[]{1,2,4,8},prior^state);
                Click(ui.Find<Button>(ids[bit]+"Toggle"));
                prior=state;
                for(int k=0;k<4;k++) {
                    bool expanded=(state & (1<<k))==0;
                    var panel=ui.Find<StackPanel>(ids[k]+"Body");
                    Check((panel.Visibility==Visibility.Visible)==expanded,"Independent collapse for "+ids[k]);
                    var toggle=ui.Find<Button>(ids[k]+"Toggle");
                    Check(System.Windows.Automation.AutomationProperties.GetItemStatus(toggle)==
                        (expanded?"Expanded":"Collapsed"),"Accessible toggle state");
                    if(k<3) Check((header.Children[k+1].Visibility==Visibility.Visible)==expanded &&
                        (((Grid)legend.Children.OfType<Button>().First().Content).Children[k+1].Visibility==Visibility.Visible)==expanded,
                        "Legend follows "+ids[k]);
                }
                if(state==12) {
                    Click(ui.Find<Button>("Apps"));
                    Click(ui.Find<Button>("Live"));
                    Check(ui.Find<StackPanel>("GpuBody").Visibility==Visibility.Collapsed &&
                        ui.Find<StackPanel>("DiskBody").Visibility==Visibility.Collapsed,"Keep collapsed rows across views");
                    if(dark) Draw(window,"collapsed",1240,716);
                }
            }
        }

        static void AlertChecks() {
            var window=Desktop.Shell();
            var ui=new Desktop(window,true,true);
            for(int i=0;i<6;i++) {
                var f=MakeFrame(60);
                f.Data.Time=Start.AddSeconds(2*i);
                f.Data.PC.Gpu=f.Data.PC.OnEngine=96;
                ui.Add(f,true);
                Check((ui.Find<Button>("GpuBusy").Visibility==Visibility.Visible)==(i==5),"GPU alert timing");
            }
            Draw(window,"gpu-busy",870,534);
            Click(ui.Find<Button>("GpuToggle"));
            Check(ui.Find<Button>("GpuBusy").Visibility==Visibility.Collapsed,"Hidden GPU stays quiet");
            Click(ui.Find<Button>("GpuToggle"));
            ui.ShowHealth(Start.AddSeconds(18));
            Check(ui.Find<TextBlock>("Delay").Visibility==Visibility.Visible &&
                ui.Find<Button>("GpuBusy").Visibility==Visibility.Collapsed,"Do not flag stale GPU activity");
            Draw(window,"late",870,534);
            ui.ShowHealth(Start.AddSeconds(10));
            Click(ui.Find<Button>("GpuBusy"));
            Check(ui.Find<Grid>("Body").Visibility==Visibility.Visible &&
                ui.Find<StackPanel>("Info").Children.OfType<TextBlock>().Any(x=>x.Text=="GPU"),
                "Busy shortcut opens the Apps GPU reading");
            Click(ui.Find<Button>("Live"));
            var recovery=MakeFrame(62);
            ui.Add(recovery,true);
            Check(ui.Find<TextBlock>("Delay").Visibility==Visibility.Collapsed &&
                ui.Find<Button>("GpuBusy").Visibility==Visibility.Collapsed,"New measurements restore normal status");
            window.Close();
        }

        static void WindowChecks(bool dark) {
            var window=Desktop.Shell();
            var ui=new Desktop(window,dark,true);
            foreach(var resource in new[]{"Memory","Cpu","Gpu","Disk"})
                Check(ui.Find<Button>(resource+"Toggle")!=null,"Missing independent "+resource+" dropdown");
            var head=ui.Find<Border>("LegendHead");
            var list=ui.Find<StackPanel>("Legend");
            var summary=ui.Find<TextBlock>("JobSummary");
            var mem=(Grid)ui.Find<Border>("MemoryBar").Child;
            var cpu=(Grid)ui.Find<Border>("CpuBar").Child;
            Check(ui.Find<Border>("Scale").Visibility==Visibility.Visible &&
                  ui.Find<Grid>("Body").Visibility==Visibility.Collapsed &&
                  ui.Find<Border>("MeterPanel").Visibility==Visibility.Collapsed,
                  "Only the live bars should appear at startup");
            ui.Add(new Frame(new Sample(),new List<Job>()),true);
            Check(ui.Find<TextBlock>("MemoryFree").Text.Contains("unavailable") &&
                ui.Find<TextBlock>("CpuOther").Text=="" && summary.Text.Contains("unavailable"),"Missing counters");
            Click(ui.Find<Button>("AIOnly"));
            Check(list.Children.Count==0 && mem.Children.Count==0,"Clear missing AI data");
            Click(ui.Find<Button>("WholeLaptop"));
            var apps=new Sample {Time=Start.AddSeconds(-1),Capacity=32000};
            apps.PC.Count=250; apps.PC.Ram=19500; apps.PC.Cpu=31;
            Add(apps,"shared","Shared apps","Desktop",4200,10,"ChatGPT","codex","Claude");
            Add(apps,"unassigned","Unassigned","Unknown",360,.2,"node","cmd","pwsh");
            ui.Add(new Frame(apps,new List<Job>()),true);
            Check(list.Children.OfType<Button>().Count()==5 &&
                ((string)list.Children.OfType<Button>().First().Tag)=="app:ChatGPT","Shared-only rows");
            if(!dark) Draw(window,"shared",870,534);
            for(int i=0;i<=60;i++) ui.Add(MakeFrame(i),i==60);
            Check(summary.Text.Contains("Check invite links") && summary.Text.Contains("0:40") &&
                ui.Find<TextBlock>("ActiveJob").Text.Contains("Database tests") &&
                ui.Find<TextBlock>("ActiveJob").Text.Contains("2:10"),"Separate waiting and running jobs");
            Check(mem.Children.Count==8 && cpu.Children.Count==8,"One segment for each group");
            Check(ui.Find<TextBlock>("MemoryFree").Text.EndsWith(" free") &&
                ui.Find<TextBlock>("CpuFree").Text.EndsWith(" free"),"Whole laptop by default");
            Draw(window,dark?"live":"live-light",1240,716);
            var now=MakeFrame(60).Data;
            WholeBar(mem,now.PC.Ram/now.Capacity);
            WholeBar(cpu,now.PC.Cpu/100);
            Check(ui.Find<TextBlock>("CpuOther").Text.Contains("17%") &&
                ui.Find<TextBlock>("MemoryOther").Text.Contains("18.7 GB"),"Right label shows only other activity");
            Check(ui.Find<ScrollViewer>("LegendScroll").ScrollableHeight==0,"Fit laptop screen");
            var gpu=(Grid)ui.Find<Border>("GpuBar").Child;
            var disk=(Grid)ui.Find<Border>("DiskBar").Child;
            WholeBar(gpu,now.PC.Gpu/100);
            Check(Math.Abs(disk.ColumnDefinitions[0].ActualWidth/disk.ActualWidth-now.DiskActive/100)<.003,
                "Rendered GPU and disk areas match the system readings");
            Check(ui.Find<TextBlock>("GpuLeader").Text=="ChatGPT" &&
                ui.Find<TextBlock>("CpuLeader").Text=="Fix image uploads" &&
                ui.Find<TextBlock>("MemorySum").Text.Contains("AI  20%") &&
                ui.Find<TextBlock>("DiskUsed").Text=="Read  6.3 MB/s","Different leaders, AI total and physical reads");
            ColorChecks(ui,window,dark);
            DropdownChecks(ui,window,dark);
            Click((Button)gpu.Children[0]);
            Check(cpu.Children[1].Opacity<.3 && mem.Children[0].Opacity==1,"Select from a visible GPU slice");
            Click((Button)mem.Children[2]);
            Check(mem.Children[2].Opacity==1 && cpu.Children[0].Opacity<.3 &&
                System.Windows.Automation.AutomationProperties.GetName(list.Children.OfType<Button>().ElementAt(2))
                    .Contains("84 MB"),"Select tiny owner's exact memory across all bars");
            if(!dark) Draw(window,"selected",1130,700);
            Click((Button)mem.Children[2]);
            Check(gpu.Children[0].Opacity==1,"Clear the selection by clicking the same owner");
            if(dark) {
                Draw(window,"large",2560,1358);
                Check(ui.Find<Grid>("Page").ActualWidth<1450 &&
                      ui.Find<ScrollViewer>("LegendScroll").ScrollableHeight==0,"Readable maximized layout");
                Draw(window,"compact",870,534);
                Check(ui.Find<ScrollViewer>("LegendScroll").ScrollableHeight==0,"Compact layout");
            }
            var first=list.Children.OfType<Button>().Single(b=>(string)b.Tag=="one");
            Check(first.ToolTip.ToString().Contains("Fix image uploads"),"Chat identity");
            Click(first);
            Check(mem.Children[1].Opacity==1 && cpu.Children[0].Opacity<.3,"Highlight chat across both bars");
            ui.Add(MakeFrame(61),true);
            Check(first==list.Children.OfType<Button>().ElementAt(1) && mem.Children[0].Opacity<.3,
                "Preserve selection while sampling");
            Click(ui.Find<Button>("DiskToggle"));
            ui.Add(MakeFrame(62),true);
            Check(ui.Find<StackPanel>("DiskBody").Visibility==Visibility.Collapsed &&
                !first.ToolTip.ToString().Contains("App I/O"),"Disk stays closed during sample refresh");
            Click(ui.Find<Button>("DiskToggle"));
            Check(ui.Find<TextBlock>("DiskSum").Text=="15% active" &&
                first.ToolTip.ToString().Contains("App I/O"),"Reopening disk shows current data");
            Click(first);
            Check(cpu.Children[0].Opacity==1,"Unpin chat");
            var mask=ui.Find<CheckBox>("HideTitles");
            mask.IsChecked=true;
            mask.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!first.ToolTip.ToString().Contains("uploads") && !summary.Text.Contains("invite") &&
                !System.Windows.Automation.AutomationProperties.GetName(first).Contains("uploads") &&
                !((Button)mem.Children[1]).ToolTip.ToString().Contains("uploads") &&
                !ui.Find<TextBlock>("ActiveJob").Text.Contains("Database") &&
                !ui.Find<TextBlock>("MemoryLeader").Text.Contains("uploads"),"Mask job, legend and bar titles");
            Click(ui.Find<Button>("AIOnly"));
            Check(mem.Children.Count==7 && mem.ColumnDefinitions.Last().Width.Value<.00001 &&
                cpu.ColumnDefinitions.Last().Width.Value<.00001 && ui.Find<TextBlock>("MemoryOther").Text=="",
                "Switch both strips to AI-only shares");
            Click((Button)mem.Children[5]);
            Check(cpu.Children[5].Opacity==1 && gpu.Children[1].Opacity<.3,"Select Claude Code in AI only");
            Click((Button)mem.Children[5]);
            if(!dark) Draw(window,"ai-only",1080,670);
            mask.IsChecked=false;
            mask.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click(ui.Find<Button>("WholeLaptop"));
            Check(mem.Children.Count==8 && head.Visibility==Visibility.Visible,"Return to whole laptop");
            Click(ui.Find<Button>("History")); Click(ui.Find<Button>("Jump"));
            Check(ui.Find<TextBlock>("Moment").Text.Contains(Start.AddSeconds(215).ToString("HH:mm:ss")) &&
                ui.Find<TextBlock>("Counts").Text.Contains("0 queued"),"History follows the selected snapshot");
            if(!dark) Draw(window,"history",1240,716);
            Click(ui.Find<Button>("Now"));
            Check(ui.Find<TextBlock>("Counts").Text.Contains("1 queued"),"Return to latest sample");
            Click(ui.Find<Button>("Apps"));
            Check(ui.Find<StackPanel>("Rows").Children.Count==6,"Apps and PC");
            Click(ui.Find<StackPanel>("Rows").Children.OfType<Button>().Last());
            if(dark) Draw(window,"apps-small",870,550);
            Click(ui.Find<Button>("Live"));
            Check(ui.Find<Border>("Scale").Visibility==Visibility.Visible && mem.Children.Count==8,
                "Live view retains whole-laptop scale");
            string key="codex:"+Guid.NewGuid().ToString();
            var sample=new Sample {Time=Start.AddSeconds(350),Capacity=16384};
            sample.PC.Ram=6000; sample.PC.Cpu=7; sample.PC.Count=120;
            Add(sample,key,"Codex · "+key.Substring(key.Length-8),"Codex",600,1,"node","cmd","pwsh");
            ui.Add(new Frame(sample,new List<Job> {
                new Job { Key=key,State="running",Label="Unit tests",SinceUtc=sample.Time.ToUniversalTime() }
            }),true);
            Check(summary.Text.Contains("Unit tests") &&
                list.Children.OfType<Button>().First().ToolTip.ToString().Contains("Unit tests"),
                "Use the job label when a chat has no title");
            ui.Add(new Frame(new Sample {Time=Start.AddSeconds(390),Capacity=16000,PC=new Usage {
                Count=120,Ram=4500,Cpu=11 }},new List<Job>()),true);
            Click(ui.Find<Button>("AIOnly"));
            Check(ui.Find<TextBlock>("MemoryFree").Text=="No AI apps detected" &&
                mem.Children.Count==0 && cpu.Children.Count==0,"Idle system clears prior chat");
            Click(ui.Find<Button>("WholeLaptop"));
            ui.Add(new Frame(new Sample {Time=Start.AddSeconds(400)},new List<Job>()),true);
            Check(mem.Children.Count==1 && mem.Children[0].Opacity==1 && !summary.Text.Contains("invite"),
                "No stale tasks after a sampling failure");
            window.Close();
        }
        [STAThread] public static int Main() {
            try {
                CollectorTests.Run();
                Console.WriteLine("Passed process ownership and metrics.");
                LinkTests.Run();
                Console.WriteLine("Passed session and task discovery.");
                TrackTests.Run();
                Console.WriteLine("Passed command tracking.");
                BreakdownTests.Run();
                LiveStateTests.Run();
                Console.WriteLine("Passed whole-laptop and AI-only usage calculations.");
                HistoryChecks();
                WindowChecks(true); WindowChecks(false);
                AlertChecks();
                Console.WriteLine("Passed all 16 row combinations, GPU and disk, segment selection, alerts and recovery.");
                Console.WriteLine("Passed history, rendering, masking and navigation.");
                return 0;
            } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
