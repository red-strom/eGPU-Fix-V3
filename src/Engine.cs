// Portable eGPU power limit diagnostic. No device-specific IDs are compiled in.
// Native x64, .NET Framework 4.8 / C# 5. See README for supported profiles.
using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading;

internal sealed class Gpu {
    public string Name, Uuid, Bus, Driver, Chip, Sub, Id, Path;
    public double Default, Limit, Max, Load, Memory;
    public bool NoDisplay;
    public bool Mobile {get{return Regex.IsMatch(Name,@"^NVIDIA GeForce RTX [345]0[0-9]{2}(?: Ti)? Laptop GPU$");}}
    public bool Desktop {get{return Regex.IsMatch(Name,@"^NVIDIA GeForce RTX [2345]0[0-9]{2}(?: Ti)?(?: SUPER)?$");}}
    public string Fingerprint {
        get {return V.Hash(String.Join("|",Name,Uuid,Bus,Chip,Sub,Id,Path,Driver,Removal.ToString(CultureInfo.InvariantCulture),V.F(Default),V.F(Max)));}
    }
    public int Depth { get {return Regex.Matches(Path,@"#PCI\(").Count;} }
    public uint Removal;
    public string Description {
        get {return Name + "\r\nEnforced " + V.W(Limit) + "    Default " + V.W(Default) + "    Maximum " + V.W(Max);}
    }
    public bool Idle {get{return NoDisplay && Load<=5 && Memory<64;}}
}

internal sealed class State {
    public Gpu Inside, Outside;
    public string Controller, Stamp;
    public double Reference;
    public long Arrival;
    public bool CanFix, CanSave, Recovery, Complete;
    public string Reason, Report;
    public string Info {get{return Report + "\r\n" + Reason;}}
    public string Pair {
        get {return V.Hash(Inside.Fingerprint + Controller + (Outside==null?"":Outside.Fingerprint) +
                 (Outside==null?"":V.F(Outside.Limit)) + V.F(Reference) + Stamp);}
    }
    public string BaselineKey {get{return V.Hash(Inside.Fingerprint+Controller);}}
}

