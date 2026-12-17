using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Globalization;

// The thumbnail is composited by Windows. No screen captures, key injection or EmoteLab plug-in.
sealed class Preview:Form {
    [StructLayout(LayoutKind.Sequential)]
    struct R { public int l,t,r,b; public R(int x,int y,int w,int h){l=x;t=y;r=x+w;b=y+h;} }
    [StructLayout(LayoutKind.Sequential)]
    struct Props { public uint flags;public R dest,src;public byte opacity;public int visible,clientOnly; }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dst,IntPtr src,out IntPtr handle);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr handle);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr handle,out Size size);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr handle,ref Props p);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
    IntPtr thumb,source;
    Timer timer=new Timer{Interval=780};
    Size lastSize;
    Rectangle draw;
    Point start;
    bool choosing,dragging,missing;
    float scale;
    readonly string settings=Path.Combine(Paths.Home,"preview.txt");
    readonly string off=Path.Combine(Paths.Home,"preview.off");
    readonly Label status=new Label();
    RectangleF crop;
    static readonly RectangleF standard=new RectangleF(.267f,.052f,.254f,.406f);
    const string title="EmoteLab  ·  右键调整范围";
    int S(int n) {return (int)(scale*n);}
    protected override bool ShowWithoutActivation {get{return true;}}
    public Preview(float factor) {
        scale=factor;
        TopMost=true;ShowInTaskbar=false;Text=title;
        Font=new Font("Microsoft YaHei UI",8.5f);
        StartPosition=FormStartPosition.Manual;
        FormBorderStyle=FormBorderStyle.SizableToolWindow;
        MinimumSize=new Size(S(165),S(180));
        ClientSize=new Size(S(182),S(207));
        BackColor=Color.FromArgb(21,30,42);ForeColor=Color.White;
        var desk=Screen.PrimaryScreen.WorkingArea;
        Location=new Point(desk.Left+S(155),desk.Top+S(185));
        crop=standard;
        try {
            var fields=File.ReadAllLines(settings);
            var r=new Rectangle(int.Parse(fields[0]),int.Parse(fields[1]),int.Parse(fields[2]),int.Parse(fields[3]));
            if(Screen.AllScreens.Any(s=>Rectangle.Intersect(s.WorkingArea,r).Width>S(100)&&s.WorkingArea.Contains(new Point(r.X+40,r.Y+8)))) Bounds=r;
            float[] v=fields.Skip(4).Select(t=>float.Parse(t,CultureInfo.InvariantCulture)).ToArray();
            var region=new RectangleF(v[0],v[1],v[2],v[3]);
            if(region.X>=0 && region.Y>=0 && region.Right<=1.001 && region.Bottom<=1.001 && region.Width>.01&&region.Height>.01) crop=region;
        } catch {}
        status.Dock=DockStyle.Bottom;status.Height=S(25);status.AutoEllipsis=true;
        status.TextAlign=ContentAlignment.MiddleCenter;status.ForeColor=Color.PaleTurquoise;
        status.Text="双击工作台中的贴图开始绘制";
        Controls.Add(status);
        ContextMenuStrip=new ContextMenuStrip();
        ContextMenuStrip.Items.Add("框选预览范围…",null,delegate{Choose();});
        ContextMenuStrip.Items.Add("恢复默认范围",null,delegate{Finish(standard);});
        ContextMenuStrip.Items.Add("显示整个 EmoteLab",null,delegate{Finish(new RectangleF(0,0,1,1));});
        ContextMenuStrip.Items.Add("关闭悬浮预览",null,delegate{Close();});
        Shown+=delegate{Check();timer.Start();};
        timer.Tick+=delegate{Check();};
        Resize+=delegate{UpdateThumb();};
        FormClosed+=delegate{
            timer.Stop();timer.Dispose(); Unlink();
            if(choosing)Bounds=before;
            Save();
            if(!closing) File.WriteAllText(off,"");
        };
        MouseDown+=delegate(object sender,MouseEventArgs e){
            if(!choosing || e.Button!=MouseButtons.Left || !draw.Contains(e.Location))return;
            dragging=true;start=e.Location; Capture=true;
        };
        MouseMove+=delegate(object sender,MouseEventArgs e){if(dragging) Frame(e.Location);};
        MouseUp+=delegate(object sender,MouseEventArgs e){
            if(!dragging) return;
            dragging=false;Capture=false;Frame(start);
            var area=Selection(e.Location);
            if(area.Width<12||area.Height<12)return;
            Finish(new RectangleF((area.X-draw.X)/(float)draw.Width,(area.Y-draw.Y)/(float)draw.Height,
                area.Width/(float)draw.Width,area.Height/(float)draw.Height));
        };
        KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape&&choosing) Finish(crop);};
    }
    bool closing;
    public void Shutdown(){closing=true;Close();}
    Rectangle before,frame;
    public void Note(string msg,bool error) {
        if (choosing) return;
        status.ForeColor=error?Color.LightSalmon:Color.PaleTurquoise;
        string[] bits=msg.Split(new[]{"  ·  "},StringSplitOptions.None);
        if(msg.Contains("已重载")) status.Text=bits[0]+"   ✓ 已刷新";
        else if(msg.Contains("已连接") && bits.Length>1)status.Text=bits[0]+"   ·   已连接";
        else if(msg.Contains("已更新 PNG")) status.Text=bits[0]+"   ·   已写入";
        else status.Text=msg;
    }
    void Save(){
        try {
            var b=choosing?before:Bounds;
            File.WriteAllLines(settings,new[]{b.X.ToString(),b.Y.ToString(),b.Width.ToString(),b.Height.ToString(),
                crop.X.ToString(CultureInfo.InvariantCulture),crop.Y.ToString(CultureInfo.InvariantCulture),
                crop.Width.ToString(CultureInfo.InvariantCulture),crop.Height.ToString(CultureInfo.InvariantCulture)});
        } catch {}
    }
    Rectangle Selection(Point end) {
        return Rectangle.Intersect(draw,Rectangle.FromLTRB(Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),Math.Max(start.X,end.X),Math.Max(start.Y,end.Y)));
    }
    void Frame(Point end) {
        if(frame.Width>0&&frame.Height>0) ControlPaint.DrawReversibleFrame(frame,Color.Black,FrameStyle.Thick);
        frame=RectangleToScreen(Selection(end));
        if(frame.Width>0&&frame.Height>0) ControlPaint.DrawReversibleFrame(frame,Color.Black,FrameStyle.Thick);
    }
    void Choose() {
        if(thumb==IntPtr.Zero||choosing)return;
        before=Bounds;choosing=true;
        var desk=Screen.FromControl(this).WorkingArea;
        Bounds=new Rectangle(desk.X+desk.Width/10,desk.Y+desk.Height/10,desk.Width*8/10,desk.Height*8/10);
        status.Text="拖动鼠标框选角色预览区，按 Esc 取消。";Cursor=Cursors.Cross;UpdateThumb();
    }
    void Finish(RectangleF r) {
        crop=r;
        if(choosing) {
            choosing=false;Bounds=before;Cursor=Cursors.Default;status.Text="已设置预览范围";
        }
        Save();UpdateThumb();
    }
    void Unlink() {
        if(thumb!=IntPtr.Zero) DwmUnregisterThumbnail(thumb);
        thumb=source=IntPtr.Zero;lastSize=Size.Empty;
    }
    void Check() {
        var src=IntPtr.Zero;
        foreach(var p in Process.GetProcessesByName("EmoteLab")) {
            using(p){ try {src=p.MainWindowHandle;} catch{} }
            if(src!=IntPtr.Zero)break;
        }
        if(source!=src)Unlink();
        if(src==IntPtr.Zero||IsIconic(src)){
            if(thumb!=IntPtr.Zero)Unlink();
            if(!missing){missing=true;Invalidate();}return;
        }
        if(thumb==IntPtr.Zero){
            if(DwmRegisterThumbnail(Handle,src,out thumb)!=0){ missing=true;Invalidate();return; }
            source=src; missing=false; Invalidate();UpdateThumb();
            Paths.Log("预览窗口 "+lastSize);
        } else {
            Size size;
            if(DwmQueryThumbnailSourceSize(thumb,out size)!=0)Unlink();
            else if(size!=lastSize)UpdateThumb();
        }
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if(missing) TextRenderer.DrawText(e.Graphics,"请打开 EmoteLab\n并保持窗口未最小化",Font,ClientRectangle,Color.White,
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
    }
    void UpdateThumb(){
        if(thumb==IntPtr.Zero || DwmQueryThumbnailSourceSize(thumb,out lastSize)!=0)return;
        var c=choosing?new RectangleF(0,0,1,1):crop;
        int sw=(int)(lastSize.Width*c.Width),sh=(int)(lastSize.Height*c.Height);
        if(sw<1||sh<1)return;
        int h=ClientSize.Height-status.Height, w=ClientSize.Width;
        double k=Math.Min((double)w/sw,(double)h/sh);
        int dw=(int)(sw*k),dh=(int)(sh*k);
        draw=new Rectangle((w-dw)/2,(h-dh)/2,dw,dh);
        Props props=new Props{flags=31,opacity=255,visible=1,clientOnly=0,
            dest=new R(draw.Left,draw.Top,dw,dh),src=new R((int)(lastSize.Width*c.X),(int)(lastSize.Height*c.Y),sw,sh)};
        if(DwmUpdateThumbnailProperties(thumb,ref props)!=0) Unlink();
    }
}
