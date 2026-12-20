using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Reflection;
using System.Collections.Concurrent;

static class Paths {
    public static readonly string Home = AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Temp = Path.Combine(Home, "Temp");
    public static readonly string Player = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        @"AppData\LocalLow\GlycoProduction\EmoteLab\Player.log");
    public static string Work(string model) { return Directory.CreateDirectory(Path.Combine(Home, "Work", model)).FullName; }
    public static string NewTemp() { return Path.Combine(Temp, Guid.NewGuid().ToString("N") + ".png"); }
    // Windows requires ReplaceFile's input and destination to be on the same volume.
    // Never let a PNG watcher see a partially written export.
    public static void ReplaceTexture(string temp,string destination,string expectedHash) {
        string sibling=Path.Combine(Path.GetDirectoryName(destination),".el-"+Guid.NewGuid().ToString("N")+".tmp");
        File.Copy(temp,sibling,false);
        try {
            if(Hash(destination)!=expectedHash)throw new IOException("目标 PNG 刚刚被改动，已保留外部修改。");
            File.Replace(sibling,destination,null);
        } finally { if(File.Exists(sibling))File.Delete(sibling); }
    }
    public static string TimeKey { get { return DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"); } }
    public static string Hash(string file) {
        using (var sha=SHA256.Create())
        using (var stream=File.OpenRead(file)) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }
    public static void Backup(string file, string model, string category) {
        string dir = Directory.CreateDirectory(Path.Combine(Home,category,model)).FullName;
        string name = Path.Combine(dir,Path.GetFileName(file));
        if (!File.Exists(name)) File.Copy(file,name);
    }
    static readonly object logLock = new object();
    public static void Log(string msg) {
        try {
            lock (logLock) {
                string path=Path.Combine(Home, "同步记录.txt");
                if (File.Exists(path) && new FileInfo(path).Length>1500000) File.WriteAllText(path,"");
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff  ")+msg+Environment.NewLine, Encoding.UTF8);
            }
        } catch {}
    }
    public static Size Dimensions(string file) {
        using (var stream=File.OpenRead(file))
        using (var r=new BinaryReader(stream)) {
            if (r.ReadUInt64()!=0x0A1A0A0D474E5089UL || stream.Length<45) throw new IOException("无效的 PNG");
            stream.Position=16;
            return new Size(System.Net.IPAddress.NetworkToHostOrder(r.ReadInt32()), System.Net.IPAddress.NetworkToHostOrder(r.ReadInt32()));
        }
    }
}

#if !SAI2 && !HSJ
class Page {
    public readonly string Model, Png, Psd, Meta;
    public readonly Size Size;
    public int Id;
    public string Stamp, Hash;
    public bool Saved, Conflict, Backed, PendingChoice;
    public string Name { get { return Path.GetFileNameWithoutExtension(Png); } }
    public Page(string model, string png) {
        Model=model; Png=png;
        Size=Paths.Dimensions(Png);
        Psd=Path.Combine(Paths.Work(Model),Name+".psd");
        Meta=Path.Combine(Directory.CreateDirectory(Path.Combine(Paths.Home,"State",Model)).FullName,Name+".txt");
        Hash=Paths.Hash(Png);
    }
    public bool MatchesDisk() {
        if (!File.Exists(Meta) || !File.Exists(Psd)) return false;
        return File.ReadAllText(Meta)==Hash+"|1|"+File.GetLastWriteTimeUtc(Psd).Ticks;
    }
    public void Track(bool saved) {
        File.WriteAllText(Meta,Hash+"|"+(saved && !PendingChoice ? "1" : "0")+"|"+File.GetLastWriteTimeUtc(Psd).Ticks);
        Saved=saved;
    }
}

sealed class Engine {
    readonly MainWindow main;
    readonly Dictionary<int,Page> pages=new Dictionary<int,Page>();
    readonly BlockingCollection<Action> pending=new BlockingCollection<Action>();
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly string script;
    readonly string session=@"Backups\"+Paths.TimeKey;
    readonly Thread worker;
    volatile bool quit;
    public volatile bool Paused;
    object ps;
    string lastMessage="";
    long logPos=-1;
    DateTime sent;
    Page waiting, active;
    int psPid;
    public Engine(MainWindow window) {
        main=window;
        using (var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Photoshop.jsx"))
        using (var r=new StreamReader(s,Encoding.UTF8)) script=r.ReadToEnd();
        Directory.CreateDirectory(Paths.Temp);
        worker=new Thread(Run);
        worker.IsBackground=true;
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }
    public void Stop() { quit=true; pending.Add(delegate{}); }
    public void RequestOpen(string model,string path) {
        pending.Add(delegate{Open(model,path);});
    }
    public void Push() { pending.Add(delegate{Poll(true);}); }
    public void Resume() { pending.Add(delegate{active=null;}); }
    public void Say(string message, bool error=false) {
        if (lastMessage==message) return;
        lastMessage=message;
        main.Report(message,error,this);
        if (error) Paths.Log(message);
    }
    string Js(object job) {
        if (ps==null) {
            var type=Type.GetTypeFromProgID("Photoshop.Application",true);
            ps=Activator.CreateInstance(type);
            psPid=Process.GetProcessesByName("Photoshop").Select(p=>p.Id).FirstOrDefault();
        }
        var expr=script.Replace("/*JOB*/",json.Serialize(job));
        return (string)ps.GetType().InvokeMember("DoJavaScript",
            BindingFlags.InvokeMethod | BindingFlags.OptionalParamBinding,null,ps,new object[]{expr});
    }
    void Disconnect() {
        if (ps!=null) { try { Marshal.FinalReleaseComObject(ps); } catch {} ps=null; }
        pages.Clear(); active=null; waiting=null;
    }
    void Run() {
        int failures=0;
        while(!quit) {
            try {
                Action command;
                if(pending.TryTake(out command, pages.Count==0 || Paused ? 600 : 235)) {
                    if (!quit) command();
                } else {
                    CheckLog();
                    if (pages.Count==0 || Paused) continue;
                    if (Control.MouseButtons!=MouseButtons.None) continue; // wait until pen-up
                    Poll(false);
                }
                failures=0;
            } catch(Exception ex) {
                var err=ex.GetBaseException();
                if (failures++==0) Paths.Log(err.ToString());
                if(err is COMException && (err.HResult==unchecked((int)0x80010108) || err.HResult==unchecked((int)0x800706BA))) {
                    Disconnect(); Say("PS 连接已断开，双击贴图即可重新连接。",true);
                } else if(err is COMException && pages.Count>0) {
                    if(failures>=3) Say("等待 PS 完成当前操作或关闭对话框…",true);
                    Thread.Sleep(600);
                    active=null;
                } else {
                    Say("未同步 · "+err.Message.Split('\n')[0],true);
                    Thread.Sleep(700);
                }
            }
        }
        Disconnect();
    }
    void Open(string model,string path) {
        if (ps!=null && !PhotoshopAlive()) Disconnect();
        var p=new Page(model,path);
        Say("正在连接 Photoshop  ·  "+p.Name);
        bool found=Js(new {op="find",psd=p.Psd})=="FOUND";
        bool trusted=p.MatchesDisk();
        bool useOld=false;
        if (!found && File.Exists(p.Psd) && !trusted) {
            var result=main.Confirm("分层稿和当前贴图可能不同","上次的 PSD 没有同步保存，或 PNG 已在外部修改。\n\n是　继续打开已有 PSD，下次绘制将覆盖预览贴图。\n否　从当前 PNG 新建分层稿，旧 PSD 会保留在归档中。\n取消　暂不打开。",MessageBoxButtons.YesNoCancel);
            if(result==DialogResult.Cancel) { Say("已取消打开。"); return; }
            if(result==DialogResult.No) {
                string dir=Directory.CreateDirectory(Path.Combine(Paths.Home,"Archive",p.Model,Paths.TimeKey)).FullName;
                if (Js(new {op="find",psd=p.Psd})!="CLOSED") throw new IOException("PSD 已在 PS 中打开，请重试。");
                File.Move(p.Psd,Path.Combine(dir,Path.GetFileName(p.Psd)));
            } else useOld=true;
        }
        bool fresh=!found && !File.Exists(p.Psd);
        string tmp=Paths.NewTemp();
        try {
            Paths.Backup(path,model,"Originals");
            if (fresh) File.Copy(p.Png,tmp);
            string[] v=Js(new {op="open",psd=p.Psd,src=tmp}).Split('|');
            if(v.Length!=5 || v[0]!="OPEN" || !String.Equals(p.Psd,v[4],StringComparison.OrdinalIgnoreCase))
                throw new IOException("请先确认 PS 已打开工作稿。");
            p.Id=int.Parse(v[1]);
            Page existing;
            if (pages.TryGetValue(p.Id,out existing) && existing.Psd==p.Psd) p=existing;
            else {
                p.Stamp=v[2];
                p.PendingChoice=!(fresh || trusted) || useOld;
                p.Track(v[3]=="1");
                pages[p.Id]=p;
            }
            active=p;
            Paths.Log("已连接 "+p.Psd+"  ->  "+p.Png);
            Say(p.Name+"  ·  "+(Paused?"已暂停":(found || useOld)?"已连接，修改后同步。可点击“立即同步”发送当前画面。":"已连接，在 PS 中开始绘制即可。"));
            main.Opened(p.Png,this);
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    bool PhotoshopAlive() {
        try { using(var p=Process.GetProcessById(psPid)) return !p.HasExited && p.ProcessName=="Photoshop"; }
        catch { return false; }
    }
    void Poll(bool force) {
        if (pages.Count==0) { if(force) Say("请先双击下方贴图，在 PS 中打开分层稿。",true); return; }
        if (!PhotoshopAlive()) { Disconnect(); Say("PS 已退出，双击贴图即可继续。"); return; }
        string tmp=Paths.NewTemp();
        try {
            var docs=pages.Values.Select(p=>new{id=p.Id,stamp=p.Stamp,psd=p.Psd,w=p.Size.Width,h=p.Size.Height,blocked=p.Conflict}).ToArray();
            string[] v=Js(new {op="poll",docs=docs,force=force,dest=tmp}).Split('|');
            if (v[0]=="EMPTY" || v[0]=="OTHER") {
                active=null;
                if (v[0]=="EMPTY") pages.Clear();
                Say(v[0]=="EMPTY"?"双击贴图，在 PS 中打开分层稿。":"当前 PS 文档未连接，切回工作稿或双击下方贴图。",force);
                return;
            }
            Page page=pages[int.Parse(v[1])];
            if (v[0]=="SIZE") { Say(page.Name+"  ·  请恢复 RGB 8 位、原画布 "+page.Size.Width+" × "+page.Size.Height+"。",true); return; }
            if (v[0]=="BLOCKED") { Say(page.Name+"  ·  PNG 在外部变化，自动写入已停止。点击“立即同步”可确认覆盖。",true); return; }
            if (v.Length!=5 || !String.Equals(v[4],page.Psd,StringComparison.OrdinalIgnoreCase)) throw new IOException("工作稿路径不符，已跳过。");
            bool saved=v[3]=="1";
            if(v[0]=="IDLE") {
                if (page.Saved!=saved) page.Track(saved);
                if(active!=page) Say(page.Name+"  ·  已连接，等待绘制。");
                active=page;
                return;
            }
            if(v[0]!="PNG" || Paths.Dimensions(tmp)!=page.Size) throw new IOException("PNG 导出不完整，保留原贴图。");
            if(quit || (Paused && !force)) return;
            var current=Paths.Hash(page.Png);
            if (current!=page.Hash || page.Conflict) {
                page.Conflict=true;
                if(!force || main.Confirm("贴图已在外部变化","是否先备份 "+page.Name+".png 再用当前 PS 分层稿覆盖它？",MessageBoxButtons.YesNo)!=DialogResult.Yes) {
                    Say(page.Name+"  ·  外部贴图已改变，自动写入已停止。点击“立即同步”可确认覆盖。",true); return;
                }
                Paths.Backup(page.Png,page.Model,@"Backups\External_"+Paths.TimeKey);
                if(current!=Paths.Hash(page.Png)) throw new IOException("贴图正在被其他程序修改。");
                page.Conflict=false;
            }
            string outputHash=Paths.Hash(tmp);
            active=page;
            if(outputHash!=current) {
                if(!page.Backed) { Paths.Backup(page.Png,page.Model,session); page.Backed=true; }
                logPos=LogLength();
                if (quit || (Paused && !force)) return;
                if(!main.Commit(this,tmp,page.Png,current,force))return;
                sent=DateTime.Now; waiting=page;
                page.Hash=outputHash;
                Paths.Log("PNG "+page.Name+"  "+v[2]);
                Say(page.Name+"  ·  已更新 PNG，正在确认 EmoteLab 重载…");
                main.Published(page.Png);
            } else {
                page.Hash=current;
                Say(page.Name+"  ·  PNG 已是最新。");
            }
            page.Stamp=v[2]; page.PendingChoice=false; page.Track(saved);
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    long LogLength() { try { return new FileInfo(Paths.Player).Length; } catch {return -1;} }
    void CheckLog() {
        if(waiting==null) return;
        string title=waiting.Name+"  ·  "+sent.ToString("HH:mm:ss");
        try {
            if(logPos>=0 && LogLength()>logPos) {
                using (var f=new FileStream(Paths.Player,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                    f.Seek(Math.Max(logPos,f.Length-16384),SeekOrigin.Begin);
                    using (var r=new StreamReader(f)) {
                        if (r.ReadToEnd().Contains("Reloaded custom textures from custom texture folder")) {
                            Paths.Log("EmoteLab 已重载 "+waiting.Name);
                            if (active==waiting) Say(title+"  ·  EmoteLab 已重载");
                            waiting=null; return;
                        }
                    }
                }
            }
        } catch {}
        if ((DateTime.Now-sent).TotalSeconds>4) {
            if (active==waiting) Say(title+"  ·  PNG 已更新，未收到重载记录。请检查自定义贴图和自动更新。",true);
            waiting=null;
        }
    }
}
#endif