internal static partial class V {
    public static void Need(bool ok,string reason) { if(!ok) throw new InvalidOperationException(reason); }
    public static string Hash(string data) {
        using(var sha=SHA256.Create()) return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(data)));
    }
    public static string Hex(byte[] data) {return BitConverter.ToString(data).Replace("-","");}
    public static string F(double x) {return x.ToString("0.00", CultureInfo.InvariantCulture);}
    public static string W(double x) {return x.ToString("0.##", CultureInfo.InvariantCulture)+" W";}
    public static bool Same(double a,double b) {return Math.Abs(a-b)<0.11;}
    public static double Number(string x) {
        double d;
        Need(double.TryParse(x,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out d)
            && !Double.IsNaN(d) && !Double.IsInfinity(d) && d>=0,"A required numeric driver reading is missing.");
        return d;
    }
    public const string Query="--query-gpu=pci.bus_id,pci.device_id,pci.sub_device_id,name,power.default_limit,enforced.power.limit,power.max_limit,display_active,utilization.gpu,memory.used,uuid,driver_version --format=csv,noheader,nounits";
    public static List<Gpu> Parse(string result) {
        var list=new List<Gpu>();
        foreach(string row in result.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)) {
            string[] t=row.Split(',').Select(s=>s.Trim()).ToArray();
            Need(t.Length==12 && Regex.IsMatch(t[0],@"^00000000:[0-9a-fA-F]{2}:[01][0-9a-fA-F]\.[0-7]$")
                && Regex.IsMatch(t[1],@"^0[xX][0-9a-fA-F]{4}10[Dd][Ee]$")
                && Regex.IsMatch(t[2],@"^0[xX][0-9a-fA-F]{8}$")
                && Regex.IsMatch(t[10],@"^GPU-[a-fA-F0-9]{8}(?:-[a-fA-F0-9]{4}){3}-[a-fA-F0-9]{12}$")
                && Regex.IsMatch(t[11],@"^\d{3}\.\d{2}$"), "The driver returned incomplete device data.");
            var g=new Gpu {Name=t[3],Bus=t[0].ToUpperInvariant(),Chip=t[1].Substring(2,4).ToUpperInvariant(),
                Sub=t[2].Substring(2).ToUpperInvariant(),Uuid=t[10].ToUpperInvariant(),Driver=t[11],
                Default=Number(t[4]),Limit=Number(t[5]),Max=Number(t[6]),NoDisplay=t[7]=="Disabled",
                Load=Number(t[8]),Memory=Number(t[9])};
            Need(g.Default>=1 && g.Limit>=1 && g.Max<=1500 && g.Max>=g.Default && g.Limit<=g.Max+0.1 &&
                g.Load<=100 && !list.Any(j=>j.Bus==g.Bus || j.Uuid==g.Uuid),"Unexpected limits or duplicate GPU identity.");
            list.Add(g);
        }
        Need(list.Count>0,"No NVIDIA GPU was detected.");
        return list;
    }
    public static bool PciId(string id) {
        return id!=null && Regex.IsMatch(id,@"\APCI\\VEN_10DE&DEV_[0-9A-F]{4}&SUBSYS_[0-9A-F]{8}&REV_[0-9A-F]{2}\\[0-9A-F&]{1,100}\z");
    }
    public static void Identify(List<Gpu> list,State s) {
        Need((list.Count==1 || list.Count==2) && list.Count(g=>g.Mobile)==1,
            "Connect one RTX 30, 40 or 50 series laptop GPU and at most one desktop RTX.");
        s.Inside=list.Single(g=>g.Mobile);
        s.Outside=list.SingleOrDefault(g=>g!=s.Inside);
        if(s.Outside!=null) Need(s.Outside.Desktop && s.Outside.Driver==s.Inside.Driver,
            "The second GPU must be a supported desktop GeForce RTX on the same driver.");
    }
    public static bool HardwareMatch(Gpu g,string id,string bus) {
        return PciId(id) && g.Bus==bus && id.StartsWith(@"PCI\VEN_10DE&DEV_"+g.Chip+"&SUBSYS_"+g.Sub+"&REV_",StringComparison.Ordinal);
    }
    public static void Topology(State s) {
        var a=s.Inside;var b=s.Outside;
        Need(a.Depth>=1 && a.Depth<=2 && (b==null || ((b.Removal==2 || b.Removal==3) && b.Depth>=3 && b.Depth>a.Depth && a.Id!=b.Id &&
            !b.Path.StartsWith(a.Path+"#",StringComparison.Ordinal))),"The PCI paths do not clearly identify a removable external GPU. No changes made.");
    }
    // Exact controller binaries only. Second profile matches NVIDIA community discussion 1075.
    public static bool Supported(string driver,string hash) {
        return (driver=="621.47" && hash=="E443017CA11074A285B067A4FD2AFBAB16C44C093A8C4D26E415066E6C52989F") ||
            (driver=="610.74" && hash=="F4D49848837FF32DF09E5B77FC0699D338C002903070DEB581B7BDE771FC2803");
    }
    public static string Record(State s,long time) {
        return "3|"+s.BaselineKey+"|"+F(s.Inside.Limit)+"|"+time.ToString(CultureInfo.InvariantCulture);
    }
    public static void Reference(State s,string record,long now) {
        s.Reference=0; s.Stamp="";
        if(String.IsNullOrEmpty(record)) return;
        var p=record.Split('|'); long time;
        if(p.Length!=4 || p[0]!="3" || p[1]!=s.BaselineKey || !Int64.TryParse(p[3],out time)
           || time>now || time<now-TimeSpan.FromDays(30).Ticks) return;
        double target=Number(p[2]);
        if(target<s.Inside.Default+5 || target>s.Inside.Max+0.1) return;
        s.Stamp=Hash(record);s.Reference=target;
    }
    public static void Decide(State s,bool online,bool idle) {
        var a=s.Inside; var b=s.Outside;
        s.CanSave=false;s.CanFix=false;
        if(!Supported(a.Driver,s.Controller)) {s.Reason="Unverified driver or NPCF build. Readings only. Do not downgrade your driver.";return;}
        if(!online) {s.Reason="AC power not confirmed. Connect the laptop power supply and check again.";return;}
        if(b==null) {
            if(a.Limit<a.Default+5) {s.Reason="The laptop limit is too close to default. Check AC power, performance mode and the driver.";return;}
            s.CanSave=true;s.Reason="Only the laptop GPU is present. With the dock disconnected, check your power mode and save a baseline.";return;
        }
        if((s.Reference>0 && a.Limit>=s.Reference-0.1) || Same(a.Limit,a.Max)) {
            s.Reason="The laptop GPU is at its baseline or maximum. No repair needed.";return;
        }
        if(!Same(a.Limit,a.Default)) {s.Reason="The enforced limit does not match the default. This workaround does not apply.";return;}
        if(s.Reference==0) {s.Reason="No valid baseline. Disconnect the dock safely, use the original AC adapter and save a baseline first.";return;}
        if(!idle || !a.Idle || !b.Idle) {s.Reason="Exit GPU workloads and monitoring tools. Use the integrated graphics for the laptop screen.";return;}
        s.CanFix=true;s.Reason="The limit fell back to default. Check the GPU roles, AC adapter and performance mode before continuing.";
    }
    public static void CheckAfter(State before,State after) {
        Need(after.Complete && before.Outside!=null && after.Outside!=null && after.Pair==before.Pair &&
            Same(after.Outside.Limit,before.Outside.Limit),"The device, driver, baseline or external GPU limit changed. Verification failed.");
        Need(after.Inside.Limit>=before.Reference-0.1,"Device settings restored. The laptop GPU did not reach its baseline.");
    }
}
