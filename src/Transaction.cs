using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

// An interrupted run can be recovered from the same EXE without a working
// display driver. No registry path or service name is accepted from the caller.
internal static partial class V {
    const string Prefix="DockGpuFixV3_";
    const string Backups=Settings+@"\Snapshots";
    const string Warning="Recovery unconfirmed. Stay connected, wait 45 seconds, reopen V3 and check recovery status.";
    const string Already="Another operation is in progress. Check again when it finishes.";
    static RegistryKey OpenDevice(string id,bool write) {
        Need(PciId(id),"Invalid NVIDIA PCI device.");
        var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+id,write);
        Need(key!=null,"Local device not found.");
        try {
            Need(String.Equals(key.GetValue("ClassGUID") as string,DisplayClass.ToString("B"),StringComparison.OrdinalIgnoreCase),
                 "Device class changed. Stopped.");return key;
        } catch {key.Dispose();throw;}
    }
    static string Read(RegistryKey k) {
        Need(k.GetValueKind("Service")==RegistryValueKind.String,"Invalid or missing device Service value.");
        return (string)k.GetValue("Service");
    }
    static void Write(RegistryKey k,string value) {
        k.SetValue("Service",value,RegistryValueKind.String);k.Flush();
    }
    static string Token() {return Guid.NewGuid().ToString("N");}
    static string Mark(string id,string token) {
        Need(PciId(id) && Guid.ParseExact(token,"N").ToString("N")==token,"Invalid recovery marker.");
        return Prefix+Hash(id+"|"+token);
    }
    static string Ticket(string id,string token) {
        return "3|"+id+"|"+Normal+"|"+token+"|"+Mark(id,token);
    }
    static string VerifyTicket(string id,string ticket) {
        var p=(ticket??"").Split('|');
        Need(p.Length==5 && ticket==Ticket(id,p[3]),"Local backup missing or mismatched. Device unchanged.");
        return p[3];
    }
    static string RestoreToken(string id) {
        using(var b=Registry.LocalMachine.OpenSubKey(Backups,false)) {
            Need(b!=null,"No V3 backup found. Stopped.");
            return VerifyTicket(id,b.GetValue(Hash(id),null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
        }
    }
    static void Snapshot(string id,string token,RegistryKey k) {
        Need(Read(k)==Normal,"External GPU service changed.");
        using(var b=Registry.LocalMachine.CreateSubKey(Backups)) {
            b.SetValue(Hash(id),Ticket(id,token),RegistryValueKind.String);b.Flush();
        }
        Need(RestoreToken(id)==token && Read(k)==Normal,"Original value backup could not be verified.");
    }
    static List<string> Pending() {
        var ids=new List<string>();
        foreach(string id in DisplayIds(false)) {
            using(var k=OpenDevice(id,false)) {
                var current=k.GetValue("Service",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                if(current!=null && current.StartsWith(Prefix,StringComparison.Ordinal)) ids.Add(id);
            }
        }
        return ids;
    }
    internal static void Restore(Func<string> read,Action<string> write,string marker) {
        for(int i=0;i<4;i++) {
            string s;
            try {s=read();}catch{if(i==3)throw;Thread.Sleep(100);continue;}
            if(s==Normal) return;
            Need(s==marker && marker.StartsWith(Prefix,StringComparison.Ordinal),"Another program changed this value. It was left untouched.");
            try {write(Normal);if(read()==Normal)return;} catch {if(i==3)throw;}
            Thread.Sleep(100);
        }
        throw new Exception(Warning);
    }
    internal static void ProtectedChange(Func<string> read,Action<string> write,string marker,Action run) {
        Need(read()==Normal && marker.StartsWith(Prefix,StringComparison.Ordinal),"Unexpected current service.");
        try {
            write(marker);
            Need(read()==marker,"Temporary marker did not take effect.");
            run();
            Need(read()==marker,"The watchdog intervened or the device changed.");
        } finally { Restore(read,write,marker); }
    }
    static string EventName(string token) {return @"Local\DockGpuFixV3_"+Guid.ParseExact(token,"N").ToString("N");}
    internal static void MonitorParent(Process parent,EventWaitHandle ready,EventWaitHandle done,int timeout,Action restore) {
        var sw=Stopwatch.StartNew();
        try {
            ready.Set();
            while(!done.WaitOne(100) && !parent.HasExited && sw.ElapsedMilliseconds<timeout) {}
        } finally {restore();}
    }
    public static int Watch(string token,int pid,string idHash) {
        Need(Elevated(),"The watchdog needs administrator rights.");
        string events=EventName(token);
        var id=DisplayIds(true).Single(j=>Hash(j)==idHash);
        Need(RestoreToken(id)==token,"Watchdog backup mismatch.");
        using(var parent=Process.GetProcessById(pid))
        using(var ready=EventWaitHandle.OpenExisting(events+"Ready"))
        using(var done=EventWaitHandle.OpenExisting(events+"Done"))
        using(var k=OpenDevice(id,true)) {
            Need(Read(k)==Normal && !parent.HasExited,"Device state changed.");
            MonitorParent(parent,ready,done,38000,delegate{Restore(()=>Read(k),x=>Write(k,x),Mark(id,token));});
            return Read(k)==Normal?0:1;
        }
    }
    internal static bool Stable(ref long good,long ms,double watts,double goal) {
        if(watts<goal-0.1) good=-1;
        else if(good<0) good=ms;
        return good>=0 && ms-good>=700;
    }
    static void Restart(State before,string marker,Process guard,RegistryKey key) {
        Need(!guard.HasExited && Read(key)==marker && OnAC(),"Watchdog, power or device state changed.");
        ValidateDevice(before.Outside.Id,marker);ValidateDevice(before.Inside.Id,Normal);
        Need(LastArrival()==before.Arrival,"Controller changed.");
        var sw=Stopwatch.StartNew();
        using(var proc=Process.Start(SystemTool("pnputil.exe","/restart-device \""+Npcf+"\""))) {
            long good=-1;
            while(sw.ElapsedMilliseconds<24000) {
                Need(!guard.HasExited && OnAC() && Read(key)==marker,"Power or device changed. Restoring early.");
                if(!proc.HasExited) { Thread.Sleep(160); continue; }
                Need(proc.ExitCode==0,"NPCF restart failed with exit code "+proc.ExitCode+".");
                long arrival=0;
                try {arrival=LastArrival();} catch { }
                if(arrival<=before.Arrival) {Thread.Sleep(180);continue;}
                ValidateDevice(Npcf,"nvpcf");
                var cards=Parse(Smi(Query));
                var a=cards.SingleOrDefault(g=>g.Uuid==before.Inside.Uuid && g.Bus==before.Inside.Bus);
                var b=cards.SingleOrDefault(g=>g.Uuid==before.Outside.Uuid && g.Bus==before.Outside.Bus);
                Need(cards.Count==2 && a!=null && b!=null && a.Driver==before.Inside.Driver &&
                    Same(b.Limit,before.Outside.Limit),"GPU connection or external limit changed.");
                if(Stable(ref good,sw.ElapsedMilliseconds,a.Limit,before.Reference))return;
                Thread.Sleep(400);
            }
        }
        throw new Exception("Timed out waiting for NPCF or the baseline. Check again later. Avoid repeated retries.");
    }
    static void Guarded(State before) {
        string id=before.Outside.Id,token=Token(),marker=Mark(id,token),ev=EventName(token);
        using(var key=OpenDevice(id,true))
        using(var me=Process.GetCurrentProcess())
        using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,ev+"Ready"))
        using(var done=new EventWaitHandle(false,EventResetMode.ManualReset,ev+"Done")) {
            using(var existing=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+marker))
                Need(existing==null,"Service name collision. Stopped.");
            Snapshot(id,token,key);
            var si=new ProcessStartInfo(me.MainModule.FileName,"--watch "+token+" "+me.Id+" "+Hash(id)){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Sys};
            using(var guard=Process.Start(si)) {
                try {
                    var sw=Stopwatch.StartNew();
                    Need(ready.WaitOne(4800) && !guard.HasExited,"Watchdog did not start. Stopped.");
                    ValidateDevice(before.Inside.Id,Normal);ValidateDevice(id,Normal);
                    Need(LastArrival()==before.Arrival && OnAC() && RestoreToken(id)==token &&
                         !guard.HasExited && sw.ElapsedMilliseconds<5500,"Device, backup or power changed.");
                    ProtectedChange(()=>Read(key),x=>Write(key,x),marker,()=>Restart(before,marker,guard,key));
                } finally {
                    done.Set();
                    Need(guard.WaitForExit(3500) && Read(key)==Normal,Warning);
                    using(var other=OpenDevice(id,false)) Need(Read(other)==Normal,Warning);
                    Need(guard.ExitCode==0,"Original setting restored. Independent verification failed. Check again.");
                }
            }
        }
    }
    static string Recover() {
        var ids=Pending();Need(ids.Count==1,"No unique pending V3 marker. No changes made.");
        var id=ids[0];string marker=Mark(id,RestoreToken(id));
        using(var k=OpenDevice(id,true)) {
            Need(Read(k)==marker,"Marker does not match this PC's backup. No changes made.");
            Restore(()=>Read(k),x=>Write(k,x),marker);
        }
        using(var k=OpenDevice(id,false)) Need(Read(k)==Normal,Warning);
        return "Verified the original eGPU service nvlddmkm. Save your work, restart Windows normally and check both GPUs.";
    }
    internal static void Ready(State s,string pair) {
        Need(s.Complete && s.CanFix && s.Pair==pair,"Conditions changed or requirements not met. "+s.Reason);
    }
    public static string RunConfirmed(bool recovery,string pair) {
        Need(Elevated(),"Administrator rights are required.");
        using(var mutex=new Mutex(false,@"Global\DockGpuFixV3_OneOperation")) {
            bool held=false;
            try {
                try {held=mutex.WaitOne(0);} catch(AbandonedMutexException){held=true;}
                Need(held,Already);
                if(recovery)return Recover();
                var before=Inspect(); Ready(before,pair);
                Thread.Sleep(650); var latest=Inspect();Ready(latest,pair);
                Need(before.Arrival==latest.Arrival,"NPCF state changed. Check again.");
                try {Guarded(latest);}
                catch(Exception e) {
                    bool normal=false;
                    try {using(var k=OpenDevice(latest.Outside.Id,false))normal=Read(k)==Normal;}catch{}
                    throw new Exception(e.Message+"\r\n"+(normal?"Confirmed the original eGPU service.":Warning));
                }
                State after=null;
                for(int i=0;i<3;i++) {
                    Thread.Sleep(1150);after=Inspect();
                    Need(after.Inside!=null && after.Outside!=null && after.Controller!=null && after.Reference>0,
                        "Original setting restored. Dual GPU checks failed. "+after.Reason);
                    CheckAfter(latest,after);
                }
                return "Settings restored. Three checks passed.\r\nLaptop limit "+W(after.Inside.Limit)+
                    ", external limit "+W(after.Outside.Limit)+". These are ceilings. No load test was run.";
            } finally {if(held)mutex.ReleaseMutex();}
        }
    }
}
