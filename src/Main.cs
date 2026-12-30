using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("AI Activity")]
[assembly: AssemblyProduct("AI Activity")]
[assembly: AssemblyDescription("Local performance history for ChatGPT, Codex and Claude")]
[assembly: AssemblyVersion("1.3.0.0")]

namespace ActivityHistory {
    internal sealed partial class Desktop {
        const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Entry="AI Activity";
        readonly Window win;
        readonly LiveState liveState;
        readonly bool darkTheme, isPreview;
        readonly History history=new History();
        readonly ManualResetEvent stopping=new ManualResetEvent(false);
        readonly Chart timeline=new Chart {Focusable=true,Cursor=System.Windows.Input.Cursors.Cross};
        readonly Chart[] sparks=new Chart[4];
        readonly TextBlock[] totals=new TextBlock[4], system=new TextBlock[4];
        readonly Dictionary<string,Brush> shades=new Dictionary<string,Brush>();
        readonly Dictionary<string,int> aliases=new Dictionary<string,int>();
        readonly Brush paper,ink,muted,rule,accent,soft,amber,otherLabel,drive;
        readonly Brush[] meterColors;
        readonly Button[] tabs=new Button[3];
        readonly List<Button> ranges=new List<Button>();
        readonly int[] windows={1,5,15};
        readonly string[] details={
            "Percent of total CPU capacity",
            "Busiest GPU engine. Different engines cannot be added.",
            "Private resident memory of the tracked processes",
            "App reads and writes include files, devices and network. PC disk shows physical drives."
        };
        volatile bool closing;
        bool masked;
        int view,field=2,minutes=5;
        string selected;
        Frame[] series=new Frame[0];
        Frame inspected;
        int nextId,nextCodex,nextClaude;

