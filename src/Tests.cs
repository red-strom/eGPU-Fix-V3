// Offline tests. Entry point is Tests, not the GUI. No hardware or registry access.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Text;
using System.Globalization;

internal static partial class V {
    internal static string TestToken(string id,string ticket) {return VerifyTicket(id,ticket);}
    internal static string TestTicket(string id,string token) {return Ticket(id,token);}
    internal static string TestMark(string id,string token) {return Mark(id,token);}
}
internal static class Tests {
    const string Inner=@"PCI\VEN_10DE&DEV_ABCD&SUBSYS_01234567&REV_A1\1&EE&2&0000";
    const string Outer=@"PCI\VEN_10DE&DEV_DABC&SUBSYS_76543210&REV_A2\2&FF&1&0000";
    const string Mobile="00000000:04:00.0, 0xABCD10DE, 0x01234567, NVIDIA GeForce RTX 5070 Ti Laptop GPU, 65.00, 65.00, 140.00, Disabled, 0, 5, GPU-00000000-0000-0000-0000-000000000001, 621.47";
    const string Desktop="00000000:09:00.0, 0xDABC10DE, 0x76543210, NVIDIA GeForce RTX 3090, 350.00, 350.00, 350.00, Disabled, 0, 0, GPU-00000000-0000-0000-0000-000000000002, 621.47";
    const string Controller="E443017CA11074A285B067A4FD2AFBAB16C44C093A8C4D26E415066E6C52989F";
    const string Normal="nvlddmkm";
    static int cases;
    static void Check(bool yes,string name) {
        if(!yes)throw new Exception("FAIL "+name);
        ++cases; Console.WriteLine("ok "+name);
    }
    static void Reject(Action test,string name) {
        bool rejected=false;
        try{test();}catch{rejected=true;}
        Check(rejected,name);
    }
    static State Make(bool single=false,string text=null) {
        var g=V.Parse(text??(single?Mobile:Desktop+"\r\n"+Mobile));
        var s=new State{Controller=Controller,Complete=true};
        V.Identify(g,s);
        s.Inside.Id=Inner;s.Inside.Path="PCIROOT(0)#PCI(0100)#PCI(0000)";
        if(s.Outside!=null) {
            s.Outside.Id=Outer;s.Outside.Path="PCIROOT(0)#PCI(0200)#PCI(0100)#PCI(0000)";
            s.Outside.Removal=3;
        }
        V.Topology(s);return s;
    }
    static long now=DateTime.UtcNow.Ticks;
    static State Decide(Action<State> change,bool ac=true,bool idle=true) {
        var s=Make();s.Reference=130;
        change(s);V.Decide(s,ac,idle);return s;
    }
    static void Hardware() {
        Thread.CurrentThread.CurrentCulture=new CultureInfo("fr-FR");
        var a=Make(true);a.Inside.Limit=130;V.Decide(a,true,true);
        Check(a.CanSave && !a.CanFix,"single 130 / 140");
        var record=V.Record(a,now);
        var b=Make();V.Reference(b,record,now);V.Decide(b,true,true);
        Check(b.CanFix && !b.CanSave && b.Reference==130,"reversed order, 65 => 130");
        var c=Make(false,Mobile+"\n"+Desktop);V.Reference(c,record,now);V.Decide(c,true,true);
        Check(c.CanFix && c.Pair==b.Pair,"order-independent");
        Check(V.HardwareMatch(c.Inside,Inner,"00000000:04:00.0"),"address and hardware id");
        Check(!V.HardwareMatch(c.Inside,Outer,"00000000:04:00.0"),"wrong PCI device");
        Check(!V.HardwareMatch(c.Inside,Inner,"00000000:09:00.0"),"wrong bus");
        Check(!V.PciId(Outer+@"\Other") && !V.PciId(Inner+"\n"),"foreign registry path");
        var other=Make(false,(Mobile+"\n"+Desktop).Replace("5070 Ti","4080").Replace("3090","4070 Ti SUPER")
             .Replace("65.00","115.00").Replace("140.00","175.00"));
        other.Reference=175;V.Decide(other,true,true);
        Check(other.CanFix && other.Inside.Default==115,"different RTX hardware and wattage");
        V.Reference(other,record,now);Check(other.Reference==0,"different board baseline");
        V.Reference(b,record,now+TimeSpan.FromDays(31).Ticks);Check(b.Reference==0,"stale baseline");
        V.Reference(b,record,now-1);Check(b.Reference==0,"future baseline");
        V.Reference(b,record.Replace("130.00","150.00"),now);Check(b.Reference==0,"over max baseline");
        V.Reference(b,record.Replace("130.00","65.00"),now);Check(b.Reference==0,"no uplift baseline");
        b.Inside.Uuid+="X";V.Reference(b,record,now);Check(b.Reference==0,"changed UUID");
        Reject(()=>Make(false,Mobile+"\n"+Desktop+"\n"+Desktop),"duplicate card");
        Reject(()=>Make(false,Mobile.Replace("Laptop GPU","Desktop")),"missing laptop");
        Reject(()=>Make(false,Mobile+"\n"+Desktop.Replace("621.47","610.74")),"mixed drivers");
        Reject(()=>Make(false,Mobile+"\n"+Desktop+"\n"+Desktop.Replace("09:00","08:00").Replace("000002,","000003,")),"third GPU");
        Reject(()=>Make(false,Mobile.Replace("140.00","N/A")),"N/A power");
        Reject(()=>Make(false,Mobile.Replace("65.00","NaN")),"NaN power");
        Reject(()=>Make(false,Mobile.Replace("140.00","60.00")),"invalid ceiling");
        Reject(()=>Make(false,Mobile.Replace("GPU-0000","GPU-bad!")),"malformed UUID");
        Reject(()=>Make(false,"nvidia-smi failure"),"truncated response");
        b=Make();b.Outside.Path=b.Inside.Path;Reject(()=>V.Topology(b),"ambiguous topology");
        b=Make();b.Outside.Removal=1;Reject(()=>V.Topology(b),"fixed second card");
        b=Make(); b.Inside.Path=b.Outside.Path;Reject(()=>V.Topology(b),"unusual laptop slot");
        Check(!Decide(s=>s.Reference=0).CanFix,"no baseline");
        Check(!Decide(s=>s.Controller="unsupported").CanFix,"unknown NPCF");
        Check(!Decide(s=>s.Inside.Driver="999.99").CanFix,"unknown driver");
        Check(!Decide(s=>s.Inside.Limit=140).CanFix,"already at maximum");
        Check(!Decide(s=>s.Inside.Limit=130).CanFix,"already at reference");
        Check(!Decide(s=>s.Inside.Limit=100).CanFix,"not equal to default");
        Check(!Decide(s=>s.Outside.Memory=64).CanFix,"GPU memory");
        Check(!Decide(s=>s.Inside.NoDisplay=false).CanFix,"display active");
        Check(!Decide(s=>s.Outside.Load=6).CanFix,"busy GPU");
        Check(!Decide(s=>{},false,true).CanFix,"battery");
        Check(!Decide(s=>{},true,false).CanFix,"CUDA process");
        var pre=Decide(s=>{});var post=Decide(s=>s.Inside.Limit=140);
        V.CheckAfter(pre,post);Check(post.Outside.Limit==350,"successful restoration above reference");
        post.Outside.Limit=300;Reject(()=>V.CheckAfter(pre,post),"external limit changed");
        post=Decide(s=>{});Reject(()=>V.CheckAfter(pre,post),"cap not restored");
        post=Decide(s=>s.Outside.Id+="1");Reject(()=>V.Ready(post,pre.Pair),"swapped device after consent");
        long good=-1;
        Check(!V.Stable(ref good,8372,140,130)&&!V.Stable(ref good,8700,65,130)&&good<0,"transient success lost");
        Check(!V.Stable(ref good,9100,140,130)&&V.Stable(ref good,9900,140,130),"slow NPCF, stable ceiling");
    }
    static void Rollback() {
        string token=Guid.NewGuid().ToString("N"),marker=V.TestMark(Outer,token);
        string ticket=V.TestTicket(Outer,token);
        Check(V.TestToken(Outer,ticket)==token,"backup round trip");
        Reject(()=>V.TestToken(Inner,ticket),"wrong backup device");
        Reject(()=>V.TestToken(Outer,ticket.Replace("nvlddmkm","other")),"tampered original");
        Reject(()=>V.TestToken(Outer,null),"missing backup");
        Reject(()=>V.TestToken(Outer,ticket+"more"),"tampered marker");
        string service=Normal;int writes=0;Func<string> read=()=>service;
        Action<string> write=value=>{service=value;writes++;};
        V.ProtectedChange(read,write,marker,()=>{Check(service==marker,"temporary marker");});
        Check(service==Normal && writes==2,"success restored");
        Reject(()=>V.ProtectedChange(read,write,marker,()=>{throw new TimeoutException();}),"restart timeout");
        Check(service==Normal,"timeout restored");
        Reject(()=>V.ProtectedChange(read,x=>{throw new UnauthorizedAccessException();},marker,()=>{}),"access denied");
        Check(service==Normal,"denial unchanged");
        Reject(()=>V.ProtectedChange(read,x=>{service=x;if(x==marker)throw new Exception();},marker,()=>{}),"failure after write");
        Check(service==Normal,"restore after write failure");
        Reject(()=>V.ProtectedChange(read,write,marker,()=>{service="other";}),"foreign change");
        Check(service=="other","never overwrite foreign service");
        service=marker;Reject(()=>V.Restore(read,write,V.TestMark(Inner,token)),"marker from different card");
        int attempts=0;
        V.Restore(read,x=>{if(++attempts<3)throw new Exception();service=x;},marker);
        Check(service==Normal && attempts==3,"retry restores");
        V.Restore(read,write,marker);Check(service==Normal,"idempotent");
        service=marker;
        using(var ready=new ManualResetEvent(false))
        using(var done=new ManualResetEvent(false))
        using(var self=Process.GetCurrentProcess()) {
            V.MonitorParent(self,ready,done,160,()=>V.Restore(read,write,marker));
            Check(ready.WaitOne(0) && service==Normal,"watchdog timeout");
            ready.Reset();service=marker;
            var si=new ProcessStartInfo(self.MainModule.FileName,"--exit-child"){UseShellExecute=false,CreateNoWindow=true};
            using(var child=Process.Start(si)) {
                V.MonitorParent(child,ready,done,5000,()=>V.Restore(read,write,marker));
                Check(child.HasExited && service==Normal,"watched process exits without cleanup");
            }
        }
    }
    public static int Main(string[] args) {
        if(args.Length==1 && args[0]=="--exit-child"){Thread.Sleep(200);return 0;}
        try {Hardware();Rollback();Console.WriteLine("PASS: "+cases+" checks");return 0;}
        catch(Exception e) {Console.Error.WriteLine(e);return 1;}
    }
}
