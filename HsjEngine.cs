using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Windows.Forms;
using System.Collections.Concurrent;

sealed class Engine {
    readonly MainWindow main;
    readonly BlockingCollection<Action> queue=new BlockingCollection<Action>();
    volatile bool stopped;
    public volatile bool Paused;
    readonly string session=@"Backups\"+Paths.TimeKey;
    HsjSave save;
    string model,png,name,state,hash,reference,stamp,pending,last,import;
    HsjDraft draft;
    DateTime observed,nextSearch,sent;
    bool backed,conflict;
    long logPos;
    int request,current;
    public Engine(MainWindow window){
        main=window;
        Directory.CreateDirectory(Paths.Temp);
        new Thread(Run){IsBackground=true,Name="Huashijie draft reader"}.Start();
    }
    bool Valid {get{return !stopped && Volatile.Read(ref request)==current;}}
    public void Stop(){stopped=true;Interlocked.Increment(ref request);}
    public void Resume(){queue.Add(delegate{pending=null;});}
    public void Push(string chosen){queue.Add(delegate{
        if(draft==null){Say("请先双击贴图或关联草稿。",true);return;}
        if(!Locations.Same(png,chosen)){Say("当前连接的是 "+name+"。请先双击要同步的贴图。",true);return;}
        Publish(true,draft.Stamp());
    });}
    void Say(string text,bool error=false){
        if(text==last || !Valid)return;
        last=text;Paths.Log(text);main.Report(text,error,this);
    }
    void Run(){
        try{
            while(!stopped){
                try{
                    Action a;
                    if(queue.TryTake(out a,110) && !stopped)a();
                    if(!Valid)continue;
                    if(import!=null && DateTime.UtcNow>=nextSearch){
                        nextSearch=DateTime.UtcNow.AddMilliseconds(650);
                        string id=Path.GetFileNameWithoutExtension(import);
                        var d=HsjDraft.Find(HsjDraft.Root(),Paths.Dimensions(png)).FirstOrDefault(x=>x.Title==id);
                        if(d!=null && File.Exists(d.Paint) && Directory.Exists(Path.Combine(d.Folder,"layers"))){
                            d.Layers();
                            Bind(d,true);
                        }
                    }
                    if(draft==null)continue;
                    if(save!=null)save.Tick(Paused || conflict || !Valid);
                    if(!Paused && !conflict){
                        string s=draft.Stamp();
                        if(s==stamp)pending=null;
                        else if(s!=pending){pending=s;observed=DateTime.UtcNow;}
                        else if((DateTime.UtcNow-observed).TotalMilliseconds>160)Publish(false,s);
                    }
                    CheckLog();
                }catch(Exception e){
                    Say("未写入  ·  "+e.Message,true);
                    Thread.Sleep(420);
                }
            }
        }finally{if(save!=null)save.Dispose();}
    }
    public void RequestOpen(string key,string file){Start(key,file,null);}
    internal void Start(string key,string file,HsjDraft selected){
        int id=Interlocked.Increment(ref request);
        queue.Add(delegate{
            if(request!=id || stopped)return;
            current=id;
            if(save!=null){save.Dispose();save=null;}
            draft=null;pending=null;import=null;last=null;sent=DateTime.MinValue;
            model=key;png=file;name=Path.GetFileNameWithoutExtension(png);
            conflict=false;backed=false;
            var size=Paths.Dimensions(png);
            hash=Paths.Hash(png);
            if(size.Width<1 || size.Height<1 || size.Width>8192 || size.Height>8192 || (long)size.Width*size.Height>20000000)
                throw new InvalidDataException("画布超出支持范围。");
            string meta=Directory.CreateDirectory(Path.Combine(Paths.Home,"State",model)).FullName;
            state=Path.Combine(meta,name+".hsjlink");
            reference=Path.Combine(meta,name+".base.png");
            Paths.Backup(png,model,"Originals");
            if(selected!=null){
                if(selected.Size!=size)throw new IOException("请选择相同尺寸的画世界草稿。");
                CaptureBase();
                Bind(selected,false);
                return;
            }
            if(File.Exists(state)){
                var lines=File.ReadAllLines(state);
                if(lines.Length>=2 && File.Exists(Path.Combine(lines[1],"info"))){
                    var stored=HsjDraft.From(lines[1]);
                    if(stored.Size==size && lines[0]==hash){
                        Bind(stored,false);return;
                    }
                    if(main.Confirm("贴图已变更","之前关联的草稿为「"+stored.Title+"」。\n当前 PNG 已被其他程序修改。是否以最新 PNG 建立新稿？\n原草稿会保留。",MessageBoxButtons.YesNo)!=DialogResult.Yes){
                        Say("已保留外部修改。要使用原草稿，请点「关联草稿」。",true);return;
                    }
                }
            }
            if(HsjSave.CanvasOpen()){
                Say("请先在画世界 Pro 中保存并退出当前画布，回到主页后再双击贴图。",true);return;
            }
            if(!Directory.Exists(HsjDraft.Root()))throw new IOException("请先在画世界 Pro 中设置本地存储位置并创建一次作品。");
            Say("正在准备 "+name+" 的分层稿…");
            CaptureBase();
            string mark=Guid.NewGuid().ToString("N").Substring(0,8);
            string psd=Path.Combine(Paths.Work(model),"EL_"+name.Substring(0,Math.Min(16,name.Length))+"_"+mark+".psd");
            SaiPsd.Create(reference,psd," #"+mark);
            if(!Valid)return;
            import=psd;nextSearch=DateTime.MinValue;
            string app=HsjSave.App();
            if(app!=""){
                Process.Start(new ProcessStartInfo(app,"\""+psd+"\""){WorkingDirectory=Path.GetDirectoryName(app),UseShellExecute=false});
                Say("正在等待画世界导入 "+Path.GetFileName(psd)+"。如未打开，请从「分层稿目录」打开此文件。");
            }else{
                Process.Start("explorer.exe","/select,\""+psd+"\"");
                Say("请用画世界 Pro 打开选中的 PSD，导入后将自动连接。");
            }
        });
    }
    void CaptureBase(){
        File.Copy(png,reference,true);
        if(Paths.Hash(reference)!=hash)throw new IOException("PNG 正在被修改，请重新双击。");
    }
    void Bind(HsjDraft d,bool created){
        string first=d.Stamp();
        if(!Valid)return;
        if(!File.Exists(reference))CaptureBase();
        d.Layers();
        File.WriteAllLines(state,new[]{hash,d.Folder},Encoding.UTF8);
        draft=d;stamp=first;pending=null;import=null;
        try{save=new HsjSave(d.Folder);}catch(Exception e){Paths.Log(e.Message);}
        Say(name+"  ·  已连接「"+d.Title+"」"+(Paused?"，同步已暂停。":created?"，请在「绘制」层作画。":"，请在画世界打开此稿。已有修改点「立即同步」。"));
        if(created && Valid)main.Opened(png,this);
    }
    void Publish(bool force,string version){
        if(!Valid || (!force && Paused))return;
        string actual=Paths.Hash(png);
        if(actual!=hash){
            conflict=true;
            if(!force || main.Confirm("保留外部修改","目标 PNG 已被其他程序修改。要备份外部版本，再用关联草稿覆盖吗？",MessageBoxButtons.YesNo)!=DialogResult.Yes){
                Say("PNG 被外部修改，自动写入已停止。双击贴图以当前 PNG 新建，或点「立即同步」确认覆盖。",true);return;
            }
            Paths.Backup(png,model,@"Backups\External_"+Paths.TimeKey);
        }
        if(Paths.Dimensions(png)!=draft.Size)throw new InvalidDataException("贴图尺寸已改动，请重新关联。");
        string temp=Paths.NewTemp();
        try{
            draft.Export(temp,reference,force);
            if(Paths.Dimensions(temp)!=draft.Size)throw new InvalidDataException("导出的尺寸异常。");
            if(!Valid || (!force&&Paused) || version!=draft.Stamp())return;
            string next=Paths.Hash(temp);
            if(next!=actual){
                File.SetLastWriteTimeUtc(temp,DateTime.UtcNow);
                if(!backed){Paths.Backup(png,model,session);backed=true;}
                logPos=LogLength();
                if(!Valid || !main.Commit(this,temp,png,actual,force))return;
                sent=DateTime.UtcNow;
                Say(name+"  ·  已更新 PNG，等待 EmoteLab 刷新。");
                main.Published(png);
            }else if(force){
                sent=DateTime.MinValue;
                Say(name+"  ·  PNG 已与保存的草稿一致，无需重载。");
            }
            hash=next;stamp=version;pending=null;conflict=false;
            File.WriteAllLines(state,new[]{hash,draft.Folder},Encoding.UTF8);
        }catch(InvalidDataException e){
            stamp=version;
            Say(name+"  ·  "+e.Message,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static long LogLength(){try{return new FileInfo(Paths.Player).Length;}catch{return -1;}}
    void CheckLog(){
        if(sent==DateTime.MinValue)return;
        if(logPos>=0 && LogLength()>logPos){
            try{
                using(var f=HsjDraft.Open(Paths.Player)){
                    f.Seek(Math.Max(logPos,f.Length-16384),SeekOrigin.Begin);
                    using(var r=new StreamReader(f))if(r.ReadToEnd().Contains("Reloaded custom textures from custom texture folder")){
                        Say(name+"  ·  "+DateTime.Now.ToString("HH:mm:ss")+"  ·  EmoteLab 已重载");
                        sent=DateTime.MinValue;return;
                    }
                }
            }catch(IOException){}
        }
        if((DateTime.UtcNow-sent).TotalSeconds>4){
            Say(name+"  ·  PNG 已更新，请检查 EmoteLab 的自动更新和当前模型。",true);
            sent=DateTime.MinValue;
        }
    }
    public void Choose(string key,string file){
        try{
            var d=main.PickDraft(file);
            if(d!=null)Start(key,file,d);
        }catch(Exception e){main.Report(e.Message,true,this);}
    }
}

partial class MainWindow {
    internal HsjDraft PickDraft(string file){
        Size size=Paths.Dimensions(file);
        string root=HsjDraft.Root();
        using(var form=new Form{Text="关联画世界 Pro 本地草稿",Font=Font,BackColor=BackColor,StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,ClientSize=new Size(S(616),S(270))}){
            var title=new Label{Text="目标  "+Path.GetFileName(file)+"     "+size.Width+" × "+size.Height,AutoEllipsis=true};
            title.SetBounds(S(20),S(18),S(570),S(29));
            var drafts=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
            drafts.SetBounds(S(20),S(56),S(574),S(32));
            var note=new Label{ForeColor=Color.DimGray,AutoEllipsis=true};
            note.SetBounds(S(20),S(102),S(448),S(34));
            var desc=new Label{Text="只列出同尺寸画布。关联后跟随之后的改动。要把已有画面写入目标，请再点「立即同步」。"};
            desc.SetBounds(S(20),S(149),S(574),S(59));
            var ok=MakeButton("关联草稿",delegate{form.DialogResult=DialogResult.OK;},true);
            Action refresh=delegate{
                drafts.Items.Clear();
                drafts.Items.AddRange(HsjDraft.Find(root,size).OrderByDescending(d=>d.Changed).ToArray());
                ok.Enabled=drafts.Items.Count>0;
                if(ok.Enabled)drafts.SelectedIndex=0;
                note.Text=ok.Enabled?root:"未找到同尺寸作品，请选择包含作品的 drafts 目录。";
            };
            var browse=MakeButton("草稿目录",delegate{
                using(var dialog=new FolderBrowserDialog{SelectedPath=root,ShowNewFolderButton=false,Description="选择画世界 Pro 本地存储目录或其中的 drafts 文件夹"}){
                    if(dialog.ShowDialog(form)!=DialogResult.OK)return;
                    root=dialog.SelectedPath;
                    if(Directory.Exists(Path.Combine(root,"drafts")))root=Path.Combine(root,"drafts");
                    try{refresh();}catch(Exception e){note.Text=e.Message;}
                }
            },false);
            browse.SetBounds(S(480),S(95),S(114),S(36));
            var cancel=MakeButton("取消",delegate{form.DialogResult=DialogResult.Cancel;},false);
            ok.SetBounds(S(480),S(213),S(114),S(38));cancel.SetBounds(S(370),S(213),S(98),S(38));
            form.Controls.AddRange(new Control[]{title,drafts,note,browse,desc,ok,cancel});
            form.AcceptButton=ok;form.CancelButton=cancel;
            refresh();
            return form.ShowDialog(this)==DialogResult.OK?(HsjDraft)drafts.SelectedItem:null;
        }
    }
}
