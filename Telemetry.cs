using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Arkadia.GpuMonitor
{
    internal static class Util
    {
        internal static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        internal static string F(double? v, string fmt = "0.##") { return v.HasValue ? v.Value.ToString(fmt, Inv) : ""; }
        internal static double? Number(string s)
        {
            double v;
            return double.TryParse((s ?? "").Trim(), NumberStyles.Float, Inv, out v) && !Double.IsInfinity(v) && !Double.IsNaN(v) ? (double?)v : null;
        }
        internal static string Quote(string s)
        {
            s = s ?? "";
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        internal static string Csv(IEnumerable<string> values) { return String.Join(",", values.Select(Quote)); }
        internal static string[] ParseCsv(string line)
        {
            var result = new List<string>();
            var item = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                {
                    if (quoted && i + 1 < line.Length && line[i+1] == '"') { item.Append('"'); i++; }
                    else quoted = !quoted;
                }
                else if (c == ',' && !quoted) { result.Add(item.ToString().Trim()); item.Clear(); }
                else item.Append(c);
            }
            if (quoted) throw new FormatException("Unclosed CSV quote.");
            result.Add(item.ToString().Trim());
            return result.ToArray();
        }
        internal static StreamWriter Writer(string path)
        {
            var w = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(true));
            w.AutoFlush = true;
            return w;
        }
        internal static string SafeName(string v)
        {
            string s = Regex.Replace(v ?? "", @"[^a-zA-Z0-9_]+", "-").Trim('-','_');
            if (String.IsNullOrEmpty(s)) s = "Session";
            return s.Length > 40 ? s.Substring(0, 40) : s;
        }
        internal static string Flatten(string s) { return (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); }
    }

    internal sealed class Device
    {
        internal string Index, Name, Uuid, Bus, Driver, DeviceId;
        public override string ToString() { return Name + "  |  GPU " + Index; }
    }

    internal static class Smi
    {
        internal static string Find()
        {
            var paths = new List<string>();
            paths.Add(Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"));
            paths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvidia-smi.exe"));
            foreach (var path in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try { if (Path.IsPathRooted(path.Trim('"'))) paths.Add(Path.Combine(path.Trim('"'), "nvidia-smi.exe")); } catch { }
            }
            foreach (string path in paths) if (File.Exists(path)) return path;
            throw new FileNotFoundException("nvidia-smi.exe was not found. Install the NVIDIA display driver and try again.");
        }
        internal static Process Make(string exe, string args)
        {
            return new Process { StartInfo = new ProcessStartInfo(exe,args) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            } };
        }
        internal static string Query(string exe, string args)
        {
            using (var p = Make(exe,args))
            {
                p.Start();
                Task<string> stdout = p.StandardOutput.ReadToEndAsync();
                Task<string> stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(8000))
                {
                    try { p.Kill(); } catch { }
                    throw new TimeoutException("NVIDIA telemetry query timed out.");
                }
                if (!Task.WaitAll(new Task[] {stdout,stderr}, 3000)) throw new TimeoutException("NVIDIA output did not close.");
                if (p.ExitCode != 0) throw new InvalidOperationException("NVIDIA query failed: " + Util.Flatten(stderr.Result + " " + stdout.Result));
                return stdout.Result;
            }
        }
        internal static List<Device> Discover(string exe)
        {
            var r = new List<Device>();
            string s = Query(exe,"--query-gpu=index,name,uuid,pci.bus_id,driver_version,pci.device_id --format=csv,noheader,nounits");
            foreach (var line in s.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries))
            {
                var a = Util.ParseCsv(line);
                if (a.Length != 6 || !Regex.IsMatch(a[2], @"^GPU-[a-fA-F0-9-]+$")) continue;
                r.Add(new Device { Index=a[0],Name=a[1],Uuid=a[2],Bus=a[3],Driver=a[4],DeviceId=a[5] });
            }
            if (r.Count == 0) throw new InvalidOperationException("No NVIDIA GPU found by nvidia-smi.");
            return r;
        }

        internal static List<string> Fields(string exe)
        {
            var fields = new List<string> {"timestamp","uuid","pstate","utilization.gpu","utilization.memory",
                "clocks.current.graphics","clocks.current.sm","clocks.current.memory","temperature.gpu","power.draw",
                "power.limit","memory.used","memory.total","fan.speed"};
            string help = Query(exe,"--help-query-gpu");
            var known = new HashSet<string>(Regex.Matches(help, "\"([a-zA-Z0-9_.]+)\"").Cast<Match>().Select(m => m.Groups[1].Value),StringComparer.Ordinal);
            if (known.Contains("timestamp") && known.Contains("uuid"))
                fields = fields.Where(known.Contains).ToList();
            foreach (string f in new[]{"power.draw.instant","power.draw.average","voltage.gpu","voltage.graphics",
                "temperature.memory","clocks.current.video"})
                if (known.Contains(f)) fields.Add(f);
            foreach (string reason in new[]{"gpu_idle","applications_clocks_setting","sw_power_cap","hw_slowdown",
                "hw_thermal_slowdown","hw_power_brake_slowdown","sw_thermal_slowdown","sync_boost","board_limit","reliability","display_clock_setting"})
            {
                string current = "clocks_event_reasons." + reason, old = "clocks_throttle_reasons." + reason;
                if (known.Contains(current)) fields.Add(current);
                else if (known.Contains(old)) fields.Add(old);
            }
            return fields.Distinct().ToList();
        }
        internal static string Args(Device device, IEnumerable<string> fields, int interval)
        {
            return "-i " + device.Uuid + " --query-gpu=" + String.Join(",",fields) +
                " --format=csv,noheader,nounits" + (interval > 0 ? " --loop-ms=" + interval.ToString(Util.Inv) : "");
        }
    }

    // Only opens existing Afterburner monitoring data, with read-only rights.
    // Single-GPU matching intentionally refuses ambiguous sensor associations.
    internal sealed class AfterburnerSensor
    {
        private uint lastStamp;
        private DateTime lastChange = DateTime.MinValue;
        private readonly Device device;
        private readonly bool allowed;
        internal AfterburnerSensor(Device d, bool oneGpu) { device=d; allowed=oneGpu; }
        private static string ReadString(MemoryMappedViewAccessor v, long p, int n)
        {
            var bytes = new byte[n]; v.ReadArray(p,bytes,0,n);
            int k = Array.IndexOf(bytes,(byte)0);
            return Encoding.ASCII.GetString(bytes,0,k < 0 ? n : k).Trim();
        }
        internal void Read(out double? voltage, out double? effective)
        {
            voltage=null; effective=null;
            if (!allowed) return;
            try
            {
                using (var map = MemoryMappedFile.OpenExisting("MAHMSharedMemory", MemoryMappedFileRights.Read))
                using (var view = map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read))
                {
                    if (view.Capacity < 32 || view.ReadUInt32(0) != 0x4D41484D) return;
                    uint ver=view.ReadUInt32(4), header=view.ReadUInt32(8), count=view.ReadUInt32(12), stride=view.ReadUInt32(16);
                    uint stamp=view.ReadUInt32(20), gpuCount=view.ReadUInt32(24), gpuStride=view.ReadUInt32(28);
                    if (ver < 0x00020000 || header < 32 || header > 4096 || count > 4096 || stride < 1304 || stride > 16384 || gpuCount != 1 || gpuStride < 780 || gpuStride > 16384) return;
                    long gpuAt = (long)header + (long)count * stride;
                    if (gpuAt + gpuStride > view.Capacity) return;
                    string gpuIdentity = ReadString(view,gpuAt,260) + " " + ReadString(view,gpuAt+260,260) + " " + ReadString(view,gpuAt+520,260);
                    string model = Regex.Replace(device.Name ?? "",@"^NVIDIA\s+(GeForce\s+)?","",RegexOptions.IgnoreCase);
                    string id = (device.DeviceId ?? "").Replace("0x","");
                    string code = id.Length==8 ? id.Substring(0,4) : "";
                    bool idOk = code.Length==4 && gpuIdentity.IndexOf("DEV_"+code,StringComparison.OrdinalIgnoreCase)>=0 &&
                        gpuIdentity.IndexOf("VEN_10DE",StringComparison.OrdinalIgnoreCase)>=0;
                    bool modelOk = model.Length >= 5 && gpuIdentity.IndexOf(model,StringComparison.OrdinalIgnoreCase)>=0;
                    if (!idOk && !modelOk) return;
                    DateTime now=DateTime.UtcNow;
                    if (stamp == 0) return;
                    if (lastChange == DateTime.MinValue || stamp != lastStamp) { lastChange=now; lastStamp=stamp; }
                    if ((now-lastChange).TotalSeconds>6) return;
                    // Header time is normally epoch seconds; reject obviously stale values when plausible.
                    if (stamp > 1000000000 && stamp < 4102444800 && Math.Abs((now-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(stamp)).TotalSeconds)>10) return;
                    for (int i=0;i<count;i++)
                    {
                        long at = header+(long)i*stride;
                        string name = ReadString(view,at,260), units=ReadString(view,at+260,260);
                        bool isVoltage=Regex.IsMatch(name,@"^(GPU\s*\d*\s*(core\s*)?voltage|core voltage)$",RegexOptions.IgnoreCase);
                        bool isEffective=Regex.IsMatch(name,@"^(GPU\s*\d*\s*)?(core\s*)?effective clock$",RegexOptions.IgnoreCase);
                        if (!isVoltage && !isEffective) continue;
                        double value=view.ReadSingle(at+1300);
                        if (Double.IsNaN(value)||Double.IsInfinity(value)) continue;
                        if (isVoltage)
                        {
                            if (units.Equals("V",StringComparison.OrdinalIgnoreCase)) value*=1000;
                            else if (!units.Equals("mV",StringComparison.OrdinalIgnoreCase)) continue;
                            if (value>=100 && value<=2000) voltage=value;
                        }
                        else
                        {
                            if (units.Equals("GHz",StringComparison.OrdinalIgnoreCase)) value*=1000;
                            else if (!units.Equals("MHz",StringComparison.OrdinalIgnoreCase)) continue;
                            if (value>=0 && value<=6000) effective=value;
                        }
                    }
                    if(view.ReadUInt32(20)!=stamp) { voltage=null; effective=null; }
                }
            }
            catch { voltage=null; effective=null; } // Optional source: never fail core telemetry.
        }
    }

    internal sealed class Metric
    {
        internal readonly string Key, Display, Unit;
        internal Metric(string key,string display,string unit) { Key=key; Display=display; Unit=unit; }
    }

    internal sealed class Sample
    {
        internal DateTime Time;
        internal string NvidiaTime, PState, VoltageSource, EffectiveSource;
        internal readonly Dictionary<string,double?> Values = new Dictionary<string,double?>();
        internal readonly Dictionary<string,string> Reasons = new Dictionary<string,string>();
        internal double? Get(string k) { double? v; return Values.TryGetValue(k,out v)?v:null; }
        internal bool High { get { return Get("GPUUtilPercent").GetValueOrDefault(-1)>=90; } }
        internal static readonly Metric[] Metrics = {
            new Metric("GraphicsClockMHz","Core clock","MHz"),
            new Metric("EffectiveClockMHz","Effective clock","MHz"),
            new Metric("VoltageMV","GPU voltage","mV"),
            new Metric("PowerW","GPU power","W"),
            new Metric("InstantPowerW","Instant power","W"),
            new Metric("TemperatureC","GPU temperature","°C"),
            new Metric("GPUUtilPercent","GPU load","%"),
            new Metric("MemoryClockMHz","Memory clock","MHz"),
            new Metric("VRAMUsedMiB","VRAM used","MiB"),
            new Metric("MemoryUtilPercent","Memory controller","%"),
            new Metric("FanPercent","Fan speed","%"),
            new Metric("MemoryTemperatureC","Memory temperature","°C"),
            new Metric("PowerLimitW","Power limit","W")
        };
        internal static readonly string[] ReasonKeys={"gpu_idle","applications_clocks_setting","sw_power_cap","hw_slowdown",
            "hw_thermal_slowdown","hw_power_brake_slowdown","sw_thermal_slowdown","sync_boost","board_limit","reliability","display_clock_setting"};
        internal static Sample Parse(List<string> fields,string line,Device d)
        {
            var arr=Util.ParseCsv(line);
            if(arr.Length!=fields.Count) return null;
            var map=new Dictionary<string,string>();
            for(int i=0;i<arr.Length;i++) map[fields[i]]=arr[i];
            Func<string,string> val=k=>map.ContainsKey(k)?map[k]:"";
            if(val("uuid")!=d.Uuid || String.IsNullOrWhiteSpace(val("timestamp"))) return null;
            var s=new Sample{ Time=DateTime.Now,NvidiaTime=val("timestamp"),PState=val("pstate"),VoltageSource="",EffectiveSource="" };
            var mapping=new Dictionary<string,string>{
                {"GraphicsClockMHz","clocks.current.graphics"},{"PowerW","power.draw"},{"InstantPowerW","power.draw.instant"},
                {"TemperatureC","temperature.gpu"},{"GPUUtilPercent","utilization.gpu"},{"MemoryClockMHz","clocks.current.memory"},
                {"VRAMUsedMiB","memory.used"},{"MemoryUtilPercent","utilization.memory"},{"FanPercent","fan.speed"},
                {"MemoryTemperatureC","temperature.memory"},{"PowerLimitW","power.limit"} };
            foreach(var pair in mapping) s.Values[pair.Key]=Util.Number(val(pair.Value));
            if(!s.Get("PowerW").HasValue) s.Values["PowerW"]=Util.Number(val("power.draw.average"));
            var voltage=Util.Number(val("voltage.gpu")) ?? Util.Number(val("voltage.graphics"));
            if(voltage.HasValue && voltage.Value>=100 && voltage.Value<=2000){s.Values["VoltageMV"]=voltage;s.VoltageSource="nvidia-smi";}
            foreach(string reason in ReasonKeys)
            {
                string status=val("clocks_event_reasons."+reason);
                if(String.IsNullOrEmpty(status)) status=val("clocks_throttle_reasons."+reason);
                s.Reasons[reason]=status.Equals("Active",StringComparison.OrdinalIgnoreCase)?"Active":
                    status.Equals("Not Active",StringComparison.OrdinalIgnoreCase)?"Not Active":"";
            }
            return s;
        }
    }

    internal sealed class Stats
    {
        internal long Count;
        internal double Min,Max,Mean;
        internal void Add(double? v)
        {
            if(!v.HasValue) return; double x=v.Value;
            if(Count==0) Min=Max=Mean=x;
            else { Min=Math.Min(Min,x); Max=Math.Max(Max,x); Mean+=(x-Mean)/(Count+1); }
            Count++;
        }
        internal string ShowMin(){return Count>0?Util.F(Min,"0.#"):"—";}
        internal string ShowMax(){return Count>0?Util.F(Max,"0.#"):"—";}
        internal string ShowMean(){return Count>0?Util.F(Mean,"0.#"):"—";}
    }

    internal sealed class Session
    {
        internal readonly object Gate=new object();
        internal readonly Device Device;
        internal readonly string Label, Folder, Exe;
        internal readonly int Interval;
        internal readonly bool Demo, OneGpu;
        internal readonly CancellationTokenSource Cancel=new CancellationTokenSource();
        internal readonly DateTime Started=DateTime.Now;
        internal DateTime Ended;
        internal DateTime LastSample=DateTime.MinValue;
        internal long Samples,HighSamples,InvalidRows;
        internal int Events;
        internal string EventStatus="Checking Windows event log…", Failure="", VoltageSource="", State="Starting";
        internal Sample Current;
        internal readonly Dictionary<string,Stats> All=new Dictionary<string,Stats>(), High=new Dictionary<string,Stats>();
        internal readonly Dictionary<string,long> Active=new Dictionary<string,long>(), Valid=new Dictionary<string,long>(),
            HighActive=new Dictionary<string,long>(),HighValid=new Dictionary<string,long>();
        internal readonly Queue<Sample> History=new Queue<Sample>();
        internal List<string> Fields = new List<string>();
        internal Session(Device device,string label,string root,int interval,string exe,bool demo,bool oneGpu)
        {
            Device=device;Label=label;Interval=interval;Exe=exe;Demo=demo;OneGpu=oneGpu;
            Folder=Path.Combine(root,(demo?"DEMO-":"")+Started.ToString("yyyyMMdd-HHmmss-fff",Util.Inv)+"-"+Util.SafeName(label)+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
            foreach(var m in Sample.Metrics) { All[m.Key]=new Stats();High[m.Key]=new Stats(); }
            foreach(var k in Sample.ReasonKeys){Active[k]=Valid[k]=HighActive[k]=HighValid[k]=0;}
        }
        internal void Record(Sample s,StreamWriter writer)
        {
            var values=new List<string> {s.Time.ToString("o",Util.Inv),s.NvidiaTime,Device.Name,Device.Uuid,Device.Driver,Label,s.PState,s.High?"1":"0",s.VoltageSource,s.EffectiveSource};
            values.AddRange(Sample.Metrics.Select(m=>Util.F(s.Get(m.Key))));
            values.AddRange(Sample.ReasonKeys.Select(k=>s.Reasons.ContainsKey(k)?s.Reasons[k]:""));
            writer.WriteLine(Util.Csv(values));
            lock(Gate)
            {
                Current=s; Samples++; if(s.High) HighSamples++; LastSample=DateTime.Now; VoltageSource=s.VoltageSource;
                foreach(var m in Sample.Metrics){All[m.Key].Add(s.Get(m.Key)); if(s.High)High[m.Key].Add(s.Get(m.Key));}
                foreach(var k in Sample.ReasonKeys)
                {
                    string status;
                    if(!s.Reasons.TryGetValue(k,out status)||String.IsNullOrEmpty(status))continue;
                    Valid[k]++; if(status=="Active")Active[k]++;
                    if(s.High){HighValid[k]++;if(status=="Active")HighActive[k]++;}
                }
                History.Enqueue(s);while(History.Count>180)History.Dequeue();
            }
        }
        internal void Run()
        {
            Task eventTask=null;
            bool created=false;
            try
            {
                Directory.CreateDirectory(Folder); created=true;
                using(var w=Util.Writer(Path.Combine(Folder,"telemetry.csv")))
                {
                    var cols=new List<string>{"CapturedLocal","NvidiaTimestamp","GPU","GPU_UUID","Driver","SessionLabel","PState","HighLoad90Plus","VoltageSource","EffectiveClockSource"};
                    cols.AddRange(Sample.Metrics.Select(m=>m.Key)); cols.AddRange(Sample.ReasonKeys.Select(k=>"Limit_"+k));
                    w.WriteLine(Util.Csv(cols));
                    eventTask=Task.Run((Action)MonitorEvents);
                    lock(Gate)State="Recording";
                    if(Demo) RunDemo(w); else RunSmi(w);
                }
                if(!Cancel.IsCancellationRequested) throw new InvalidOperationException("Telemetry stream ended unexpectedly.");
            }
            catch(Exception e){lock(Gate) Failure=Util.Flatten(e.Message);}
            finally
            {
                Cancel.Cancel();
                if(eventTask!=null)
                {
                    try {eventTask.Wait();}catch(Exception e){lock(Gate)EventStatus="Event monitor failed: "+Util.Flatten(e.GetBaseException().Message);}
                }
                lock(Gate){Ended=DateTime.Now;State=String.IsNullOrEmpty(Failure)?"Stopped":"Error";}
                if(created)
                {
                    try{WriteSummary();}catch(Exception e){lock(Gate){Failure=(Failure+" Summary save failed: "+Util.Flatten(e.Message)).Trim();State="Error";}}
                }
            }
        }
        private void RunSmi(StreamWriter w)
        {
            Fields=Smi.Fields(Exe);
            // Verify the requested fields against the actual installed driver before streaming.
            if(Cancel.IsCancellationRequested)return;
            string test=Smi.Query(Exe,Smi.Args(Device,Fields,0));
            if(!test.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Any(l=>Sample.Parse(Fields,l,Device)!=null))
                throw new InvalidOperationException("NVIDIA returned no valid initial sample.");
            if(Cancel.IsCancellationRequested)return;
            var ab=new AfterburnerSensor(Device,OneGpu);
            using(var p=Smi.Make(Exe,Smi.Args(Device,Fields,Interval)))
            {
                var errors=new StringBuilder();
                p.ErrorDataReceived+=(sender,e)=>{if(e.Data!=null)lock(errors){if(errors.Length<4000)errors.AppendLine(e.Data);}};
                p.Start();p.BeginErrorReadLine();
                using(Cancel.Token.Register(()=>{try{if(!p.HasExited)p.Kill();}catch{}}))
                {
                    string line;
                    while(!Cancel.IsCancellationRequested && (line=p.StandardOutput.ReadLine())!=null)
                    {
                        if(Cancel.IsCancellationRequested)break;
                        Sample s;
                        try{s=Sample.Parse(Fields,line,Device);}catch(FormatException){s=null;}
                        if(s==null){lock(Gate)InvalidRows++;continue;}
                        double? v,effective;
                        ab.Read(out v,out effective);
                        if(!s.Get("VoltageMV").HasValue && v.HasValue){s.Values["VoltageMV"]=v;s.VoltageSource="MSI Afterburner";}
                        if(effective.HasValue){s.Values["EffectiveClockMHz"]=effective;s.EffectiveSource="MSI Afterburner";}
                        Record(s,w);
                    }
                    if(!p.WaitForExit(1500)){try{p.Kill();}catch{}p.WaitForExit(1500);}
                    if(!Cancel.IsCancellationRequested)
                    {
                        lock(errors)throw new InvalidOperationException("NVIDIA telemetry stopped. "+Util.Flatten(errors.ToString()));
                    }
                }
            }
        }
        private void RunDemo(StreamWriter w)
        {
            int n=0;
            while(!Cancel.IsCancellationRequested)
            {
                double t=n++*Interval/1000.0, busy=t%70<55?1:0;
                var s=new Sample{Time=DateTime.Now,NvidiaTime="SIMULATED",PState=busy==1?"P0":"P8",VoltageSource="SIMULATED",EffectiveSource="SIMULATED"};
                s.Values["GPUUtilPercent"]=busy==1?95+4*Math.Sin(t):4;
                s.Values["GraphicsClockMHz"]=busy==1?2870+30*Math.Sin(t*.6):315;
                s.Values["EffectiveClockMHz"]=busy==1?2800+20*Math.Sin(t):250;
                s.Values["VoltageMV"]=busy==1?1030+15*Math.Cos(t):830;
                s.Values["PowerW"]=busy==1?295+25*Math.Sin(t*.25):34;
                s.Values["InstantPowerW"]=busy==1?300+30*Math.Sin(t):35;
                s.Values["TemperatureC"]=busy==1?55+6*Math.Sin(t*.07):36;
                s.Values["MemoryClockMHz"]=busy==1?15001:405;
                s.Values["VRAMUsedMiB"]=busy==1?9500+300*Math.Sin(t*.1):1350;
                s.Values["MemoryUtilPercent"]=busy==1?55:2;
                s.Values["FanPercent"]=busy==1?44:0;
                s.Values["PowerLimitW"]=400;
                foreach(var k in Sample.ReasonKeys)s.Reasons[k]="Not Active";
                s.Reasons["gpu_idle"]=busy==0?"Active":"Not Active";
                s.Reasons["sw_power_cap"]=busy==1 && Math.Sin(t)>0.8?"Active":"Not Active";
                Record(s,w);
                Cancel.Token.WaitHandle.WaitOne(Interval);
            }
        }
        private void MonitorEvents()
        {
            try
            {
                using(var writer=Util.Writer(Path.Combine(Folder,"events.csv")))
                {
                    writer.WriteLine(Util.Csv(new[]{"TimeLocal","Provider","EventId","Level","RecordId","Message"}));
                    if(Demo){lock(Gate)EventStatus="DEMO — real event log not queried";return;}
                    var seen=new HashSet<long>();
                    Action scan=()=>{
                        try
                        {
                            string since=Started.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ",Util.Inv);
                            string xpath="*[System[TimeCreated[@SystemTime >= '"+since+"'] and (Provider[@Name='nvlddmkm'] or Provider[@Name='Display'] or Provider[@Name='Microsoft-Windows-WHEA-Logger'])]]";
                            var q=new EventLogQuery("System",PathType.LogName,xpath);
                            using(var reader=new EventLogReader(q))
                            {
                                EventRecord r;
                                while((r=reader.ReadEvent())!=null)
                                {
                                    using(r)
                                    {
                                        if(!r.RecordId.HasValue||seen.Contains(r.RecordId.Value))continue;
                                        if(r.ProviderName=="Display" && r.Id!=4101 && r.Level.GetValueOrDefault(0)>3)continue;
                                        string msg,level;
                                        try{msg=r.FormatDescription();}catch{msg="Event description unavailable";}
                                        try{level=r.LevelDisplayName??"";}catch{level=r.Level.HasValue?r.Level.Value.ToString(Util.Inv):"";}
                                        writer.WriteLine(Util.Csv(new[]{r.TimeCreated.HasValue?r.TimeCreated.Value.ToString("o",Util.Inv):"",r.ProviderName,
                                            r.Id.ToString(Util.Inv),level,r.RecordId.Value.ToString(Util.Inv),Util.Flatten(msg)}));
                                        seen.Add(r.RecordId.Value);
                                        lock(Gate)Events++;
                                    }
                                }
                            }
                            lock(Gate)EventStatus="System log checked at "+DateTime.Now.ToString("HH:mm:ss");
                        }
                        catch(Exception e){lock(Gate)EventStatus="Event log unavailable: "+Util.Flatten(e.Message);}
                    };
                    scan();
                    while(!Cancel.Token.WaitHandle.WaitOne(10000))scan();
                    scan();
                }
            }
            catch(Exception e){lock(Gate)EventStatus="Event log unavailable: "+Util.Flatten(e.Message);}
        }
        private void WriteSummary()
        {
            using(var w=Util.Writer(Path.Combine(Folder,"summary.txt")))
            {
                w.WriteLine("ARKADIA GPU MONITOR v1.0.1"+(Demo?" — SIMULATED DATA":""));
                w.WriteLine("Session: "+Label+" (operator label, not verified tuning)");w.WriteLine("GPU: "+Device.Name+" | "+Device.Uuid+" | "+Device.Bus);
                w.WriteLine("Driver: "+Device.Driver);w.WriteLine("Start: "+Started.ToString("o"));w.WriteLine("End: "+Ended.ToString("o"));
                w.WriteLine("Duration: "+(Ended-Started).ToString("c",Util.Inv));w.WriteLine("Requested sample interval: "+Interval+" ms");
                w.WriteLine("Samples: "+Samples+" | High load (GPU >=90%): "+HighSamples+" | Skipped invalid rows: "+InvalidRows);
                w.WriteLine("Status: "+State+" "+Failure);w.WriteLine("Relevant system events: "+Events+" | "+EventStatus);
                w.WriteLine("High load is a GPU utilisation filter, not automatic game detection. Statistics are sample-weighted and omit missing values.");
                w.WriteLine("Power is the reported NVIDIA board power, not wall power. Voltage/effective clock may be unavailable.");
                w.WriteLine("NVIDIA query fields: "+String.Join(",",Fields));
                w.WriteLine();
                w.WriteLine(String.Format("{0,-26} {1,8} {2,10} {3,10} {4,10} {5,8} {6,10} {7,10} {8,10}","Metric (unit)","N","Min","Mean","Max","High N","High min","High mean","High max"));
                foreach(var m in Sample.Metrics)
                {
                    var a=All[m.Key];var h=High[m.Key];
                    w.WriteLine(String.Format(Util.Inv,"{0,-26} {1,8} {2,10} {3,10} {4,10} {5,8} {6,10} {7,10} {8,10}",m.Display+" ("+m.Unit+")",a.Count,a.ShowMin(),a.ShowMean(),a.ShowMax(),h.Count,h.ShowMin(),h.ShowMean(),h.ShowMax()));
                }
                w.WriteLine();w.WriteLine("Clock limiting reasons: active / valid samples (all; high load). These may be normal GPU Boost behaviour.");
                foreach(string k in Sample.ReasonKeys)w.WriteLine(k+": "+Active[k]+"/"+Valid[k]+"; "+HighActive[k]+"/"+HighValid[k]);
                w.WriteLine();w.WriteLine("Log source: Windows System providers nvlddmkm, Display, WHEA-Logger; WHEA events are not necessarily GPU-related. No event count is a guarantee of hardware stability.");
            }
        }
    }
}