        internal T Find<T>(string name) where T:class { return (T)win.FindName(name); }
        TextBlock Text(string name) { return Find<TextBlock>(name); }
        static Brush Paint(string hex) {
            var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        static bool Dark() {
            try {
                return Convert.ToInt32(Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme",1))==0;
            } catch { return false; }
        }
        internal static Window Shell() {
            using(var xaml=Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml"))
                return (Window)XamlReader.Load(xaml);
        }

        internal Desktop(Window window,bool dark,bool preview) {
            win=window;
            darkTheme=dark;
            isPreview=preview;
            liveState=new LiveState(!preview);
            paper=Paint(dark?"#1B1E22":"#F6F7F8");
            ink=Paint(dark?"#F4F4F3":"#1E282F");
            muted=Paint(dark?"#B2B9C3":"#596772");
            rule=Paint(dark?"#33383F":"#E3E7EA");
            accent=Paint(dark?"#60F5D2":"#006A62");
            soft=Paint(dark?"#193B3A":"#E6F5F2");
            amber=Paint(dark?"#FFD173":"#8F4E00");
            drive=Paint(dark?"#42D8F6":"#087686");
            otherLabel=Paint(dark?"#ACC1FF":"#3E548B");
            meterColors=new[]{LiveState.ChatColor(1,dark),LiveState.ChatColor(3,dark),accent,drive};
            win.Resources["Paper"]=paper;
            win.Resources["Ink"]=ink;
            win.Resources["Dim"]=muted;
            win.Resources["Line"]=rule;
            win.Resources["Accent"]=accent;
            win.Resources["Base"]=Paint(dark?"#17191C":"#EFF1F3");
            win.Resources["Track"]=Paint(dark?"#32383F":"#DFE3E7");
            win.Resources["Hover"]=Paint(dark?"#283A3B":"#EDF5F4");
            shades["shared"]=Paint(dark?"#AAC6DE":"#50627A");
            shades["unassigned"]=Paint(dark?"#C6AEF8":"#7653A5");
            shades["app:ChatGPT"]=Paint(dark?"#35D4A1":"#007256");
            shades["app:Codex"]=Paint(dark?"#B58AFF":"#7043DB");
            shades["app:Claude"]=Paint(dark?"#F39271":"#A74226");
            shades["app:Helpers"]=Paint(dark?"#B5F461":"#4A7826");
            shades["app:Local tasks"]=Paint(dark?"#7CDFEC":"#376875");
            shades["other"]=Striped(Paint(dark?"#566FBC":"#6076B5"),Paint(dark?"#182D68":"#091C54"),.32);

            string[] names={"Live","Apps","History"};
            for(int i=0;i<names.Length;i++) {
                int k=i;
                tabs[i]=Find<Button>(names[i]);
                tabs[i].Click+=delegate { Switch(k); };
            }
            foreach(int n in windows) {
                int length=n;
                var b=ButtonFor(n+"m","Last "+n+" minutes",delegate {
                    minutes=length; inspected=null; Render();
                });
                b.Content=n+"m"; b.FontSize=12;
                ranges.Add(b); Find<StackPanel>("Ranges").Children.Add(b);
            }
            CreateOverview();
            CreateMeters();
            Find<Border>("Graph").Child=timeline;
            AutomationProperties.SetName(timeline,"History. Use left and right arrows to inspect readings.");
            timeline.Selected=Inspect;
            Find<Button>("Jump").Click+=delegate {
                int index=History.Peak(series,null,field);
                if(index>=0) Inspect(index);
            };
            Find<Button>("Now").Click+=delegate { inspected=null; Render(); };
            Find<CheckBox>("HideTitles").Click+=delegate {
                masked=Find<CheckBox>("HideTitles").IsChecked==true;
                if(view!=0 && series.Length>0) Overview(series.Last());
                Render();
            };
            ((FrameworkElement)win.Content).SizeChanged+=delegate(object sender,SizeChangedEventArgs e) {
                // Use the effective window size after Windows' DPI scaling.
                double zoom=Math.Max(1,Math.Min(2,Math.Min(e.NewSize.Width/1240,e.NewSize.Height/736)));
                Find<Grid>("Page").LayoutTransform=zoom==1?Transform.Identity:new ScaleTransform(zoom,zoom);
                Resize(e.NewSize.Height/zoom);
            };
            win.StateChanged+=delegate { if(win.WindowState!=WindowState.Minimized) Render(); };
            win.Closed+=delegate { closing=true; stopping.Set(); };
            if(!preview) {
                Startup();
                // A blocked sampler cannot report its own delay.
                var watchdog=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
                watchdog.Tick+=delegate {
                    if(view==0 && win.WindowState!=WindowState.Minimized) ShowHealth(DateTime.Now);
                };
                win.Closed+=delegate {watchdog.Stop();};
                watchdog.Start();
            }
            Switch(0);
        }

        void Startup() {
            var box=Find<CheckBox>("Autostart");
            string cmd="\""+Assembly.GetExecutingAssembly().Location+"\" --minimized";
            try {
                object prior=Registry.GetValue(@"HKEY_CURRENT_USER\"+RunPath,Entry,null);
                box.IsChecked=object.Equals(prior,cmd);
                if(prior!=null && !object.Equals(prior,cmd)) {
                    box.IsEnabled=false; box.ToolTip="Another installation owns this entry.";
                }
            } catch { box.IsEnabled=false; }
            box.Click+=delegate {
                try {
                    using(var key=Registry.CurrentUser.CreateSubKey(RunPath)) {
                        var old=key.GetValue(Entry);
                        if(old!=null && !object.Equals(old,cmd)) throw new IOException();
                        if(box.IsChecked==true) key.SetValue(Entry,cmd);
                        else key.DeleteValue(Entry,false);
                    }
                } catch {
                    box.IsChecked=box.IsChecked!=true;
                    MessageBox.Show(win,"Windows could not change this startup setting.",Entry);
                }
            };
        }

        void Collect() {
            Collector source=null;
            var links=new Links();
            try {
                do {
                    Frame next;
                    try {
                        if(source==null) source=new Collector();
                        Snapshot tags;
                        try { tags=links.Read(); } catch { tags=new Snapshot(); }
                        next=new Frame(source.Read(tags.Roots),tags.Jobs);
                    } catch {
                        if(source!=null) source.Dispose();
                        source=null; next=new Frame(new Sample(),new List<Job>());
                    }
                    if(closing) break;
                    try {
                        win.Dispatcher.Invoke(new Action(delegate {
                            if(!closing) Add(next,true);
                        }),DispatcherPriority.Background);
                    } catch(OperationCanceledException) { break; }
                } while(!stopping.WaitOne(2000));
            } finally { if(source!=null) source.Dispose(); }
        }

        internal void Add(Frame frame,bool redraw) {
            history.Add(frame);
            liveState.Observe(frame);
            foreach(var group in frame.Data.Groups.Values.OrderByDescending(g=>g.Total.Ram)) {
                if(!group.Linked || aliases.ContainsKey(group.Key)) continue;
                int shade=group.Provider=="Codex"?nextCodex++:group.Provider=="Claude Code"?nextClaude++:nextId;
                shades[group.Key]=LiveState.ChatColor(shade,darkTheme,group.Provider);
                aliases[group.Key]=++nextId;
            }
            if(aliases.Count>64) {
                var inUse=new HashSet<string>(history.Range(15).SelectMany(f=>f.Data.Groups.Keys));
                foreach(var k in aliases.Keys.Where(k=>!inUse.Contains(k)).ToArray()) {
                    aliases.Remove(k); shades.Remove(k);
                }
            }
            if(redraw && win.WindowState!=WindowState.Minimized) Render();
        }
        internal void Switch(int index) {
            view=index; selected=null; inspected=null;
            var live=index==0?Visibility.Visible:Visibility.Collapsed;
            var detail=index==0?Visibility.Collapsed:Visibility.Visible;
            foreach(var name in new[]{"Overview","Scale","LiveFoot","Health"}) Find<FrameworkElement>(name).Visibility=live;
            foreach(var name in new[]{"MeterPanel","Body","JobsPanel","Status"}) Find<FrameworkElement>(name).Visibility=detail;
            Grid.SetRow(Find<StackPanel>("Settings"),index==0?3:0);
            if(index==0) {
                foreach(string name in new[]{"Rows","Info","Running","Waiting"})
                    Find<StackPanel>(name).Children.Clear();
            }
            Find<ScrollViewer>("LegendScroll").ScrollToHome();
            if(index==2) field=2;
            Find<Border>("ScrubArea").Visibility=index==2?Visibility.Visible:Visibility.Collapsed;
            Find<ScrollViewer>("RowScroll").ScrollToHome();
            Find<ScrollViewer>("InfoScroll").ScrollToHome();
            Render();
        }
        void Resize(double height) {
            Find<Grid>("Page").RowDefinitions[0].Height=new GridLength(height<610?46:56);
            Find<Border>("LiveFoot").Height=height<610?38:46;
            Find<Border>("ScrubArea").Height=Math.Max(112,Math.Min(290,height*.25));
            SizeOverview(height);
        }
        internal void Inspect(int i) {
            if(i<0 || i>=series.Length) return;
            inspected=series[i]; Render();
        }

        [STAThread] static int Main(string[] args) {
            using(var gate=new Mutex(false,@"Local\AIActivity.Window.v1"))
            using(var open=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\AIActivity.Show.v1")) {
                bool acquired;
                try { acquired=gate.WaitOne(0); } catch(AbandonedMutexException) { acquired=true; }
                if(!acquired) { open.Set(); return 0; }
                try {
                    var app=new Application();
                    var window=Shell();
                    var desktop=new Desktop(window,Dark(),false);
                    window.WindowState=args.Contains("--minimized") ? WindowState.Minimized : WindowState.Maximized;
                    var listener=ThreadPool.RegisterWaitForSingleObject(open,delegate(object state,bool timeout) {
                        if(!desktop.closing) window.Dispatcher.BeginInvoke(new Action(delegate {
                            if(window.WindowState==WindowState.Minimized) window.WindowState=WindowState.Maximized;
                            window.Activate();
                        }));
                    },null,Timeout.Infinite,false);
                    new Thread(desktop.Collect) {IsBackground=true,Name="Local counters",Priority=ThreadPriority.BelowNormal}.Start();
                    int result=app.Run(window);
                    listener.Unregister(null);
                    return result;
                } catch(Exception error) {
                    MessageBox.Show("Could not start AI Activity. "+error.GetBaseException().Message,Entry);
                    return 1;
                } finally { gate.ReleaseMutex(); }
            }
        }
    }
}
