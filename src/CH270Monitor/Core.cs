using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;

sealed class Options
{
    internal string Mode, Clock, Fan;
    internal int RefreshMs, FrequencySeconds, FanSeconds;

    static int Number(Dictionary<string,object> d, string key, int low, int high)
    {
        object v = d[key];
        if(!(v is int) || (int)v < low || (int)v > high)
            throw new InvalidDataException(key + " must be an integer in " + low + ".." + high);
        return (int)v;
    }

    static string Choice(Dictionary<string,object> d, string key, params string[] allowed)
    {
        string v = d[key] as string;
        if(Array.IndexOf(allowed,v)<0) throw new InvalidDataException("Invalid option: " + key);
        return v;
    }

    internal static Options Parse(string json)
    {
        var parser = new JavaScriptSerializer {MaxJsonLength=4096, RecursionLimit=4};
        var d = parser.DeserializeObject(json) as Dictionary<string,object>;
        if(d == null || d.Count != 6) throw new InvalidDataException("Expected six config.json keys.");
        return new Options {
            Mode = Choice(d,"mode","alternate","frequency","fan"),
            Clock = Choice(d,"clock","average","effective"),
            Fan = Choice(d,"fan","CPU Fan","CPU Optional Fan","System Fan #1","System Fan #2",
                         "System Fan #3","System Fan #4 / Pump"),
            RefreshMs = Number(d,"refreshMs",500,2000),
            FrequencySeconds = Number(d,"frequencySeconds",2,3600),
            FanSeconds = Number(d,"fanSeconds",2,3600)
        };
    }

    internal bool FanAt(long ms)
    {
        if(Mode!="alternate") return Mode=="fan";
        return ms % ((FrequencySeconds+FanSeconds)*1000L) >= FrequencySeconds*1000L;
    }
}

sealed class Sample
{
    internal double Load=double.NaN, Temp=double.NaN, Power=double.NaN,
                    Clock=double.NaN, Fan=double.NaN;

    internal bool PrimaryValid {
        get { return Load>=0 && Load<=100 && Temp>0 && Temp<125 && Power>0 && Power<500; }
    }
    internal bool HasClock { get { return Clock>0 && Clock<=7500; } }
    // Zero RPM can be a genuine fan stop. A missing channel is NaN.
    internal bool HasFan { get { return Fan>=0 && Fan<=9999; } }

    internal bool Select(bool wantFan, out bool fan)
    {
        fan = wantFan ? HasFan : !HasClock;
        return PrimaryValid && (HasClock || HasFan);
    }

    static int Round(double v) { return (int)Math.Round(v,MidpointRounding.AwayFromZero); }
    static void Put16(byte[] data, int offset, int n)
    {
        data[offset]=(byte)(n>>8);
        data[offset+1]=(byte)(n&255);
    }

    // CH series Gen2. Byte 0 is the report ID, not an extra prefix.
    internal byte[] Encode(bool rpm)
    {
        if(!PrimaryValid || !(rpm ? HasFan : HasClock)) throw new InvalidDataException("Missing reading");
        var b = new byte[64];
        byte[] header = {0x10,0x68,1,6,0x23,1};
        header.CopyTo(b,0);
        b[6]=(byte)(rpm?3:2);
        Put16(b,7,Round(Power));
        var temp=BitConverter.GetBytes((float)Temp);
        if(BitConverter.IsLittleEndian) Array.Reverse(temp);
        temp.CopyTo(b,10);
        b[14]=(byte)Round(Load);
        Put16(b,rpm?17:15,Round(rpm?Fan:Clock));
        int sum=0;
        for(int i=1;i<=39;i++) sum+=b[i];
        b[40]=(byte)(sum&255);
        b[41]=0x16;
        return b;
    }
}
