using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

internal static partial class V {
    const string Normal="nvlddmkm", Npcf=@"ACPI\NVDA0820\NPCF";
    const string Settings=@"Software\DockGpuFixV3";
    static readonly string Sys=Environment.SystemDirectory;
    static readonly Guid DisplayClass=new Guid("4D36E968-E325-11CE-BFC1-08002BE10318");
    public static bool Elevated() {
        return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { internal Guid id; internal uint pid; }
    [StructLayout(LayoutKind.Sequential)]
    struct Info { internal uint size; internal Guid cls; internal uint node; internal IntPtr reserved; }
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern uint CM_Locate_DevNodeW(out uint dn,string id,uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern uint CM_Get_DevNode_Status(out uint st,out uint prob,uint dn,uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern uint CM_Get_DevNode_PropertyW(uint node,ref PropertyKey key,out uint type,byte[] buf,ref uint sz,uint flags);
    [DllImport("setupapi.dll")]
    static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr cls,IntPtr owner);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode)]
    static extern bool SetupDiOpenDeviceInfoW(IntPtr list,string id,IntPtr win,uint flags,ref Info info);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiGetDevicePropertyW(IntPtr list,ref Info info,ref PropertyKey key,out uint type,byte[] buf,uint sz,out uint used,uint flags);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr list);
    [DllImport("kernel32.dll")]
    static extern bool GetSystemPowerStatus([Out] byte[] info);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool SetDllDirectoryW(string path);
    static uint LiveNode(string id) {
        uint dn,st,prob;
        Need(CM_Locate_DevNodeW(out dn,id,0)==0,"Device not found: " + (id==Npcf?"NPCF":"NVIDIA GPU"));
        Need(CM_Get_DevNode_Status(out st,out prob,dn,0)==0 && (st & 8)!=0 && prob==0,
                "Device failed to start: " + (id==Npcf?"NPCF":"NVIDIA GPU"));
        return dn;
    }
    static long LastArrival() {
        var k=new PropertyKey { id=new Guid("83da6326-97a6-4088-9453-a1923f573b29"), pid=102 };
        byte[] data=new byte[8]; uint size=8,type;
        Need(CM_Get_DevNode_PropertyW(LiveNode(Npcf),ref k,out type,data,ref size,0)==0 &&
                type==16 && size==8,"Cannot read the last NPCF arrival time.");
        return BitConverter.ToInt64(data,0);
    }
    static string ValidateDevice(string id,string svc) {
        var k = new PropertyKey { id=new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid=6 };
        var dn=LiveNode(id);
        byte[] buf=new byte[512]; uint size=(uint)buf.Length, type;
        Need(CM_Get_DevNode_PropertyW(dn,ref k,out type,buf,ref size,0)==0 && type==18,
                "Cannot read the CfgMgr32 device property.");
        string a=Encoding.Unicode.GetString(buf,0,(int)size).TrimEnd('\0');
        var list=SetupDiCreateDeviceInfoList(IntPtr.Zero,IntPtr.Zero);
        Need(list!=new IntPtr(-1) && list!=IntPtr.Zero,"Cannot open the SetupAPI list.");
        try {
            var dev=new Info(); dev.size=(uint)Marshal.SizeOf(typeof(Info));
            Need(SetupDiOpenDeviceInfoW(list,id,IntPtr.Zero,0,ref dev) && dev.node==dn,
                    "The device list changed. Stopped.");
            Array.Clear(buf,0,buf.Length);
            Need(SetupDiGetDevicePropertyW(list,ref dev,ref k,out type,buf,(uint)buf.Length,out size,0) && type==18,
                    "Cannot read the SetupAPI device property.");
            string b=Encoding.Unicode.GetString(buf,0,(int)size).TrimEnd('\0');
            Need(a==svc && b==svc,"Windows device service checks did not match expectations.");
            return a;
        } finally { SetupDiDestroyDeviceInfoList(list); }
    }

    [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern IntPtr SetupDiGetClassDevsW(ref Guid type, string bus, IntPtr win, uint flags);
    [DllImport("setupapi.dll",SetLastError=true)]
    static extern bool SetupDiEnumDeviceInfo(IntPtr set,uint pos,ref Info item);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set,ref Info item,StringBuilder data,uint len,out uint need);
    static List<string> DisplayIds(bool present) {
        Guid display=DisplayClass;
        var set=SetupDiGetClassDevsW(ref display,"PCI",IntPtr.Zero,present?2u:0u);
        Need(set!=IntPtr.Zero && set!=new IntPtr(-1),"Cannot open the PCI display device list.");
        var ids=new List<string>();
        try {
            for(uint i=0;;i++) {
                Info item=new Info();item.size=(uint)Marshal.SizeOf(typeof(Info));
                if(!SetupDiEnumDeviceInfo(set,i,ref item)) {
                    Need(Marshal.GetLastWin32Error()==259,"Device enumeration was interrupted.");break;
                }
                var id=new StringBuilder(512);uint required;
                Need(SetupDiGetDeviceInstanceIdW(set,ref item,id,512,out required),"Cannot read the GPU instance ID.");
                string str=id.ToString().ToUpperInvariant();
                if(!str.StartsWith(@"PCI\VEN_10DE&",StringComparison.Ordinal))continue;
                if(present) Need(PciId(str),"Unrecognized NVIDIA device. Stopped.");
                if(PciId(str)) ids.Add(str);
            }
        } finally {SetupDiDestroyDeviceInfoList(set);}
        return ids;
    }
    static byte[] NativeProperty(uint dn,uint pid,uint expected) {
        var k=new PropertyKey { id=new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),pid=pid };
        byte[] buf=new byte[8192];uint len=(uint)buf.Length, kind;
        Need(CM_Get_DevNode_PropertyW(dn,ref k,out kind,buf,ref len,0)==0 && expected==kind &&
             len>0 && len<=buf.Length && (expected!=7 || len==4),"Cannot verify the PCI address or location.");
        Array.Resize(ref buf,(int)len);return buf;
    }
    static void Map(List<Gpu> entries) {
        var ids=DisplayIds(true);
        Need(ids.Count==entries.Count,"Windows and NVIDIA report different GPU counts. Check Device Manager.");
        foreach(string id in ids) {
            var node=LiveNode(id);
            uint bus=BitConverter.ToUInt32(NativeProperty(node,23,7),0);
            uint addr=BitConverter.ToUInt32(NativeProperty(node,30,7),0);
            Need(bus<256 && addr>>16<32 && (addr&65535)<8,"PCI address unavailable.");
            var bdf=String.Format(CultureInfo.InvariantCulture,"00000000:{0:X2}:{1:X2}.{2:X1}",bus,addr>>16,addr&65535);
            var g=entries.SingleOrDefault(t=>HardwareMatch(t,id,bdf));
            Need(g!=null && g.Id==null,"Cannot uniquely match the PCI address and subsystem ID.");
            var locations=Encoding.Unicode.GetString(NativeProperty(node,37,0x2012)).ToUpperInvariant().Split('\0');
            var paths=locations.Where(x=>Regex.IsMatch(x,@"^PCIROOT\([0-9A-F]+\)(?:#PCI\([0-9A-F]{4}\))+$")).ToArray();
            Need(paths.Length==1,"No unique PCI location path.");
            g.Id=id;g.Path=paths[0];
            if(g.Desktop) g.Removal=BitConverter.ToUInt32(NativeProperty(node,33,7),0);
            ValidateDevice(id,Normal);
            using(var k=OpenDevice(id,false)) Need(Read(k)==Normal,"Unexpected display driver service. Stopped.");
        }
        Need(entries.All(g=>g.Id!=null),"One or more devices could not be matched.");
    }
    public static ProcessStartInfo SystemTool(string exe,string args) {
        return new ProcessStartInfo(Path.Combine(Sys,exe),args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Sys};
    }
    static string Smi(string args) {
        var config=SystemTool("nvidia-smi.exe",args);config.RedirectStandardOutput=true;config.RedirectStandardError=true;
        Need(File.Exists(config.FileName),"NVIDIA System32 tool nvidia-smi.exe not found.");
        using(var p=Process.Start(config)) {
            var data=p.StandardOutput.ReadToEndAsync();var err=p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(6000)) {try {p.Kill();}catch{} throw new Exception("NVIDIA query timed out. Check again later.");}
            Need(data.Wait(1000) && err.Wait(1000) && p.ExitCode==0 && String.IsNullOrWhiteSpace(err.Result),
                 "NVIDIA query failed. Check the driver and Device Manager.");
            return data.Result.Trim();
        }
    }
    static bool OnAC() {
        var a=new byte[12];return GetSystemPowerStatus(a) && a[0]==1;
    }
    static string ControllerHash() {
        string file=Path.Combine(Sys,@"drivers\nvpcf.sys");
        using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\nvpcf",false)) {
            string raw=key==null?null:key.GetValue("ImagePath",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            Need(String.Equals(raw,@"\SystemRoot\System32\drivers\nvpcf.sys",StringComparison.OrdinalIgnoreCase)
              || String.Equals(raw,file,StringComparison.OrdinalIgnoreCase)
              || String.Equals(raw,@"%SystemRoot%\System32\drivers\nvpcf.sys",StringComparison.OrdinalIgnoreCase),
              "Cannot confirm the NPCF driver path. Readings only.");
        }
        using(var h=SHA256.Create())
        using(var f=File.OpenRead(file)) return Hex(h.ComputeHash(f));
    }
    static string Stored() {
        using(var k=Registry.CurrentUser.OpenSubKey(Settings,false)) {
            return k==null?null:k.GetValue("Single",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
    }
    public static State Inspect() {
        var s=new State(); var report=new StringBuilder();
        try {
            Need(Environment.Is64BitProcess && Environment.OSVersion.Version.Build>=19041,
                 "Requires x64 Windows 10 version 2004 or newer.");
            var pending=Pending();
            if(pending.Count>0) {
                s.Recovery=pending.Count==1;
                s.Reason=s.Recovery ? "V3 found a temporary marker. If no repair is running, recover device settings first."
                   :"Multiple pending markers. No unique recovery target. Stopped.";
                return s;
            }
            var list=Parse(Smi(Query));
            foreach(var g in list.OrderByDescending(g=>g.Mobile)) report.AppendLine(g.Description).AppendLine();
            Identify(list,s);
            bool ac=OnAC();
            report.AppendLine("Driver "+s.Inside.Driver+"    "+(ac?"AC connected":"AC not confirmed"));
            Map(list);Topology(s);
            ValidateDevice(Npcf,"nvpcf");s.Arrival=LastArrival(); s.Controller=ControllerHash();
            Reference(s,Stored(),DateTime.UtcNow.Ticks);
            report.AppendLine("NPCF "+(Supported(s.Inside.Driver,s.Controller)?"build matched":"unverified build")+
                "    Baseline "+(s.Reference==0?"missing or expired":W(s.Reference)));
            bool idle=s.Outside==null || (s.Inside.Idle && s.Outside.Idle &&
                  Smi("--query-compute-apps=pid --format=csv,noheader,nounits").Length==0);
            Decide(s,ac,idle);s.Complete=true;
        } catch(Exception e) { s.Reason=e.Message; s.CanSave=s.CanFix=false; }
        finally {s.Report=report.ToString();}
        return s;
    }
    public static void SaveReference(State first) {
        Need(first.CanSave,"Cannot save a baseline in this state.");
        for(int i=0;i<2;i++) {
            Thread.Sleep(700); var b=Inspect();
            Need(b.CanSave && b.BaselineKey==first.BaselineKey && Same(first.Inside.Limit,b.Inside.Limit)
                && b.Arrival==first.Arrival,"Power, GPU or limit changed. Check again after readings stabilize.");
        }
        string saved=Record(first,DateTime.UtcNow.Ticks);
        using(var k=Registry.CurrentUser.CreateSubKey(Settings)) {k.SetValue("Single",saved,RegistryValueKind.String);k.Flush();}
        Need(Stored()==saved,"Could not save the baseline.");
    }
}
