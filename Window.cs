using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using System.Threading;
using System.Collections.Generic;
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyProduct("EmoteLabSync")]

partial class MainWindow : Form {
    static readonly Color Ink=Color.FromArgb(31,43,60), Teal=Color.FromArgb(0,114,112);
    readonly FlowLayoutPanel grid=new FlowLayoutPanel();
    readonly Label status=new Label(), tip=new Label();
    readonly ComboBox model=new ComboBox();
    readonly Dictionary<string,Tile> tiles=new Dictionary<string,Tile>();
    readonly HashSet<string> dirty=new HashSet<string>();
    Engine engine;
    readonly object destinationLock=new object();
    readonly Label directoryLabel=new Label(),modeLabel=new Label();
    readonly ToolTip help=new ToolTip();
    string manual="",source="";
    TextureFolder currentFolder;
    bool loading;
    int generation;
    Preview preview;
    Button pause;
    readonly float scale;
    string chosen="";
    string autoPage;
    public string Model { get { return currentFolder==null?null:currentFolder.Key; } }
    int S(int n) { return (int)Math.Round(n*scale); }
    public MainWindow(string[] args) {
        using(var g=CreateGraphics()) scale=g.DpiX/96f;
#if HSJ
        Text="EmoteLab 贴图同步  /  画世界 Pro    1.0";
#elif SAI2
        Text="EmoteLab 贴图同步  /  SAI2    1.0";
#else
        Text="EmoteLab 贴图同步  /  Photoshop    1.0";
#endif
        Font=new Font("Microsoft YaHei UI",9f);
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition=FormStartPosition.Manual;
        BackColor=Color.FromArgb(243,246,249);
        ForeColor=Ink;
        int w=932, h=738;
        var area=Screen.PrimaryScreen.WorkingArea;
        ClientSize=new Size(S(w),Math.Min(S(h),area.Height-S(62)));
        MinimumSize=new Size(S(921),S(470));
        Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
        var headline=new Label{Text="贴图工作台",Font=new Font(Font.FontFamily,16,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft};
        Add(headline,22,12,155,40);
        model.DropDownStyle=ComboBoxStyle.DropDownList;
        Add(model,185,21,208,28);
        model.SelectedIndexChanged+=delegate{if(!loading && model.SelectedIndex>=0)LoadModel();};
        Action previewAction=delegate{ShowPreview();};
        ButtonAt("悬浮预览",411,16,104,previewAction,false);
        ButtonAt("分层稿目录",525,16,112,delegate{if(Model!=null) Browse(Paths.Work(Model));},false);
        ButtonAt("打开目录",647,16,100,delegate{if(currentFolder!=null) Browse(currentFolder.Folder);},false);
        ButtonAt("备份",757,16,68,delegate{Browse(Paths.Home);},false);
        ButtonAt("说明",835,16,55,delegate{
            string f=Path.Combine(Paths.Home,"使用说明.txt"); if(File.Exists(f))Process.Start(f);
        },false);
#if HSJ
        headline.Text="画世界 Pro";
        tip.Text="先回画世界主页，双击贴图打开分层稿。已有作品可单击贴图，再点「关联草稿」。";
        var fast=new CheckBox{Text="停笔自动 Ctrl+S",Checked=HsjSave.Enabled,ForeColor=Teal};
        fast.CheckedChanged+=delegate{
            try{HsjSave.Enabled=fast.Checked;Report(fast.Checked?"已开启停笔快速保存。":"将跟随画世界自动保存，通常需要几秒。",false);}
            catch(Exception e){Report(e.Message,true);}
        };
        Add(fast,724,52,177,32);
        help.SetToolTip(fast,"只在关联草稿发生编辑且画世界画布处于前台时触发。关闭后等画世界自行保存。");
#elif SAI2
        headline.Text="SAI2 贴图";
        tip.Text="双击贴图打开 SAI2。停笔后自动保存专用 PSD 并更新 PNG。请先等预览刷新，再切到其他窗口。";
#else
        tip.Text="双击贴图在 PS 中绘制，停笔自动更新 PNG。按 Ctrl+S 保存分层稿。";
#endif
        tip.ForeColor=Color.FromArgb(71,88,109);
        tip.TextAlign=ContentAlignment.MiddleLeft;
#if HSJ
        Add(tip,24,52,697,32);
#else
        Add(tip,24,52,880,32);
#endif
        modeLabel.TextAlign=ContentAlignment.MiddleLeft; modeLabel.ForeColor=Teal;
        Add(modeLabel,24,87,56,32);
        directoryLabel.AutoEllipsis=true;
        directoryLabel.TextAlign=ContentAlignment.MiddleLeft;
        directoryLabel.UseMnemonic=false;
        Add(directoryLabel,81,87,415,32);
        ButtonAt("选择目录",508,85,105,PickFolder,true);
        ButtonAt("自动识别",622,85,96,delegate{ChangeSource("",CurrentPath,false);},false);
        ButtonAt("刷新",727,85,67,delegate{ChangeSource(manual,CurrentPath,false);},false);
#if HSJ
        ButtonAt("关联草稿",803,85,98,delegate{
            if(!tiles.ContainsKey(chosen)){Report("请先单击一张贴图，再关联画世界 Pro 草稿。",true);return;}
            engine.Choose(Model,chosen);
        },false);
#elif SAI2
        ButtonAt("SAI2 程序",803,85,98,delegate{SelectApp(true);},false);
#endif
        AllowDrop=true;
        DragEnter+=delegate(object sender,DragEventArgs e){
            if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;
        };
        DragDrop+=delegate(object sender,DragEventArgs e){
            string[] files=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(files!=null && files.Length==1 && Directory.Exists(files[0]))ChangeSource(files[0],"",false);
            else Report("请拖入一个贴图文件夹。",true);
        };
        grid.BackColor=BackColor;
        grid.AutoScroll=true;
        grid.SetBounds(S(20),S(135),ClientSize.Width-S(30),ClientSize.Height-S(206));
        grid.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right|AnchorStyles.Bottom;
        Controls.Add(grid);
        var footer=new Panel{BackColor=Color.White,Dock=DockStyle.Bottom,Height=S(62)};
        Controls.Add(footer);
        status.Text="等待打开贴图";
        status.AutoEllipsis=true;
        status.TextAlign=ContentAlignment.MiddleLeft;
        status.SetBounds(S(22),S(4),ClientSize.Width-S(278),S(54));
        status.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right;
        status.ForeColor=Teal;
        footer.Controls.Add(status);
        engine=new Engine(this);
        pause=FooterButton(footer,"暂停同步",244,delegate{
            engine.Paused=!engine.Paused;
            pause.Text=engine.Paused?"继续同步":"暂停同步";
            status.Text=engine.Paused?"已暂停自动写入。继续后会同步当前分层稿的变化。":"自动同步已开启";
            status.ForeColor=engine.Paused?Color.Sienna:Teal;
            if(preview!=null && !preview.IsDisposed)preview.Note(engine.Paused?"已暂停同步":"自动同步已开启",engine.Paused);
            engine.Resume();
        },false);
#if HSJ
        FooterButton(footer,"立即同步",126,delegate{engine.Push(chosen);},true);
#else
        FooterButton(footer,"立即同步",126,delegate{engine.Push();},true);
#endif
        FormClosing+=delegate{lock(destinationLock){engine.Stop();currentFolder=null;} if(preview!=null && !preview.IsDisposed) preview.Shutdown();};
        FormClosed+=delegate{help.Dispose();};
        Resize+=delegate{
            if (WindowState==FormWindowState.Minimized && preview!=null && !preview.IsDisposed && !preview.Visible) preview.Show();
            if (WindowState!=FormWindowState.Minimized && dirty.Count>0) {
                foreach (var file in dirty) ThreadPool.QueueUserWorkItem(delegate{Thumb(file);});
                dirty.Clear();
            }
        };
        Activated+=delegate{
            if(WindowState!=FormWindowState.Minimized && preview!=null && !preview.IsDisposed && preview.Visible && preview.Bounds.IntersectsWith(Bounds))
                preview.Hide();
        };
        Shown+=delegate{
            if ((!File.Exists(Path.Combine(Paths.Home,"preview.off"))) || args.Contains("--preview")) ShowPreview();
            if(autoPage!=null) Connect(autoPage);
        };
        string initial="",selected="";
        try{
            if(File.Exists(Locations.Settings))Locations.Load(out initial,out selected);
            else initial=Environment.GetEnvironmentVariable("EMOTELAB_CACHE")??"";
        }catch(Exception e){Paths.Log(e.Message);}
        ChangeSource(initial,selected,true);
        string open=args.FirstOrDefault(t=>t.EndsWith(".png",StringComparison.OrdinalIgnoreCase));
        if (open!=null && Model!=null) {
            string png=Path.Combine(CurrentPath,Path.GetFileName(open));
            if (tiles.ContainsKey(png) && (Path.GetFileName(open)==open || Locations.Same(png,open))) autoPage=png;
        }
        Paths.Log("启动  scale="+scale+"  desktop="+Screen.PrimaryScreen.WorkingArea+"  model="+Model);
    }
    static void Browse(string path) { if(Directory.Exists(path))Process.Start("explorer.exe","\""+path+"\""); }
    string CurrentPath {get{return currentFolder==null?"":currentFolder.Folder;}}
    void Connect(string file){
        if(currentFolder==null || !tiles.ContainsKey(file))return;
#if SAI2
        if(!SelectApp(false))return;
#endif
        SelectTile(file);
        engine.RequestOpen(Model,file);
    }
#if SAI2
    bool SelectApp(bool always){
        try {
            if(!SaiBridge.ChooseApp(this,always))return false;
            if(always)Report("SAI2 程序已设置为 "+SaiBridge.App,false);
            return true;
        }catch(Exception e){Report(e.Message,true);return false;}
    }
#endif
    void PickFolder(){
        using(var form=new Form{Text="选择贴图目录",Font=Font,BackColor=BackColor,StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,ClientSize=new Size(S(630),S(192))}){
            var title=new Label{Text="可选择 EmoteLab 安装目录、Texture Cache、模型目录或直接存放 PNG 的文件夹。",TextAlign=ContentAlignment.MiddleLeft};
            title.SetBounds(S(18),S(10),S(596),S(36));
            var input=new TextBox{Text=String.IsNullOrEmpty(manual)?CurrentPath:manual};
            input.SetBounds(S(20),S(57),S(490),S(30));
            var browse=MakeButton("浏览…",delegate{
                using(var d=new FolderBrowserDialog{ShowNewFolderButton=false,Description="请选择贴图目录"}){
                    if(Directory.Exists(input.Text))d.SelectedPath=input.Text;
                    if(d.ShowDialog(form)==DialogResult.OK)input.Text=d.SelectedPath;
                }
            },false);
            browse.SetBounds(S(519),S(51),S(90),S(35));
            var note=new Label{Text="切换后旧目录将停止同步。只有 EmoteLab 正在使用的目录才能刷新预览。",ForeColor=Color.DimGray};
            note.SetBounds(S(20),S(97),S(592),S(29));
            var ok=MakeButton("使用此目录",delegate{
                if(String.IsNullOrWhiteSpace(input.Text)){note.Text="请先输入或浏览选择一个文件夹。";note.ForeColor=Color.Sienna;return;}
                if(ChangeSource(input.Text,CurrentPath,false))form.DialogResult=DialogResult.OK;
                else {note.Text=status.Text;note.ForeColor=Color.Sienna;}
            },true);
            var cancel=MakeButton("取消",delegate{form.DialogResult=DialogResult.Cancel;},false);
            ok.SetBounds(S(489),S(134),S(120),S(38));cancel.SetBounds(S(380),S(134),S(98),S(38));
            form.Controls.AddRange(new Control[]{input,title,browse,note,ok,cancel});
            form.AcceptButton=ok;form.CancelButton=cancel;form.ShowDialog(this);
        }
    }
    internal bool ChangeSource(string path,string selected,bool initial) {
        try {
            string root=String.IsNullOrWhiteSpace(path)?"":Locations.Normalize(path);
            string actual=root;
            var choices=root==""?Locations.Detect(out actual):Locations.Resolve(root);
            if(choices.Count==0)throw new IOException(root==""?"未识别到贴图。请启用自定义贴图后刷新，或点击「选择目录」。":"没有找到 PNG。请选择实际的贴图文件夹。");
            var next=choices.FirstOrDefault(f=>Locations.Same(f.Folder,selected))??choices[0];
            var files=next.Files();
            if(files.Length==0)throw new IOException("未找到 PNG，请重新选择目录。");
            manual=root;source=actual;
            loading=true;
            try{
                model.Items.Clear();model.Items.AddRange(choices.ToArray());model.SelectedItem=next;
            }finally{loading=false;}
            ApplyFolder(next,files);
            return true;
        } catch(Exception e){
            if(initial){
                manual=path??"";modeLabel.Text=manual==""?"自动":"手动";
                directoryLabel.Text=manual==""?"尚未找到可用的贴图目录":manual;
                help.SetToolTip(directoryLabel,directoryLabel.Text);
            }
            Report(e.Message+(initial?"":"  当前目录未改变。"),true);return false;
        }
    }
    void ApplyFolder(TextureFolder next,string[] files){
        bool switched=currentFolder!=null && !Locations.Same(next.Folder,CurrentPath);
        lock(destinationLock){
            if(switched){
                bool paused=engine.Paused;engine.Stop();
                engine=new Engine(this){Paused=paused};
                dirty.Clear();chosen="";
            }
            currentFolder=next;
        }
        modeLabel.Text=manual==""?"自动":"手动";
        directoryLabel.Text=next.Folder;
        help.SetToolTip(directoryLabel,next.Folder);
        ShowFiles(files);
        Report(next.Label+"  ·  "+files.Length+" 张贴图"+(switched?"，原目录已断开。":"。")+(engine.Paused?"当前已暂停。":"双击缩略图开始绘制。"),false);
        try{Locations.Save(manual,next.Folder);}
        catch(Exception e){Report("目录已切换，但未能保存路径。"+e.Message,true);}
        Paths.Log("贴图目录 "+source+" -> "+next.Folder);
    }
    public bool Commit(Engine owner,string temp,string target,string hash,bool force) {
        lock(destinationLock){
            if(engine!=owner || (owner.Paused&&!force) || !Locations.Same(CurrentPath,Path.GetDirectoryName(target)))return false;
            Paths.ReplaceTexture(temp,target,hash);
            return true;
        }
    }
    void Add(Control c, int x,int y,int w,int h) {
        c.SetBounds(S(x),S(y),S(w),S(h));
        Controls.Add(c);
    }
    Button MakeButton(string label,Action action,bool primary) {
        var b=new Button{Text=label,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,UseVisualStyleBackColor=false,
            ForeColor=primary?Color.White:Ink,BackColor=primary?Teal:Color.White};
        b.FlatAppearance.BorderColor=primary?Teal:Color.FromArgb(207,217,227);
        b.Click+=delegate{action();}; return b;
    }
    void ButtonAt(string title,int x,int y,int w,Action action,bool primary) { Add(MakeButton(title,action,primary),x,y,w,35); }
    Button FooterButton(Control c,string title,int x,Action action,bool primary) {
        var b=MakeButton(title,action,primary);
        b.SetBounds(ClientSize.Width-S(x),S(12),S(106),S(38));
        b.Anchor=AnchorStyles.Right|AnchorStyles.Top;c.Controls.Add(b);return b;
    }
    void LoadModel() {
        try{
            var next=(TextureFolder)model.SelectedItem;
            var files=next.Files();
            if(files.Length==0)throw new IOException("此模型没有 PNG。");
            ApplyFolder(next,files);
        }catch(Exception e){
            loading=true;model.SelectedItem=currentFolder;loading=false;Report(e.Message,true);
        }
    }
    void ShowFiles(string[] files){
        int id=Interlocked.Increment(ref generation);
        grid.SuspendLayout();
        foreach(var t in tiles.Values) t.Dispose();
        grid.Controls.Clear(); tiles.Clear();
        foreach(var png in files) {
            var file=png;
            var t=new Tile(png,S(134),S(155),S(5));
            t.Click+=delegate{SelectTile(file);};
            t.DoubleClick+=delegate{Connect(file);};
            t.Selected=chosen==file;
            tiles.Add(file,t); grid.Controls.Add(t);
        }
        grid.ResumeLayout();
        ThreadPool.QueueUserWorkItem(delegate{
            foreach(var file in files){if(id!=generation||IsDisposed)break;Thumb(file);}
        });
    }
    void SelectTile(string file) {
        chosen=file;
        foreach(var t in tiles.Values) {t.Selected=t.FileName==file; t.Invalidate();}
    }
    void Thumb(string file) {
        try {
            Bitmap bitmap=new Bitmap(S(118),S(118));
            using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var image=Image.FromStream(f))
            using(var g=Graphics.FromImage(bitmap)) {
                g.Clear(Color.FromArgb(227,233,240));
                g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                double k=Math.Min((double)bitmap.Width/image.Width,(double)bitmap.Height/image.Height);
                int w=(int)(image.Width*k),h=(int)(image.Height*k);
                g.DrawImage(image,(bitmap.Width-w)/2,(bitmap.Height-h)/2,w,h);
            }
            Ui(delegate{ Tile t;if(tiles.TryGetValue(file,out t)) t.SetThumb(bitmap); else bitmap.Dispose(); });
        } catch(Exception e) {Paths.Log(e.Message);}
    }
    public void Published(string file) {
        Ui(delegate{
            if(tiles.ContainsKey(file) && chosen!=file) SelectTile(file);
            if(WindowState!=FormWindowState.Minimized) ThreadPool.QueueUserWorkItem(delegate{Thumb(file);});
            else dirty.Add(file);
        });
    }
    void ShowPreview() {
        if(preview==null||preview.IsDisposed) {
            preview=new Preview(scale);
            preview.Show();
        } else { preview.WindowState=FormWindowState.Normal;preview.Show();preview.Activate(); }
        string off=Path.Combine(Paths.Home,"preview.off");
        if(File.Exists(off)) File.Delete(off);
    }
    public void Opened(string file,Engine owner) {
        Ui(delegate{
            if(engine!=owner || !tiles.ContainsKey(file))return;
            SelectTile(file);
            WindowState=FormWindowState.Minimized;
            if(preview!=null && !preview.IsDisposed && !preview.Visible)preview.Show();
        });
    }
    void Ui(Action a) {
        if(IsDisposed||Disposing) return;
        try { if(InvokeRequired) BeginInvoke(a); else a(); } catch (InvalidOperationException) {}
    }
    public void Report(string message,bool err,Engine owner=null) {
        Ui(delegate{
            if(owner!=null && engine!=owner)return;
            status.Text=message;
            status.ForeColor=err?Color.FromArgb(173,66,16):Teal;
            if(preview!=null && !preview.IsDisposed) preview.Note(message,err);
        });
    }
    public DialogResult Confirm(string title,string message,MessageBoxButtons buttons) {
        return (DialogResult)Invoke(new Func<DialogResult>(delegate{
            WindowState=FormWindowState.Normal;
            Activate();
            return MessageBox.Show(this,message,title,buttons,MessageBoxIcon.Question,
                buttons==MessageBoxButtons.YesNo?MessageBoxDefaultButton.Button2:MessageBoxDefaultButton.Button3);
        }));
    }
    class Tile:Control {
        public readonly string FileName;
        public bool Selected;
        Bitmap thumb;
        public Tile(string name,int w,int h,int pad) {
            FileName=name;Size=new Size(w,h); Margin=new Padding(pad);
            DoubleBuffered=true;Cursor=Cursors.Hand;AccessibleName=Path.GetFileNameWithoutExtension(name);
            BackColor=Color.White;
            SetStyle(ControlStyles.StandardDoubleClick,true);
        }
        public void SetThumb(Bitmap b) { if(thumb!=null) thumb.Dispose();thumb=b;Invalidate(); }
        protected override void OnPaint(PaintEventArgs e) {
            int inset=Width*8/134;
            if(thumb!=null) e.Graphics.DrawImageUnscaled(thumb,inset,inset);
            var rect=new Rectangle(1,Width-inset,Width-2,Height-Width+inset);
            TextRenderer.DrawText(e.Graphics,AccessibleName,Font,rect,Selected?Teal:Ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(Selected) using(var pen=new Pen(Teal,3)) e.Graphics.DrawRectangle(pen,1,1,Width-3,Height-3);
        }
        protected override void Dispose(bool disposing) {if(disposing && thumb!=null)thumb.Dispose();base.Dispose(disposing);}
    }
}
static class Program {
    [STAThread] static void Main(string[] args) {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        bool first;
#if HSJ
        const string key="ELabSyncHSJ";
#elif SAI2
        const string key="ELabSyncSAI2";
#else
        const string key="ELabSync";
#endif
        using(var single=new Mutex(true,@"Local\"+key+".local",out first))
        using(var again=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\"+key+".Reopen.local")) {
            if(!first){again.Set();return;}
            try {
                using(var w=new MainWindow(args))
                using(var timer=new System.Windows.Forms.Timer{Interval=350}) {
                    timer.Tick+=delegate{if(again.WaitOne(0)){w.WindowState=FormWindowState.Normal;w.Show();w.Activate();}};
                    timer.Start();Application.Run(w);
                }
            } catch(Exception ex) {Paths.Log(ex.ToString());MessageBox.Show(ex.Message,"贴图同步");}
        }
    }
}
