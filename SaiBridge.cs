using System;
using System.Text;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// No hooks or global hotkeys. Only act on the exact, modified work file in the
// foreground copy of SAI2, and only after drawing has stopped.
static class SaiBridge {
    static readonly string Settings=Path.Combine(Paths.Home,"sai2-path.txt");
    public static string App=ResolveApp();
    static string ResolveApp() {
        string saved=Locations.Read(Settings);
        if(File.Exists(saved) && Locations.Same(Path.GetFileName(saved),"sai2.exe"))return saved;
        string env=Environment.GetEnvironmentVariable("SAI2_EXE");
        if(File.Exists(env))return Path.GetFullPath(env);
        return Locations.RunningExe("sai2");
    }
    public static bool ChooseApp(IWin32Window owner,bool always) {
        if(!always){
            if(!File.Exists(App)) App=ResolveApp();
            if(File.Exists(App))return true;
        }
        using(var dialog=new OpenFileDialog{Title="请选择绘画软件 sai2.exe",Filter="PaintTool SAI 2|sai2.exe",CheckFileExists=true,RestoreDirectory=true}){
            if(File.Exists(App))dialog.InitialDirectory=Path.GetDirectoryName(App);
            if(dialog.ShowDialog(owner)!=DialogResult.OK)return false;
            if(!Locations.Same(Path.GetFileName(dialog.FileName),"sai2.exe")){
                MessageBox.Show(owner,"请选择名为 sai2.exe 的程序。","SAI2 贴图同步");return false;
            }
            File.WriteAllText(Settings,dialog.FileName);
            App=dialog.FileName;
            return true;
        }
    }
    const int WM_COMMAND=0x111;
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w,StringBuilder text,int count);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr w);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr GetMenu(IntPtr w);
    [DllImport("user32.dll")] static extern IntPtr GetSubMenu(IntPtr menu,int position);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")] static extern uint GetMenuItemID(IntPtr menu,int position);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetMenuString(IntPtr menu,uint position,StringBuilder text,int length,uint flags);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr w,int msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref Idle info);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint tid,ref Gui info);
    [StructLayout(LayoutKind.Sequential)] struct Idle{public uint size,time;}
    [StructLayout(LayoutKind.Sequential)] struct Gui{public int size,flags;public IntPtr active,focus,capture,menu,move,caret;public int l,t,r,b;}
    [StructLayout(LayoutKind.Sequential)] struct Input {
        public uint type,alignment;
        public ushort key,scan;
        public uint flags,time;
        public UIntPtr extra;
        public ulong pad;
    }
    [DllImport("user32.dll",SetLastError=true)]static extern uint SendInput(uint n,Input[] events,int size);
    static Input Key(ushort vk,bool release){return new Input{type=1,key=vk,flags=release?2u:0u};}
    static readonly Input[] SaveChord={Key(0x11,false),Key(0x53,false),Key(0x53,true),Key(0x11,true)};
    public static string WindowPath(string path) {
        string full=Path.GetFullPath(path);
        return "("+full.Substring(0,2)+")"+full.Substring(2).Replace(@"\"," / ");
    }
    public static string Active(out IntPtr window) {
        window=GetForegroundWindow();
        if (window==IntPtr.Zero) return "";
        int pid;
        if(GetWindowThreadProcessId(window,out pid)==0)return "";
        try {using(var p=Process.GetProcessById(pid)){
            if(!String.Equals(p.ProcessName,"sai2",StringComparison.OrdinalIgnoreCase))return "";
        }} catch{return "";}
        var sb=new StringBuilder(1024);
        GetWindowText(window,sb,sb.Capacity);
        string title=sb.ToString();
        return title.StartsWith("PaintTool SAI Ver.2 ",StringComparison.Ordinal)?title:"";
    }
    public static bool Matches(string title,string full,out bool dirty) {
        // SAI2 distinguishes painting (*) from visibility-only edits (-).
        string suffix=title.EndsWith(" (*)",StringComparison.Ordinal)?" (*)":
            title.EndsWith(" (-)",StringComparison.Ordinal)?" (-)":"";
        dirty=suffix.Length!=0;
        return title.EndsWith(full+suffix,StringComparison.OrdinalIgnoreCase);
    }
    static int NativeSave(IntPtr w) {
        IntPtr menu=GetSubMenu(GetMenu(w),0);
        if(menu==IntPtr.Zero) return 0;
        for(int i=0;i<GetMenuItemCount(menu);i++){
            var s=new StringBuilder(180);
            GetMenuString(menu,(uint)i,s,s.Capacity,0x400);
            string label=s.ToString().Replace("&","").Replace(" ","").ToLowerInvariant();
            if(!label.EndsWith("\tctrl+s",StringComparison.Ordinal)
                || !(label.StartsWith("保存") || label.StartsWith("save\t") || label.StartsWith("上書き保存")))continue;
            uint id=GetMenuItemID(menu,i);
            if(id>0 && id<65535) return (int)id;
        }
        return 0;
    }
    static DateTime lastDown;
    static bool Drawing(){
        if((GetAsyncKeyState(1)&0x8000)!=0 || (GetAsyncKeyState(2)&0x8000)!=0 ||
           (GetAsyncKeyState(4)&0x8000)!=0 || Control.MouseButtons!=MouseButtons.None ||
           Control.ModifierKeys!=Keys.None) {lastDown=DateTime.UtcNow;return true;}
        return (DateTime.UtcNow-lastDown).TotalMilliseconds<320;
    }
    public static bool TrySave(IntPtr window,string path,double dirtyMs) {
        int pid;
        uint tid=GetWindowThreadProcessId(window,out pid);
        if (tid==0 || !IsWindowEnabled(window)) return false;
        var idle=new Idle{size=8};
        if(Drawing() || !GetLastInputInfo(ref idle)) return false;
        if(dirtyMs<1350 && unchecked((uint)Environment.TickCount-idle.time)<310)return false;
        var gui=new Gui{size=Marshal.SizeOf(typeof(Gui))};
        if(!GetGUIThreadInfo(tid,ref gui) || gui.active!=window || gui.menu!=IntPtr.Zero ||
            gui.capture!=IntPtr.Zero || gui.caret!=IntPtr.Zero || (gui.flags&0x1e)!=0)return false;
        try {using(var p=Process.GetProcessById(pid)){
            if(!String.Equals(p.MainModule.FileName,App,StringComparison.OrdinalIgnoreCase))return false;
        }} catch{return false;}
        int action=NativeSave(window);
        IntPtr current;
        bool dirty;
        if(!Matches(Active(out current),path,out dirty)||!dirty||window!=current)return false;
        if(action!=0){
            if(GetForegroundWindow()!=window)return false;
            bool posted=PostMessage(window,WM_COMMAND,(IntPtr)action,IntPtr.Zero);
            if(posted)Paths.Log("SAI2 保存菜单");
            return posted;
        }
        // The localized 2024 SAI2 build can use a custom menu. Send a single
        // Ctrl+S chord, never switch windows or bring a document to the front.
        int size=Marshal.SizeOf(typeof(Input));
        if(size!=40 || Drawing() ||
            GetForegroundWindow()!=window)return false;
        uint n=SendInput(4,SaveChord,size);
        if(n>0 && n<4)SendInput(2,new[]{Key(0x53,true),Key(0x11,true)},size);
        Paths.Log("SAI2 Ctrl+S / "+n);
        return n==4;
    }
}
