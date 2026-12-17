using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using System.Threading;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Runtime.InteropServices;

class MainWindow : Form {
    static readonly Color Ink=Color.FromArgb(31,43,60), Teal=Color.FromArgb(0,114,112);
    readonly FlowLayoutPanel grid=new FlowLayoutPanel();
    readonly Label status=new Label(), tip=new Label();
    readonly ComboBox model=new ComboBox();
    readonly Dictionary<string,Tile> tiles=new Dictionary<string,Tile>();
    readonly HashSet<string> dirty=new HashSet<string>();
    readonly Engine engine;
    Preview preview;
    Button pause;
    readonly float scale;
    string chosen="";
    string autoPage;
    public string Model { get { return model.SelectedItem as string; } }
    int S(int n) { return (int)Math.Round(n*scale); }
    public MainWindow(string[] args) {
        using(var g=CreateGraphics()) scale=g.DpiX/96f;
#if SAI2
        Text="EmoteLab 贴图同步  /  SAI2";
#else
        Text="EmoteLab 贴图同步  /  Photoshop";
#endif
        Font=new Font("Microsoft YaHei UI",9f);
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition=FormStartPosition.Manual;
        BackColor=Color.FromArgb(243,246,249);
        ForeColor=Ink;
        int w=932, h=696;
        var area=Screen.PrimaryScreen.WorkingArea;
        ClientSize=new Size(S(w),Math.Min(S(h),area.Height-S(62)));
        MinimumSize=new Size(S(921),S(470));
        Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
        var headline=new Label{Text="贴图工作台",Font=new Font(Font.FontFamily,16,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft};
        Add(headline,22,12,155,40);
        model.DropDownStyle=ComboBoxStyle.DropDownList;
        Add(model,185,21,208,28);
        model.SelectedIndexChanged+=delegate{LoadModel();};
        Action previewAction=delegate{ShowPreview();};
        ButtonAt("悬浮预览",411,16,104,previewAction,false);
        ButtonAt("分层稿目录",525,16,112,delegate{if(Model!=null) Browse(Paths.Work(Model));},false);
        ButtonAt("贴图目录",647,16,100,delegate{if(Model!=null) Browse(Paths.Textures(Model));},false);
        ButtonAt("备份",757,16,68,delegate{Browse(Paths.Home);},false);
        ButtonAt("说明",835,16,55,delegate{
            string f=Path.Combine(Paths.Home,"使用说明.txt"); if(File.Exists(f))Process.Start(f);
        },false);
#if SAI2
        headline.Text="SAI2 贴图";
        tip.Text="双击贴图打开 SAI2。停笔后自动保存专用 PSD 并更新 PNG。请先等预览刷新，再切到其他窗口。";
#else
        tip.Text="双击贴图在 PS 中绘制，停笔自动更新 PNG。按 Ctrl+S 保存分层稿。";
#endif
        tip.ForeColor=Color.FromArgb(71,88,109);
        tip.TextAlign=ContentAlignment.MiddleLeft;
        Add(tip,24,52,820,32);
        grid.BackColor=BackColor;
        grid.AutoScroll=true;
        grid.SetBounds(S(20),S(93),ClientSize.Width-S(30),ClientSize.Height-S(164));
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
        FooterButton(footer,"立即同步",126,delegate{engine.Push();},true);
        FormClosing+=delegate{engine.Stop(); if(preview!=null && !preview.IsDisposed) preview.Shutdown();};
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
            if(autoPage!=null) engine.RequestOpen(Model,autoPage);
        };
        if (Directory.Exists(Paths.Cache)) {
            foreach(string path in Directory.GetDirectories(Paths.Cache).OrderByDescending(Directory.GetLastWriteTimeUtc)) {
                var id=Path.GetFileName(path);
                if(Directory.Exists(Paths.Textures(id))) model.Items.Add(id);
            }
        }
        if(model.Items.Count>0) model.SelectedIndex=0;
        else Report("未找到贴图。请在 EmoteLab 中启用自定义贴图，再重新启动本工具。",true);
        string open=args.FirstOrDefault(t=>t.EndsWith(".png",StringComparison.OrdinalIgnoreCase));
        if (open!=null && Model!=null) {
            string png=Path.Combine(Paths.Textures(Model),Path.GetFileName(open));
            if (tiles.ContainsKey(png)) autoPage=png;
        }
        Paths.Log("启动  scale="+scale+"  desktop="+Screen.PrimaryScreen.WorkingArea+"  model="+Model);
    }
    static void Browse(string path) { Process.Start("explorer.exe","\""+path+"\""); }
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
        grid.SuspendLayout();
        foreach(var t in tiles.Values) t.Dispose();
        grid.Controls.Clear(); tiles.Clear();
        string current=Model;
        string[] files=Directory.GetFiles(Paths.Textures(current),"*.png")
            .OrderBy(x=>Regex.Replace(Path.GetFileName(x),@"_\d+(?=\.)",m=>m.Value.Substring(1).PadLeft(6,'0'))).ToArray();
        foreach(var png in files) {
            var file=png;
            var t=new Tile(png,S(134),S(155),S(5));
            t.Click+=delegate{SelectTile(file);};
            t.DoubleClick+=delegate{SelectTile(file);engine.RequestOpen(current,file);};
            tiles.Add(file,t); grid.Controls.Add(t);
        }
        grid.ResumeLayout();
        ThreadPool.QueueUserWorkItem(delegate{
            foreach(var file in files) Thumb(file);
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
    public void Opened(string file) {
        Ui(delegate{
            SelectTile(file);
            WindowState=FormWindowState.Minimized;
            if(preview!=null && !preview.IsDisposed && !preview.Visible)preview.Show();
        });
    }
    void Ui(Action a) {
        if(IsDisposed||Disposing) return;
        try { if(InvokeRequired) BeginInvoke(a); else a(); } catch (InvalidOperationException) {}
    }
    public void Report(string message,bool err) {
        Ui(delegate{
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
#if SAI2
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
