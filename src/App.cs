using System;
using System.Drawing;
using System.Diagnostics;
using System.ComponentModel;
using System.Text;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Reflection;
using System.IO;
using System.Text.RegularExpressions;

[assembly:AssemblyTitle("eGPU Fix V3")]
[assembly:AssemblyProduct("eGPU Fix V3")]
[assembly:AssemblyDescription("Laptop GPU power limit diagnostics and one-time workaround (unofficial beta)")]
[assembly:AssemblyVersion("3.0.0.0")]
[assembly:AssemblyFileVersion("3.0.0.0")]

internal sealed class MainWindow : Form {
    static readonly Color Navy=Color.FromArgb(19,43,65), Green=Color.FromArgb(0,107,97),
        Muted=Color.FromArgb(77,99,119), Pale=Color.FromArgb(239,245,248);
    readonly Label status,reason;
    readonly Button refresh,save,fix,restore;
    readonly TextBox readout;
    State current;
    bool running;
    readonly string action,pair;
    Label TextAt(string t,int x,int y,int w,int h,float size,bool bold,Color fg) {
        var l=new Label{Text=t,Location=new Point(x,y),Size=new Size(w,h),AutoSize=false,
            Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),
            ForeColor=fg,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft};
        Controls.Add(l);return l;
    }
    Button Btn(string title,int x,int w,EventHandler handler) {
        var b=new Button{Text=title,Location=new Point(x,437),Size=new Size(w,40),
            Font=new Font("Segoe UI",10,FontStyle.Bold),FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=1;b.Click+=handler;Controls.Add(b);return b;
    }
    void Enable(Button b,bool active,bool primary) {
        b.Enabled=active;b.BackColor=active?(primary?Green:Color.White):Pale;
        b.ForeColor=primary&&active?Color.White:Green;
        b.FlatAppearance.BorderColor=active?Green:Color.FromArgb(223,231,237);
    }
    public MainWindow(string mode,string fingerprint) {
        action=mode;pair=fingerprint;
        SuspendLayout();AutoScaleDimensions=new SizeF(96f,96f);AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Segoe UI",10);BackColor=Color.White;ForeColor=Navy;
        ClientSize=new Size(748,542);Text="eGPU Fix V3   /   Laptop power limits   (Beta)";
        StartPosition=FormStartPosition.CenterScreen;MaximizeBox=false;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        TextAt("eGPU Fix V3",26,16,220,42,20,true,Navy);
        TextAt("NVIDIA laptop power limits",238,22,370,34,11,false,Muted);
        TextAt("Unofficial beta",591,23,145,32,10,true,Green);
        var line=new Panel {Location=new Point(29,71),Size=new Size(688,2),BackColor=Green};Controls.Add(line);
        status=TextAt("Checking GPUs...",26,86,700,35,14,true,Navy);
        reason=TextAt("",27,123,692,49,10.5f,false,Muted);
        readout=new TextBox{Location=new Point(30,182),Size=new Size(686,200),Multiline=true,ReadOnly=true,
            ScrollBars=ScrollBars.Vertical,BorderStyle=BorderStyle.FixedSingle,BackColor=Pale,
            ForeColor=Navy,Font=new Font("Segoe UI",10.5f),TabStop=true};
        Controls.Add(readout);
        TextAt("Save a baseline without the dock. Reconnect and check again. Keep power connected during repair.",27,389,694,37,9.45f,false,Muted);
        refresh=Btn("Check again",30,122,async (a,b)=>await RefreshData());
        save=Btn("Save baseline",166,154,async (a,b)=>await Save());
        fix=Btn("One-time repair",334,174,(a,b)=>Admin("--repair"));
        restore=Btn("Recover settings",522,194,(a,b)=>Admin("--restore"));
        TextAt("Checks are read-only. Repair saves a local backup. Recovery only handles a pending V3 change.",27,488,700,35,9.25f,false,Muted);
        Busy(true);FormClosing+=(o,e)=>{if(running)e.Cancel=true;};
        Shown+=async (o,e)=>{if(action=="")await RefreshData();else await ConfirmedWindow();};
        ResumeLayout(false);
    }
    void Busy(bool on) {
        running=on;UseWaitCursor=on;
        Enable(refresh,!on,false);
        Enable(save,!on && current!=null && current.CanSave,true);
        Enable(fix,!on && current!=null && current.CanFix,true);
        Enable(restore,!on && current!=null && current.Recovery,true);
    }
    internal void ShowState(State s) {
        current=s;status.Text=s.Recovery?"Check a previous repair":s.CanFix?"Laptop limit fell to default":
            s.CanSave?"Laptop GPU detected":s.Outside!=null?"Dual GPU readings":"Check results";
        reason.Text=s.Reason;readout.Text=s.Report.Length>0?s.Report.TrimEnd():s.Reason;
        readout.SelectionStart=0;readout.ScrollToCaret();
    }
    async Task RefreshData() {
        Busy(true);status.Text="Checking GPU identities and power limits...";reason.Text="Reading device information only.";
        try {ShowState(await Task.Run(()=>V.Inspect()));}finally{Busy(false);}
    }
    bool Confirm(string message) {
        return MessageBox.Show(this,message,"Confirm this operation",MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    }
    void Error(Exception e) {
        MessageBox.Show(this,e.Message,"Operation stopped",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    async Task Save() {
        var s=current;
        if(!Confirm("Is the dock disconnected? Check the original charger and performance mode.\r\n\r\nV3 will recheck "+
            s.Inside.Name+" and save "+V.W(s.Inside.Limit)+" as your new baseline. This replaces your previous record and does not change power settings."))return;
        Busy(true);status.Text="Resampling the limit...";
        try {await Task.Run(()=>V.SaveReference(s));}
        catch(Exception e) {Error(e);}
        await RefreshData();
    }
    async void Admin(string mode) {
        Busy(true);
        try {
            string args=mode+(mode=="--repair"?" "+current.Pair:"");
            status.Text="Review the administrator window";
            reason.Text="No repair will run until you confirm. You can cancel.";
            using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,args) {
                UseShellExecute=true, Verb="runas", WorkingDirectory=Environment.SystemDirectory})) {
                await Task.Run(()=>p.WaitForExit());
            }
        } catch(Win32Exception e) {if(e.NativeErrorCode!=1223)Error(e);}
        catch(Exception e) {Error(e);}
        await RefreshData();
    }
    async Task ConfirmedWindow() {
        bool recovery=action=="--restore";
        try {
            V.Need(V.Elevated(),"Start from the main window and confirm the administrator prompt.");
            var s=await Task.Run(()=>V.Inspect()); ShowState(s);
            string prompt;
            if(recovery) {
                V.Need(s.Recovery,"No unique pending V3 change. No recovery performed.");
                prompt="Only the exact eGPU Service marker matching the local backup will be restored.\r\nHas the previous run stopped for at least 45 seconds? Proceed with recovery?";
            } else {
                V.Ready(s,pair);
                prompt="Laptop  "+s.Inside.Name+"   "+V.W(s.Inside.Limit)+"\r\nBaseline  "+V.W(s.Reference)+
                    "\r\nExternal  "+s.Outside.Name+"   "+V.W(s.Outside.Limit)+
                    "\r\n\r\nThis unofficial workaround backs up and temporarily changes the eGPU device Service, restarts the NVIDIA platform controller and restores the original value. Power loss or interruption may prevent the eGPU from starting and require recovery."+
                    "\r\n\r\nCheck both GPU identities. Use the same AC adapter and power mode as the baseline. Save your work and exit GPU tasks. Do not disconnect, suspend or power off during repair.\r\nRun once?";
            }
            UseWaitCursor=false;
            if(!Confirm(prompt))return;
            status.Text=recovery?"Restoring the original device setting...":"Backing up, restarting NPCF and verifying both cards...";
            reason.Text="Stay connected to power and the dock until the result appears.";
            UseWaitCursor=true;
            string result=await Task.Run(()=>V.RunConfirmed(recovery,pair));
            UseWaitCursor=false;
            MessageBox.Show(this,result,"Completed",MessageBoxButtons.OK,MessageBoxIcon.Information);
        } catch(Exception e) {UseWaitCursor=false;Error(e);}
        finally {running=false;Close();}
    }
}
internal static partial class V {
    [STAThread]
    static int Main(string[] a) {
        bool guard=a.Length>0 && a[0]=="--watch";
        bool check=a.Length==1 && a[0]=="--check";
        try {
            Need(SetDllDirectoryW(""),"Could not initialize the system library path.");
            if(guard) {
                if(a.Length!=4)return 1;
                return Watch(a[1],Int32.Parse(a[2]),a[3]);
            }
            if(check) {
                var state=Inspect();
                using(var log=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))
                    log.WriteLine(state.Info);
                return state.Recovery?2:state.CanFix?3:state.CanSave?4:0;
            }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Need(a.Length==0 || (a.Length==1 && a[0]=="--restore") ||
                (a.Length==2 && a[0]=="--repair" && Regex.IsMatch(a[1],@"\A[0-9A-F]{64}\z")),"Invalid arguments. Double-click the application to start.");
            Application.Run(new MainWindow(a.Length==0?"":a[0],a.Length==2?a[1]:""));return 0;
        } catch(Exception e) {
            if(!guard && !check)MessageBox.Show(e.Message,"eGPU Fix V3");return 1;
        }
    }
}
