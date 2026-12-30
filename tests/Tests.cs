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
                var worker=new Worker {Pid=1000+100*s.Groups.Count+i,Name=names[i]};
                double part=i==0 ? .65 : i==1 ? .25 : .10;
                foreach(var u in new[]{worker.Usage,group.Total,s.Total,
                    s.Apps[linked?"Local tasks":key=="shared"?Sample.Names[i]:"Helpers"]})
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
            s.Total.Gpu=8+Math.Sin(n*1.6)+2*Math.Cos(n*.3);
            s.PC.Cpu=s.Total.Cpu+17; s.PC.Count=250; s.PC.Gpu=18; s.PC.Ram=17817+s.Total.Ram; s.PC.Io=s.Total.Io+8;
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
            var img=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            img.Render(visual);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(img));
            using(var output=File.Create("out/"+file+".png")) encoder.Save(output);
        }
        static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }

        static void WindowChecks(bool dark) {
            var window=Desktop.Shell();
            var ui=new Desktop(window,dark,true);
            ui.Add(new Frame(new Sample(),new List<Job>()),true);
            for(int i=0;i<=60;i++) ui.Add(MakeFrame(i),i==60);
            Check(ui.Find<TextBlock>("Counts").Text.Contains("1 queued"),"Live task counts");
            Click(ui.Find<StackPanel>("Rows").Children.OfType<Button>().First());
            var detail=ui.Find<StackPanel>("Info");
            Check(detail.Children.OfType<TextBlock>().Any(x=>x.Text=="Fix image uploads"),"Chat selection");
            if(dark) Draw(window,"live",1240,716);
            var mask=ui.Find<CheckBox>("HideTitles");
            mask.IsChecked=true;
            mask.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!detail.Children.OfType<TextBlock>().Any(x=>x.Text.Contains("uploads")),"Privacy switch");
            mask.IsChecked=false;
            mask.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
                HistoryChecks();
                WindowChecks(true); WindowChecks(false);
                Console.WriteLine("Passed history, rendering, masking and navigation.");
                return 0;
            } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
