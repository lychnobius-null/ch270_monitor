using System;
using LibreHardwareMonitor.Hardware;

sealed class Sensors : IReader
{
    readonly Computer pc=new Computer { IsCpuEnabled=true, IsMotherboardEnabled=true };
    readonly Options opt;
    internal Sensors(Options options)
    {
        opt=options;
        try { pc.Open(); Read(); } // Prime load and energy deltas.
        catch { Dispose(); throw; }
    }

    void Visit(IHardware h, Sample r)
    {
        h.Update();
        if(h.HardwareType==HardwareType.Cpu) {
            foreach(var s in h.Sensors) {
                if(!s.Value.HasValue) continue;
                double v=s.Value.Value;
                switch(s.SensorType) {
                    case SensorType.Load: if(s.Name=="CPU Total") r.Load=v; break;
                    case SensorType.Power: if(s.Name=="Package") r.Power=v; break;
                    case SensorType.Temperature:
                        if(v>0 && (s.Name=="Core (Tdie)" ||
                            (s.Name=="Core (Tctl/Tdie)" && double.IsNaN(r.Temp)))) r.Temp=v;
                        break;
                    case SensorType.Clock:
                        if(s.Name==(opt.Clock=="average"?"Cores (Average)":"Cores (Average Effective)"))
                            r.Clock=v;
                        break;
                }
            }
        } else if(h.HardwareType==HardwareType.SuperIO) {
            foreach(var s in h.Sensors)
                if(s.SensorType==SensorType.Fan && s.Name==opt.Fan && s.Value.HasValue)
                    r.Fan=s.Value.Value;
        }
        foreach(var child in h.SubHardware) Visit(child,r);
    }

    public Sample Read()
    {
        var r=new Sample();
        foreach(var h in pc.Hardware) Visit(h,r);
        return r;
    }

    public void Dispose() { pc.Close(); }
}
