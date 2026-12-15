using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class Conflict
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Entry {
        internal uint size,usage,pid;
        internal UIntPtr heap;
        internal uint module,threads,parent;
        internal int priority;
        internal uint flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] internal string name;
    }
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool Process32FirstW(IntPtr h,ref Entry e);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool Process32NextW(IntPtr h,ref Entry e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    internal static bool Present()
    {
        var h=CreateToolhelp32Snapshot(2,0);
        if(h==new IntPtr(-1)) throw new IOException("Cannot inspect process list");
        try {
            var e=new Entry {size=(uint)Marshal.SizeOf(typeof(Entry))};
            if(!Process32FirstW(h,ref e)) throw new IOException("Empty process list");
            do {
                if(string.Equals(e.name,"DeepCool.exe",StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(e.name,"CH270Test.exe",StringComparison.OrdinalIgnoreCase)) return true;
            } while(Process32NextW(h,ref e));
            if(Marshal.GetLastWin32Error()!=18) throw new IOException("Incomplete process list");
            return false;
        } finally { CloseHandle(h); }
    }
}

static class Log
{
    internal static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string FileName=Path.Combine(Root,"monitor.log");
    internal static void Write(string text)
    {
        try {
            if(File.Exists(FileName) && new FileInfo(FileName).Length>=524288) {
                File.Delete(FileName+".old");
                File.Move(FileName,FileName+".old");
            }
            File.AppendAllText(FileName,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+text+Environment.NewLine,Encoding.UTF8);
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
}

interface IReader : IDisposable { Sample Read(); }
interface IOutput : IDisposable { void Write(byte[] packet); }

sealed class Runner : IDisposable
{
    readonly Options opt;
    readonly Func<IReader> open;
    readonly IOutput screen;
    readonly Action<string> log;
    IReader sensors;
    string state;
    long previous=-1, origin=-1;
    int invalid;
    internal int Writes { get; private set; }

    internal Runner(Options o, Func<IReader> source, IOutput display, Action<string> logger)
    {
        opt=o; open=source; screen=display; log=logger;
    }

    void State(string s)
    {
        if(state!=s) log(s);
        state=s;
    }

    public void Dispose()
    {
        screen.Dispose();
        if(sensors!=null) {
            var old=sensors; sensors=null;
            try { old.Dispose(); } catch(Exception e) { log("Sensor close: "+e.Message); }
        }
        invalid=0; origin=-1;
    }

    // A large scheduling gap (including system sleep) invalidates both handles and sampling deltas.
    internal int Tick(long now, bool busy)
    {
        if(previous>=0 && now-previous>8000) {
            Dispose();
            State("Reopening after scheduling gap");
        }
        previous=now;
        if(busy) {
            Dispose();
            State("Paused: DeepCool.exe or CH270Test.exe present");
            return 2000;
        }
        Sample data;
        try {
            if(sensors==null) {
                sensors=open();
                return opt.RefreshMs;
            }
            data=sensors.Read();
        } catch(Exception e) {
            State("Sensors: "+e.Message);
            Dispose();
            return 5000;
        }
        bool rpm;
        bool request=opt.FanAt(origin<0 ? 0 : now-origin);
        if(!data.Select(request,out rpm)) {
            State("Invalid sensor readings: writes suspended. Check PawnIO and CPU sensors.");
            if(++invalid>=3) { Dispose(); return 5000; }
            return opt.RefreshMs;
        }
        invalid=0;
        try { screen.Write(data.Encode(rpm)); }
        catch(Exception e) {
            screen.Dispose();
            State("HID: "+e.Message);
            return 3000;
        }
        if(origin<0) origin=now;
        Writes++;
        State(!data.HasFan && opt.Mode!="frequency" ? "Missing fan, showing frequency" :
            !data.HasClock && opt.Mode!="fan" ? "Missing clock, showing RPM" : "Sending live reports");
        // Short commissioning trace only. No per-second logging during normal operation.
        if(Writes<=20) log(string.Format(CultureInfo.InvariantCulture,
            "TX {0} {1}  {2:F2} C  {3:F2} W  {4:F2}%  {5:F0} MHz  {6:F0} RPM",
            Writes,rpm?"RPM":"MHz",data.Temp,data.Power,data.Load,data.Clock,data.Fan));
        return opt.RefreshMs;
    }
}

static class Program
{
    const string Signal=@"Global\CH270Monitor.Stop.v1";
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr hwnd,string text,string title,uint flags);

    static void Run(Options o,EventWaitHandle stop)
    {
        var time=Stopwatch.StartNew();
        using(var runner=new Runner(o,delegate { return new Sensors(o); },new Display(),Log.Write)) {
            Log.Write("Started pid="+Process.GetCurrentProcess().Id+" mode="+o.Mode+" interval="+o.RefreshMs+
                " clock="+o.Clock+" fan="+o.Fan);
            while(!stop.WaitOne(0)) {
                long then=time.ElapsedMilliseconds;
                int wait;
                try { wait=runner.Tick(then,Conflict.Present()); }
                catch(Exception e) {
                    Log.Write("Loop: "+e.Message);
                    runner.Dispose();
                    wait=5000;
                }
                int remaining=(int)Math.Max(100L,wait-(time.ElapsedMilliseconds-then));
                if(stop.WaitOne(remaining)) break;
            }
            Log.Write("Stopping after "+runner.Writes+" reports");
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try {
            if(args.Length==1 && args[0]=="--stop") {
                EventWaitHandle running;
                if(EventWaitHandle.TryOpenExisting(Signal,out running))
                    using(running) running.Set();
                return 0;
            }
            if(args.Length!=0) throw new ArgumentException("Usage: CH270Monitor.exe [--stop]");
            bool created;
            using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,Signal,out created)) {
                if(!created) return 0;
                var o=Options.Parse(File.ReadAllText(Path.Combine(Log.Root,"config.json")));
                if(Environment.UserInteractive)
                    Tray.Run(stop,delegate { Run(o,stop); });
                else
                    Run(o,stop);
                return 0;
            }
        } catch(Exception e) {
            Log.Write("Startup: "+e.Message);
            MessageBoxW(IntPtr.Zero,e.Message,"CH270Monitor",0x10);
            return 1;
        }
    }
}
