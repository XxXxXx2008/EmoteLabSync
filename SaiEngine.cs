using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Windows.Forms;

sealed class Engine {
    sealed class Link {
        public string Model,Png,Psd,Original,Meta,Hash,Window;
        public Size Size;
        public DateTime DirtySince=DateTime.MinValue,SaveRequest=DateTime.MinValue;
        public int Attempts;
        public long Written,Pending,LastLength;
        public bool Conflict,Backed,Stale;
        public DateTime Changed;
        public string Name{get{return Path.GetFileNameWithoutExtension(Png);}}
        public void Record(){
            string tmp=Meta+".new";
            File.WriteAllLines(tmp,new[]{Path.GetFileName(Psd),Hash,Written.ToString()});
            if(File.Exists(Meta)) File.Replace(tmp,Meta,null);
            else File.Move(tmp,Meta);
        }
    }
    readonly MainWindow main;
    readonly Dictionary<string,Link> links=new Dictionary<string,Link>(StringComparer.OrdinalIgnoreCase);
    readonly BlockingCollection<Action> tasks=new BlockingCollection<Action>();
    readonly string session=@"Backups\"+Paths.TimeKey;
    volatile bool stopped;
    public volatile bool Paused;
    string lastMessage="";
    Link active,waiting;
    DateTime sent;
    long logPos=-1;
    public Engine(MainWindow form){
        main=form;
        Directory.CreateDirectory(Paths.Temp);
        var worker=new Thread(Loop){IsBackground=true,Name="SAI2 PSD Sync"};
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }
    public void Stop(){ stopped=true;tasks.Add(delegate{}); }
    public void RequestOpen(string model,string path){
        tasks.Add(delegate{Open(model,path);});
    }
    public void Push(){tasks.Add(delegate{
        if(active==null){Say("请先双击贴图，在 SAI2 打开专用分层稿。",true);return;}
        if(active.DirtySince!=DateTime.MinValue){
            Say("请切回 SAI2 完成当前操作，按 Ctrl+S 存稿后再同步。",true);return;
        }
        Publish(active,true);
    });}
    public void Resume(){tasks.Add(delegate{
        lastMessage="";
        foreach(var l in links.Values) { l.Attempts=0;l.SaveRequest=DateTime.MinValue; }
    });}
    void Say(string m,bool error=false){
        if(lastMessage==m)return;
        lastMessage=m;main.Report(m,error,this);if(error)Paths.Log(m);
    }
    void Loop(){
        while(!stopped){
            try{
                Action next;
                if(tasks.TryTake(out next,links.Count==0||Paused?400:85)){
                    if(!stopped) next();
                } else if(!Paused) {
                    CheckLog();
                    if(links.Count>0) Tick();
                }
            } catch(Exception e){
                Paths.Log(e.ToString());Say("未同步 · "+e.Message.Split('\n')[0],true);
                Thread.Sleep(850);
            }
        }
    }
    void Create(Link l) {
        string root=Paths.Work(l.Model);
        string suffix=Guid.NewGuid().ToString("N").Substring(0,6);
        string leaf="EL_"+l.Name+"_"+suffix;
        l.Psd=Path.Combine(root,leaf+".psd");
        l.Original=Path.Combine(Path.GetDirectoryName(l.Meta),leaf+".png");
        File.Copy(l.Png,l.Original);
        string temp=Path.Combine(Paths.Temp,leaf+".psd");
        try {
            SaiPsd.Create(l.Original,temp);
            File.Move(temp,l.Psd);
        } finally { if(File.Exists(temp))File.Delete(temp); }
        l.Written=File.GetLastWriteTimeUtc(l.Psd).Ticks;
        l.Record();
    }
    void Open(string model,string path) {
        if(!File.Exists(SaiBridge.App)) throw new FileNotFoundException("未找到 SAI2 程序。");
        string state=Directory.CreateDirectory(Path.Combine(Paths.Home,"State",model)).FullName;
        Link l;
        if(!links.TryGetValue(path,out l) || l.Conflict || l.Hash!=Paths.Hash(path)) {
            l=new Link{Model=model,Png=path,Size=Paths.Dimensions(path),Hash=Paths.Hash(path),
                Meta=Path.Combine(state,Path.GetFileNameWithoutExtension(path)+".txt")};
            Say(l.Name+"  ·  准备 SAI2 分层稿…");
            Paths.Backup(path,model,"Originals");
            if(File.Exists(l.Meta)){
                string[] data=File.ReadAllLines(l.Meta);
                if(data.Length==3 && Path.GetFileName(data[0])==data[0] && data[0].StartsWith("EL_") && data[0].EndsWith(".psd")) {
                    l.Psd=Path.Combine(Paths.Work(model),data[0]);
                    l.Original=Path.Combine(state,Path.ChangeExtension(data[0],"png"));
                    l.Written=File.GetLastWriteTimeUtc(l.Psd).Ticks;
                    if(File.Exists(l.Psd) && (l.Hash!=data[1] || data[2]!=l.Written.ToString())){
                        var answer=main.Confirm("SAI2 分层稿与当前贴图不一致",
                            "是　用当前 PNG 新建分层稿，保留上一份 PSD。\n否　继续使用原 PSD，下一次绘制将覆盖当前 PNG。\n取消　暂不连接。",MessageBoxButtons.YesNoCancel);
                        if(answer==DialogResult.Cancel){Say("已取消连接。");return;}
                        if(answer==DialogResult.Yes)l.Psd=null;
                    }
                }
            }
            if(!File.Exists(l.Psd)) Create(l);
            l.Window=SaiBridge.WindowPath(l.Psd);
            links[path]=l;
        }
        if(stopped)return;
        var start=new ProcessStartInfo(SaiBridge.App,"\""+l.Psd+"\"") {
            UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(SaiBridge.App)
        };
        using(var p=Process.Start(start)){}
        active=l;
        Paths.Log("连接 "+l.Psd+" -> "+l.Png);
        Say(l.Name+"  ·  "+(Paused?"已暂停":"正在打开 SAI2…"));
        main.Opened(path,this);
        l.Stale=true;
    }
    void Tick() {
        IntPtr window;
        string title=SaiBridge.Active(out window);
        var now=DateTime.UtcNow;
        foreach(Link l in links.Values) {
            if(l.Conflict)continue;
            bool dirty=false;
            bool matched=title.Length!=0 && SaiBridge.Matches(title,l.Window,out dirty);
            if(matched){
                if(active!=l || l.Stale){
                    active=l;l.Stale=false;
                    Say(l.Name+"  ·  已连接，在 SAI2 中绘制即可。");
                }
                if(dirty){
                    if(l.DirtySince==DateTime.MinValue)l.DirtySince=now;
                    double ms=(now-l.DirtySince).TotalMilliseconds;
                    if(ms>=300 && (now-l.SaveRequest).TotalMilliseconds>2500 && l.Attempts<2 && !Paused && !stopped){
                        if(SaiBridge.TrySave(window,l.Window,ms)){
                            l.Attempts++;l.SaveRequest=DateTime.UtcNow;
                            Say(l.Name+"  ·  正在保存分层稿…");
                        }
                    }
                    if(ms>8000 && l.Attempts>=2) Say("SAI2 尚未保存。请确认编辑后按 Ctrl+S。",true);
                    continue;
                }
                l.DirtySince=DateTime.MinValue;l.SaveRequest=DateTime.MinValue;l.Attempts=0;
            }
            FileInfo fi=new FileInfo(l.Psd);
            if(!fi.Exists) continue;
            long stamp=fi.LastWriteTimeUtc.Ticks;
            if(stamp==l.Written){l.Pending=0; continue;}
            if(stamp!=l.Pending || fi.Length!=l.LastLength){
                l.Pending=stamp;l.LastLength=fi.Length;l.Changed=now;continue;
            }
            if((now-l.Changed).TotalMilliseconds<100)continue;
            Publish(l,false);
        }
    }
    void Publish(Link l,bool force) {
        if(stopped||(!force&&Paused))return;
        long stamp=File.GetLastWriteTimeUtc(l.Psd).Ticks;
        string current=Paths.Hash(l.Png);
        if(current!=l.Hash || l.Conflict) {
            l.Conflict=true;
            if(!force||main.Confirm("贴图已在其他程序中改变","备份 "+l.Name+".png 并用已保存的 SAI2 分层稿覆盖它？",
                MessageBoxButtons.YesNo)!=DialogResult.Yes){
                Say(l.Name+"  ·  外部贴图已改变，已停止写入。请重新双击贴图选择版本。",true);return;
            }
            Paths.Backup(l.Png,l.Model,@"Backups\External_"+Paths.TimeKey);
            l.Conflict=false;
        }
        string temp=Paths.NewTemp();
        try{
            SaiPsd.Export(l.Psd,temp,l.Size,l.Original);
            if(Paths.Dimensions(temp)!=l.Size)throw new InvalidDataException("PNG 尺寸异常。");
            if(File.GetLastWriteTimeUtc(l.Psd).Ticks!=stamp || stopped||(!force&&Paused))return;
            string hash=Paths.Hash(temp);
            if(current!=Paths.Hash(l.Png)){
                l.Conflict=true;Say("外部程序正在修改贴图。请重新双击贴图选择版本。",true);return;
            }
            if(hash!=current){
                if(!l.Backed){Paths.Backup(l.Png,l.Model,session);l.Backed=true;}
                logPos=Length();
                if(stopped||(!force&&Paused))return;
                if(!main.Commit(this,temp,l.Png,current,force))return;
                sent=DateTime.Now;waiting=l;
                Say(l.Name+"  ·  已更新 PNG，等待 EmoteLab 刷新。");
                Paths.Log("PNG "+l.Name+" "+hash.Substring(0,12));
                main.Published(l.Png);
            } else Say(l.Name+"  ·  PNG 已是最新。");
            l.Hash=hash;l.Written=stamp;l.Pending=0;l.Record();
        } catch(InvalidDataException e){
            l.Written=stamp;
            Say(l.Name+"  ·  "+e.Message,true);
        } finally {if(File.Exists(temp))File.Delete(temp);}
    }
    static long Length(){try{return new FileInfo(Paths.Player).Length;}catch{return -1;}}
    void CheckLog(){
        if(waiting==null)return;
        try{
            if(logPos>=0 && Length()>logPos){
                using(var f=new FileStream(Paths.Player,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    f.Seek(Math.Max(logPos,f.Length-16384),SeekOrigin.Begin);
                    using(var r=new StreamReader(f))if(r.ReadToEnd().Contains("Reloaded custom textures from custom texture folder")){
                        Paths.Log("EmoteLab 已重载 "+waiting.Name);
                        if(active==waiting)Say(waiting.Name+"  ·  "+sent.ToString("HH:mm:ss")+"  ·  EmoteLab 已重载");
                        waiting=null;return;
                    }
                }
            }
        } catch(IOException){}
        if((DateTime.Now-sent).TotalSeconds>4){
            if(active==waiting)Say(waiting.Name+"  ·  PNG 已更新，请检查 EmoteLab 的自动更新和当前模型。",true);
            waiting=null;
        }
    }
}
