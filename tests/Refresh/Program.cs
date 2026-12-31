// Stand-ins exercise the actual window scheduling code without loading WPF or calling Windows APIs.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Collections.Concurrent;
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

namespace System.Windows
{
    public enum WindowState { Normal, Minimized }
    public class RoutedEventArgs : EventArgs { }
    public class Window
    {
        public WindowState WindowState;
        public event EventHandler? Loaded, Closed, StateChanged;
        public void Load() => Loaded?.Invoke(this, EventArgs.Empty);
        public void Close() => Closed?.Invoke(this, EventArgs.Empty);
        public void Set(WindowState state) { WindowState = state; StateChanged?.Invoke(this,EventArgs.Empty); }
    }
}
namespace System.Windows.Controls { public class TextBlock { public string Text = ""; } }
namespace System.Windows.Threading
{
    public class DispatcherTimer
    {
        public TimeSpan Interval;
        public bool Running;
        public event EventHandler? Tick;
        public void Start() => Running = true;
        public void Stop() => Running = false;
        public void Next() { if (Running) Tick?.Invoke(this,EventArgs.Empty); }
    }
}
namespace PerformanceStudio
{

    sealed class WindowsSampler
    {
        public static int[] Counts = new int[8];
        public Metric Gpu() => Get(7);
        public void CloseGpu() { }
        public static bool Fail;
        static Metric Get(int index)
        {
            Interlocked.Increment(ref Counts[index]);
            return new Metric(Fail && index == 2 ? "Unavailable" : "Ready", "sample", DateTime.Now);
        }
        public string? Requested {get;set;}
        public Metric Thermals() => Get(6);
        public Metric Overhead() => Get(5);
        public Metric Cpu() => Get(0);
        public Metric Memory() => Get(1);
        public Metric Disk() => Get(2);
        public Metric Processes() => Get(3);
        public Metric Adapter() => Get(4);
    }
    sealed class Pump : SynchronizationContext
    {
        readonly BlockingCollection<Action> queue = new();
        public override void Post(SendOrPostCallback cb, object? state) => queue.Add(() => cb(state));
        public void Until(Func<bool> done)
        {
            while (!done())
            {
                if (!queue.TryTake(out var next, 12000)) throw new Exception("Timed out");
                next();
            }
        }
    }
    public partial class MainWindow
    {
        readonly TextBlock CpuBox=new(), MemoryBox=new(), DiskBox=new(), ProcessBox=new(), AdapterBox=new(), OwnBox=new(), TempBox=new();
        readonly TextBlock GpuBox=new();
        readonly TextBlock Subtitle = new();
        void Prepare() { }
        void Render(Card card,bool stale)
        {
            card.Stale=stale;
            card.Box.Text=stale ? "Stale" : card.Latest?.State ?? "";
        }
        void InitializeComponent() { }
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Console.WriteLine("PASS " + name);
        }
        static void CheckOptimize()
        {
            var groups=OptimizeLogic.Group([("a",5,1),("B",90,2),("A",20,3),("bad",-1,9),("",9,9),("c",1,1)],2);
            Check(groups.Length==2 && groups[0]==new AppMemory("a",2,25,4) && groups[1]==new AppMemory("B",1,90,2),"apps are ordered by RAM in use, not committed memory");
            Check(OptimizeLogic.Group([("a",5,1),("a",5,null),("b",1,0)],9) is [{Name:"b",Ram:0},{Name:"a",Ram:null,Committed:10}],"unknown RAM is not shown as a partial figure");
            byte[] Flag(byte first)=>[first,0,0,0,0,0,0,0,0,0,0,0];
            Check(OptimizeLogic.Approved(null)==StartupState.On && OptimizeLogic.Approved(Flag(2))==StartupState.On && OptimizeLogic.Approved(Flag(6))==StartupState.On,"startup entry on");
            Check(OptimizeLogic.Approved(Flag(3))==StartupState.Off && OptimizeLogic.Approved(Flag(7))==StartupState.Off,"startup entry off");
            Check(OptimizeLogic.Approved(Array.Empty<byte>())==StartupState.Unknown && OptimizeLogic.Approved(Flag(99))==StartupState.Unknown && OptimizeLogic.Approved("text")==StartupState.Unknown,"unrecognized startup record is unknown");
            Check(new object?[]{0,1,2,3,4,5,null}.Select(OptimizeLogic.Task).SequenceEqual([StartupState.Off,StartupState.Off,StartupState.On,StartupState.Off,StartupState.On,StartupState.Unknown,StartupState.Unknown]),"store startup states");
            Check(OptimizeLogic.FriendlyName("App_0123456789ABCDEF0123456789abcdef")=="App" && OptimizeLogic.FriendlyName("Tool.lnk")=="Tool" && OptimizeLogic.FriendlyName("My_App")=="My_App","startup names");
            var security=new StartupEntry("SecurityHealth","All users",StartupState.On);
            Check(OptimizeLogic.Advice(security).StartsWith("Keep") && !OptimizeLogic.Advice(security with {Source="This user"}).StartsWith("Keep"),"protect only the real security entry");
            Check(new[]{"GoogleUpdaterTaskUser1","RtkAudUService"}.All(n=>OptimizeLogic.Advice(new(n,"This user",StartupState.On)).StartsWith("Keep")) && OptimizeLogic.Advice(new("Game","This user",StartupState.On)).StartsWith("Not verified"),"keep updaters and sound helpers");
            Check(OptimizeLogic.Sort([new("b","x",StartupState.Off),new("z","x",StartupState.On),new("a","x",StartupState.Unknown)]).Select(e=>e.Name).SequenceEqual(["z","a","b"]),"entries that are on come first");
            Check(OptimizeLogic.MemoryAdvice(new(50,100,0,95,100)).Contains("limit") && OptimizeLogic.MemoryAdvice(new(95,100,0,50,100)).StartsWith("Little RAM") && OptimizeLogic.MemoryAdvice(new(57,100,0,50,100)).Contains("healthy") && OptimizeLogic.MemoryAdvice(new(0,0,0,0,0)).Contains("unavailable"),"memory advice");
            string[] core=["WindowsStore","SecHealthUI","DesktopAppInstaller","Edge","WebExperience","VCLibs","WindowsTerminal"];
            Check(OptimizeLogic.Candidates.All(a=>!core.Any(a.Family.Contains)) && OptimizeLogic.Candidates.Select(a=>a.Family).Distinct().Count()==OptimizeLogic.Candidates.Length,"no core Windows apps suggested");
            var totals=OptimizeReader.Totals(); var startup=OptimizeReader.Startup();
            Check(totals.Used>0 && totals.Used<totals.Total && totals.Committed<=totals.Limit,"live memory totals");
            var apps=OptimizeReader.Apps(int.MaxValue); long ram=apps.Sum(a=>a.Ram??0);
            Check(apps.Count(a=>a.Ram==null)<=3 && ram>0 && ram<=totals.Total && apps.Single(a=>a.Name.Equals("explorer",StringComparison.OrdinalIgnoreCase)).Ram>0,"live RAM in use per app");
            Console.WriteLine($"Optimize diagnostic: committed {OptimizeLogic.Size(totals.Committed)} of {OptimizeLogic.Size(totals.Limit)}; startup {startup.Count(e=>e.State==StartupState.On)} on, {startup.Count(e=>e.State==StartupState.Off)} off, {startup.Count(e=>e.State==StartupState.Unknown)} unknown; {OptimizeReader.OptionalApps().Length} optional apps");
        }
        // A long gap or time asleep must give a new starting point, never an average across the gap.
        static void CheckDeltas()
        {
            Clock At(long total,long awake)=>new(total,awake);
            Func<Clock,double?> Cpu(){ var d=new CpuDelta(); ulong n=0; return at=>{ n++; return d.Next(n*50,n*60,n*40,at); }; }
            var cpu=Cpu();
            Check(cpu(At(0,0))==null && cpu(At(1000,1000))==50 && cpu(At(16000,16000))==50,"CPU reads normally, including while minimized");
            Check(cpu(At(46000,17000))==null && cpu(At(47000,18000))==50,"CPU starts again after sleep");
            Check(cpu(At(50000,18900))==null && cpu(At(51000,19900))==50,"CPU starts again after a short sleep");
            Check(cpu(At(120000,88900))==null && cpu(At(121000,89900))==50,"CPU starts again after a long gap");
            var back=new CpuDelta(); back.Next(100,100,100,At(0,0));
            Check(back.Next(50,50,50,At(1000,1000))==null && back.Next(50,50,50,At(2000,2000))==null && back.Next(100,120,80,At(3000,3000))==50,"CPU recovers from counters that go back or stand still");
            var net=new TrafficDelta();
            Check(net.Next("a",0,0,At(0,0))==null && net.Next("a",4000,2000,At(2000,2000))==(2000,1000),"network rate");
            Check(net.Next("a",900000,900000,At(32000,3000))==null && net.Next("a",902000,901000,At(34000,5000))==(1000,500),"network starts again after sleep");
            Check(net.Next("b",0,0,At(36000,7000))==null && net.Next("b",10,10,At(36000,7000))==null && net.Next("b",0,0,At(38000,9000))==null,"network starts again for a new adapter, no elapsed time or a counter reset");
            net.Clear(); Check(net.Next("b",10,10,At(40000,11000))==null,"network starts again after a disconnect");
            var live=new Continuity(); bool first=live.Broken(Clock.Now()); Thread.Sleep(300);
            Check(!first && !live.Broken(Clock.Now()),"real clocks agree while awake");
        }
        static void CheckStable()
        {
            byte[] Block(double value,int poll)
            {
                var b=new byte[360];
                foreach(var (at,n) in new[]{(0,0x48576953),(4,1),(12,poll),(32,44),(36,316),(40,1),(44,1)}) BitConverter.GetBytes(n).CopyTo(b,at);
                System.Text.Encoding.ASCII.GetBytes("CPU Package").CopyTo(b,56); b[312]=176; b[313]=67; BitConverter.GetBytes(value).CopyTo(b,328);
                return b;
            }
            byte[] old=Block(50,1000), next=Block(60,1002), torn=Block(60,1000);
            // Each call to the reader sees the next state, and the last state stays.
            (Temperatures.Sample[] Result,int Calls) Read(params byte[][] states)
            {
                int calls=0;
                var result=Temperatures.Stable((target,count)=>{ var s=states[Math.Min(calls++,states.Length-1)]; int n=Math.Min(count,s.Length); Array.Copy(s,target,n); return n; },360,1002);
                return (result,calls);
            }
            Check(Read(old) is {Calls:3,Result:[{Value:50}]},"steady sensor data is read once");
            Check(Read(old,old,torn,next) is {Calls:6,Result:[{Value:60}]},"a reading changed midway is retried, even when its header is unchanged");
            Check(Read(old,next,next,next) is {Calls:6,Result:[{Value:60}]},"a header changed midway is retried");
            Check(Read(old,old,torn,old,old,torn) is {Calls:6,Result:[]},"data that keeps changing is not used");
            Check(Read(old,old[..100]).Result.Length==0 && Read(new byte[10]).Result.Length==0 && Read(new byte[360],old).Result.Length==1,"short data is refused and a late header is retried");
            var random=new Random(1);
            for(int i=0;i<20000;i++)
            {
                var bad=Block(50,1000); for(int k=random.Next(1,5);k>0;k--) bad[random.Next(48)]=(byte)random.Next(256);
                if(Temperatures.Parse(bad.AsSpan(0,random.Next(361)),1001).Any(s=>s.Value is not (>0 and <255))) throw new Exception("bad sensor value");
            }
            Check(true,"20,000 damaged headers handled safely");
        }
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0]=="--live") { UndoTests.Live(args); return; }
            if (args.Length == 2 && args[0]=="--signin") { SignInTest.Run(args[1]); return; }
            if (args.Length > 0 && args[0]=="--undo") { UndoTests.Run(); return; }
            UndoTests.Run();
            CheckOptimize();
            CheckDeltas();
            var gpuInstance = "pid_1_luid_0x1_0x2_phys_0_eng_1_engtype_3D";
            Check(GpuEngineLogic.TryParse(gpuInstance, out var gpuKey) && gpuKey == new GpuEngineKey(new(1, 2), 0, 1), "GPU instance parse");
            Check(!GpuEngineLogic.TryParse("pid_bad_luid_0x1_0x2_phys_0_eng_1_engtype_3D", out _), "reject malformed GPU instance");
            var gpuSamples = new GpuEngineSample[]
            {
                new(gpuInstance, 20),
                new(gpuInstance.Replace("pid_1_", "pid_2_"), 30),
                new(gpuInstance.Replace("eng_1_", "eng_2_"), 40),
                new(gpuInstance.Replace("0x2_", "0x3_"), 110),
                new(gpuInstance, double.NaN),
                new("invalid", 99)
            };
            var gpuTotals = GpuEngineLogic.Aggregate(gpuSamples);
            Check(gpuTotals.Count == 2 && gpuTotals[new GpuLuid(1, 2)] == 50 && gpuTotals[new GpuLuid(1, 3)] == 100, "GPU engine aggregation");
            var idleGpuTotals = GpuEngineLogic.Aggregate(new[] { new GpuEngineSample(gpuInstance, 0) });
            Check(idleGpuTotals.Count == 1 && idleGpuTotals[new GpuLuid(1, 2)] == 0, "GPU idle remains valid zero");
            var invalidGpuTotals = GpuEngineLogic.Aggregate(new[] { new GpuEngineSample(gpuInstance, -1), new GpuEngineSample(gpuInstance, double.PositiveInfinity), new GpuEngineSample("invalid", 0) });
            Check(invalidGpuTotals.Count == 0, "GPU invalid samples excluded");
            Check(GpuEngineLogic.Aggregate(Array.Empty<GpuEngineSample>()).Count == 0, "GPU empty sample set");
            using (var gpuCounter = new GpuCounter()) { gpuCounter.TryRead(out _); Thread.Sleep(1500); if (gpuCounter.TryRead(out var liveGpu)) { var parsed = liveGpu.Count(x => GpuEngineLogic.TryParse(x.Instance, out _)); Console.WriteLine($"GPU PDH diagnostic: {liveGpu.Count} valid values, {parsed} parsed instances"); } else Console.WriteLine("GPU PDH diagnostic: unavailable or still priming"); }
            var data=new byte[360];
            void Int(int pos,int value)=>BitConverter.GetBytes(value).CopyTo(data,pos);
            Int(0,0x48576953); Int(4,1); Int(12,1000); Int(32,44); Int(36,316); Int(40,1); Int(44,1);
            System.Text.Encoding.ASCII.GetBytes("CPU Package").CopyTo(data,56);
            data[312]=176; data[313]=67;
            BitConverter.GetBytes(54.5).CopyTo(data,328);
            Check(Temperatures.Parse(data,1001).Single().Name.Contains("CPU Package"),"package sensor");
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            var temp=new Temperatures();
            var cpu=Temperatures.Parse(data,1000).Single();
            var gpu=new Temperatures.Sample("win:4","GPU",false,70);
            Check(temp.Summarize([cpu],0).Detail.Contains("GPU unavailable"),"CPU alone reports missing GPU");
            var both=temp.Summarize([cpu with {Value=40},gpu],2000).Detail;
            Check(both.Contains("Peak 60s  54.5") && both.Contains("Peak 60s  70.0"),"per-sensor peaks");
            Check(!temp.Summarize([cpu with {Value=40}],60000).Detail.Contains("54.5"),"peak expires at 60 seconds");
            var restored=temp.Summarize([gpu with {Value=30}],62000).Detail;
            Check(restored.Contains("CPU unavailable") && !restored.Contains("70.0"),"disconnected sensor resets");
            var identityDetail = new Temperatures().Summarize([new Temperatures.Sample("win:1", "AMD A", false, 50), new Temperatures.Sample("win:1", "AMD duplicate", false, 50), new Temperatures.Sample("win:2", "AMD B", false, 50), new Temperatures.Sample("hw:1:hotspot", "AMD hotspot", false, 50)], 1000).Detail;
            Check(identityDetail.Contains("AMD A") && !identityDetail.Contains("AMD duplicate") && identityDetail.Contains("AMD B") && identityDetail.Contains("AMD hotspot"), "deduplicate exact keys only");
            Check(temp.Summarize([],64000).State=="Unavailable","no sensors available");
            Check(Temperatures.Parse(data,1011).Length==0,"expired sensor");
            data[313]=70;
            Check(Temperatures.Parse(data,1001).Length==0,"reject Fahrenheit");
            data[313]=67;
            Int(40,int.MaxValue);
            Check(Temperatures.Parse(data,1001).Length==0,"corrupt count");
            // HWiNFO 8.60 layout: version 2, 48-byte header and 460-byte readings. Field offsets match version 1.
            var v2=new byte[48+460*2];
            void Int2(int pos,int value)=>BitConverter.GetBytes(value).CopyTo(v2,pos);
            Int2(0,0x53695748); Int2(4,2); Int2(8,1); Int2(12,1000); Int2(32,48); Int2(36,460); Int2(40,2);
            foreach(var (at,label,value) in new[]{(48,"CPU (Tctl/Tdie)",49.6),(508,"GPU Temperature",44.0)})
            {
                Int2(at,1); Int2(at+4,4);
                System.Text.Encoding.ASCII.GetBytes(label).CopyTo(v2,at+12);
                v2[at+268]=176; v2[at+269]=67;
                BitConverter.GetBytes(value).CopyTo(v2,at+284);
            }
            var current=Temperatures.Parse(v2,1001);
            Check(current.Length==2 && current[0].Cpu && current[0].Value==49.6 && !current[1].Cpu && current[1].Value==44,"version 2 sensors");
            Int2(4,3);
            Check(Temperatures.Parse(v2,1001).Length==0,"reject unknown version");
            Int2(4,2);
            Check(Temperatures.Extent(v2,16273408)==v2.Length,"large mapping reads only sensor data");
            Check(Temperatures.Extent(v2,v2.Length-1)==0,"reject readings past mapping");
            Int2(36,460000); Int2(40,8192);
            Check(Temperatures.Extent(v2,long.MaxValue)==0,"reject oversized read");
            Check(Temperatures.Celsius(double.NaN)==null && Temperatures.Celsius(0)==null && Temperatures.Celsius(255)==null,"sensor sentinels");
            CheckStable();
            Environment.SetEnvironmentVariable("PERFORMANCE_STUDIO_TEST_DELAY_RAM",null);
            var direct = new AdapterChoice("1", "Local Area Connection* 7", "Wi-Fi Direct Virtual Adapter", false);
            var lan = new AdapterChoice("2", "Ethernet", "Realtek PCIe GbE Family Controller", true);
            var wifi = new AdapterChoice("3", "Wi-Fi", "TP-Link Wireless USB Adapter", true);
            Check(AdapterChoice.Select([direct,lan],direct.Id,null)==lan,"replace stale virtual choice with Ethernet");
            Check(AdapterChoice.Select([direct,lan with { HasGateway=false }],direct.Id,null)?.Id==lan.Id,"physical fallback");
            Check(AdapterChoice.Select([direct,wifi],lan.Id,null)==wifi,"Wi-Fi failover");
            Check(AdapterChoice.Select([lan,wifi],wifi.Id,null)==wifi,"stable tie");
            Check(AdapterChoice.Select([lan,wifi],wifi.Id,"ethernet")==lan,"explicit adapter");
            Check(AdapterChoice.Select([wifi],lan.Id,"Ethernet")==null,"no silent override fallback");
            Check(AdapterChoice.Select([],null,null)==null,"offline");
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            Check(Readings.Used(0,100)==100 && Readings.Used(100,100)==0 && Readings.Used(3,4)==25,"capacity percentages");
            Check(Readings.Rate(1024,false)=="1.0 KiB/s" && Readings.Rate(1048576,false)=="1.00 MiB/s" &&
                Readings.Rate(125000,true)=="1.000 Mbps" && Readings.Rate(0,false)=="0 B/s","rate units");
            var best = new TaskRow[5]; int count=0;
            var samples=Enumerable.Range(0,2000).Select(i=>(long)(i*137%741)).ToArray();
            foreach(var n in samples) Readings.Insert(best,ref count,new TaskRow("test",0,n));
            Check(count==5 && best.Select(x=>x.Bytes).SequenceEqual(samples.OrderDescending().Take(5)),"top five with ties");
            var pump = new Pump();
            SynchronizationContext.SetSynchronizationContext(pump);
            var w = new MainWindow();
            void Drain() => pump.Until(()=>w._cards.All(c=>!c.Busy));
            void Tick(int n) { for(int i=0;i<n;i++){w._clock.Next();Drain();} }
            w.Load(); Drain(); w.Load(); Drain();
            Tick(60);
            Console.WriteLine("60-tick counts: " + string.Join(",", WindowsSampler.Counts));
            Check(WindowsSampler.Counts.SequenceEqual(new[]{61,31,3,13,31,13,31,31}),"60 visible ticks + initial load");

            w.Set(WindowState.Minimized); Tick(14);
            Check(WindowsSampler.Counts[0]==61,"minimized throttling");
            Tick(1); Check(WindowsSampler.Counts[0]==62,"minimized refresh");
            w.Set(WindowState.Normal); Drain();
            Check(WindowsSampler.Counts[0]==63,"refresh on restore");
            var last = w._cards[2].LastSuccess;
            WindowsSampler.Fail=true;
            w.Pulse(true); Drain();
            Check(w.DiskBox.Text.StartsWith("Unavailable") && w._cards[2].LastSuccess==last,"failed read preserves success timestamp");
            WindowsSampler.Fail=false;
            var ram = w._cards[1];
            var freeze = ram.LastSuccess;
            ram.DelayNext=true;
            w.Pulse(true);
            for(int i=0;i<6;i++)
            {
                pump.Until(()=>w._cards.Where(c=>c!=ram).All(c=>!c.Busy));
                if(i>0 && i<5) Check(ram.Busy && ram.LastSuccess==freeze,"no overlapping RAM sample");
                Thread.Sleep(1000);
                w._clock.Next();
            }
            Check(w.MemoryBox.Text.StartsWith("Stale") && WindowsSampler.Counts[0]>=69,"delayed RAM goes stale while CPU advances");
            Drain();
            Check(w.MemoryBox.Text.StartsWith("Ready") && ram.LastSuccess>freeze,"automatic recovery");
            w.Close();
            Check(!w._clock.Running && w._stop.IsCancellationRequested,"close stops timer and signals cancellation");
        }
    }
}
