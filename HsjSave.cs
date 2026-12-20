using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// A new undo tile for this draft is the early edit notification. Never initiate
// a save based just on a window name, elapsed time or mouse movement.
sealed class HsjSave : IDisposable {
    static string Off=Path.Combine(Paths.Home,"fast-save.off");
    static volatile bool enabled=!File.Exists(Off);
    public static bool Enabled {
        get{return enabled;}
        set{if(value)File.Delete(Off);else File.WriteAllText(Off,"");enabled=value;}
    }
    public static string App(){
        try{
            foreach(var p in Process.GetProcessesByName("hsjpro"))using(p){
                if(p.MainWindowHandle!=IntPtr.Zero)return p.MainModule.FileName;
            }
        }catch{}
        var s=Registry.GetValue(@"HKEY_CLASSES_ROOT\HuashijiePro.File\shell\open\command","","") as string;
        if(!string.IsNullOrEmpty(s)){
            int end=s.IndexOf("hsjpro.exe",StringComparison.OrdinalIgnoreCase);
            if(end>=0){
                string exe=s.Substring(0,end+10).TrimStart('"');
                if(File.Exists(exe) && Locations.Same(Path.GetFileName(exe),"hsjpro.exe"))return exe;
            }
        }
        return "";
    }
    public static bool CanvasOpen(){
        foreach(var p in Process.GetProcessesByName("hsjpro"))using(p)
            if(p.MainWindowHandle!=IntPtr.Zero && !p.MainWindowTitle.Contains("主页"))return true;
        return false;
    }
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr w,StringBuilder text,int count);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr w);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref Idle info);
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint tid,ref Gui info);
    [StructLayout(LayoutKind.Sequential)]struct Idle{public uint size,time;}
    [StructLayout(LayoutKind.Sequential)]struct Gui{public int size,flags;public IntPtr active,focus,capture,menu,move,caret;public int l,t,r,b;}
    [StructLayout(LayoutKind.Sequential,Size=40)]struct Input{
        public uint type,alignment;
        public ushort key,scan;
        public uint flags,time;
        public UIntPtr extra;
    }
    [DllImport("user32.dll")]static extern uint SendInput(uint n,Input[] events,int size);
    static Input Key(ushort vk,bool up){return new Input{type=1,key=vk,flags=up?2u:0u};}
    static readonly Input[] Save={Key(17,false),Key(83,false),Key(83,true),Key(17,true)};
    static bool Ready(IntPtr window,string exe){
        if(window==IntPtr.Zero || !IsWindowEnabled(window) || GetForegroundWindow()!=window)return false;
        var title=new StringBuilder(100);
        GetWindowText(window,title,100);
        if(title.ToString()!="画世界Pro - 画布")return false;
        int pid;
        uint tid=GetWindowThreadProcessId(window,out pid);
        var gui=new Gui{size=Marshal.SizeOf(typeof(Gui))};
        if(tid==0 || !GetGUIThreadInfo(tid,ref gui) || gui.active!=window || gui.capture!=IntPtr.Zero ||
            gui.menu!=IntPtr.Zero || gui.caret!=IntPtr.Zero || (gui.flags&0x1e)!=0)return false;
        try{using(var p=Process.GetProcessById(pid)){
            return p.MainWindowHandle==window && Locations.Same(exe,p.MainModule.FileName);
        }}catch{return false;}
    }
    readonly string draft,exe;
    readonly FileSystemWatcher watcher;
    readonly object gate=new object();
    DateTime dirty;
    IntPtr window;
    bool disposed;
    public HsjSave(string folder){
        exe=App();
        if(exe=="")return;
        string dir=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(folder)),@"cache2\undoredo");
        if(!Directory.Exists(dir))return;
        draft=Path.Combine(dir,Path.GetFileName(folder));
        watcher=new FileSystemWatcher(dir,"*.dat"){IncludeSubdirectories=true,NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite};
        watcher.Created+=Changed;watcher.Changed+=Changed;watcher.Renamed+=Changed;
        watcher.EnableRaisingEvents=true;
    }
    void Changed(object sender,FileSystemEventArgs e){
        if(!Enabled || !Locations.Same(Path.GetDirectoryName(e.FullPath),draft))return;
        lock(gate){
            if(disposed)return;
            dirty=DateTime.UtcNow;window=GetForegroundWindow();
        }
    }
    public void Tick(bool paused){
        lock(gate){
            if(window==IntPtr.Zero || disposed)return;
            double elapsed=(DateTime.UtcNow-dirty).TotalMilliseconds;
            if(paused || !Enabled || window!=GetForegroundWindow() || elapsed>2400){window=IntPtr.Zero;return;}
            if(elapsed<450)return;
            var idle=new Idle{size=8};
            if(!GetLastInputInfo(ref idle) || unchecked((uint)Environment.TickCount-idle.time)<320)return;
            foreach(int key in new[]{1,2,4,5,6,16,17,18,83,91,92})if((GetAsyncKeyState(key)&0x8000)!=0)return;
            IntPtr target=window;window=IntPtr.Zero;
            if(!Ready(target,exe)||GetForegroundWindow()!=target)return;
            uint n=SendInput(4,Save,40);
            if(n>0 && n<4)SendInput(2,new[]{Key(83,true),Key(17,true)},40);
            Paths.Log("画世界 Ctrl+S "+n+" "+(int)elapsed+"ms");
        }
    }
    public void Dispose(){
        lock(gate){disposed=true;window=IntPtr.Zero;}
        if(watcher!=null)watcher.Dispose();
    }
}
