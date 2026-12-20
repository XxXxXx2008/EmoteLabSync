using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

// Read selected fields of the local Windows 3.5.1 draft. Skip the drawing
// history without loading it into memory. Never open the draft for writing.
sealed class HsjMessage {
    readonly Dictionary<int,List<byte[]>> blocks = new Dictionary<int,List<byte[]>>();
    readonly Dictionary<int,ulong> numbers = new Dictionary<int,ulong>();
    static ulong Varint(BinaryReader reader){
        ulong result=0;
        for(int s=0;s<64;s+=7){
            byte b=reader.ReadByte();
            if(s==63 && b>1)break;
            result|=(ulong)(b&127)<<s;
            if(b<128)return result;
        }
        throw new InvalidDataException("草稿字段损坏。");
    }
    public static HsjMessage Read(string path,params int[] fields){
        using(var f=HsjDraft.Open(path))return new HsjMessage(f,fields);
    }
    HsjMessage(Stream stream,int[] fields){
        using(var r=new BinaryReader(stream)){
            int count=0;
            while(stream.Position<stream.Length){
                if(++count>2000000)throw new InvalidDataException("草稿记录过多。");
                ulong key=Varint(r);
                int number=checked((int)(key>>3));
                if(number<1)throw new InvalidDataException("草稿还未保存完毕。");
                switch((int)(key&7)){
                    case 0:numbers[number]=Varint(r);break;
                    case 1:numbers[number]=r.ReadUInt64();break;
                    case 5:numbers[number]=r.ReadUInt32();break;
                    case 2:
                        int len=checked((int)Varint(r));
                        if(len>stream.Length-stream.Position)throw new EndOfStreamException();
                        if(fields!=null && Array.IndexOf(fields,number)<0){stream.Position+=len;break;}
                        if(len>16*1024*1024)throw new InvalidDataException("图层描述过大。");
                        if(!blocks.ContainsKey(number))blocks[number]=new List<byte[]>();
                        blocks[number].Add(r.ReadBytes(len));
                        break;
                    default:throw new InvalidDataException("无法识别此版本草稿。");
                }
            }
        }
    }
    public int Int(int n){return numbers.ContainsKey(n)?unchecked((int)numbers[n]):0;}
    public float Float(int n){return BitConverter.ToSingle(BitConverter.GetBytes(Int(n)),0);}
    public string Text(int n){return blocks.ContainsKey(n)?Encoding.UTF8.GetString(blocks[n][0]):"";}
    public IEnumerable<HsjMessage> Children(int n){
        if(blocks.ContainsKey(n))foreach(byte[] b in blocks[n])yield return new HsjMessage(new MemoryStream(b),null);
    }
}

sealed class HsjDraft {
    public string Folder,Title;
    public Size Size;
    public DateTime Changed;
    public override string ToString(){return Title+"   ·   "+Size.Width+" × "+Size.Height+"   ·   "+Changed.ToString("yyyy-MM-dd HH:mm:ss");}
    public static FileStream Open(string path){
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    }
    public static string Root(){
        var cfg=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".hsjpro.ini");
        if(File.Exists(cfg))foreach(string line in File.ReadAllLines(cfg)){
            var pair=line.Split(new[]{'='},2);
            if(pair.Length!=2 || pair[0].Trim()!="rootDir")continue;
            string dir=pair[1].Trim().Trim('"').Replace('/','\\');
            if(Path.IsPathRooted(dir))return Path.Combine(dir,"drafts");
        }
        return "";
    }
    public static HsjDraft From(string folder){
        string info=Path.Combine(folder,"info");
        var m=HsjMessage.Read(info,9);
        return new HsjDraft{Folder=folder,Title=m.Text(9),Size=new Size(m.Int(3),m.Int(4)),Changed=File.GetLastWriteTime(info)};
    }
    public static IEnumerable<HsjDraft> Find(string root,Size match){
        if(!Directory.Exists(root))yield break;
        foreach(string folder in Directory.EnumerateDirectories(root,"HuaShiJiePRO_*")){
            HsjDraft d;
            try{d=From(folder);}catch(Exception){continue;}
            if(d.Size==match)yield return d;
        }
    }
    public string Paint {
        get{
            string auto=Path.Combine(Folder,"paint_as.dat"),saved=Path.Combine(Folder,"paint.dat");
            return File.GetLastWriteTimeUtc(auto)>File.GetLastWriteTimeUtc(saved)?auto:saved;
        }
    }
    public string Stamp(){
        string path=Paint;
        var sb=new StringBuilder();
        foreach(string file in new[]{path}.Concat(Directory.GetFiles(Path.Combine(Folder,"layers")).OrderBy(x=>x))){
            var f=new FileInfo(file);
            sb.Append(f.Name).Append('/').Append(f.LastWriteTimeUtc.Ticks).Append('/').Append(f.Length).Append('|');
        }
        return sb.ToString();
    }
    public sealed class Layer {
        public string Path,Name;
        public float Opacity;
        public bool Visible;
    }
    public List<Layer> Layers(){
        var m=HsjMessage.Read(Paint,20);
        if(m.Int(5)!=Size.Width || m.Int(6)!=Size.Height)
            throw new InvalidDataException("草稿尺寸已改变，请还原尺寸或重新关联。");
        var layers=new List<Layer>();
        foreach(var node in m.Children(20)){
            if(node.Int(1)!=0)
                throw new InvalidDataException("暂不支持动画或特殊图层。");
            foreach(var a in node.Children(2).SelectMany(t=>t.Children(1))){
                if(!Regex.IsMatch(a.Text(1),"^[a-fA-F0-9]{32}$"))
                    throw new InvalidDataException("请将组或特殊图层合并为普通图层再同步。");
                if(a.Int(3)!=0 || a.Int(6)!=0 || !(a.Float(2)>=0 && a.Float(2)<=1))
                    throw new InvalidDataException("请使用正常混合模式的普通图层。");
                layers.Add(new Layer{Path=Path.Combine(Folder,"layers",a.Text(1)),Name=a.Text(8),Opacity=a.Float(2),Visible=a.Int(4)!=0});
            }
        }
        if(layers.Count==0)throw new InvalidDataException("草稿图层尚未就绪。");
        return layers;
    }
    [DllImport("libzstd.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern UIntPtr ZSTD_decompress([Out] byte[] dest,UIntPtr destLen,byte[] src,UIntPtr srcLen);
    static int Be(BinaryReader r){return System.Net.IPAddress.NetworkToHostOrder(r.ReadInt32());}
    static void Check(bool ok){
        if(!ok)throw new InvalidDataException("图层尚未写完或格式不兼容，已保留原 PNG。");
    }
    void Blend(byte[] dest,Layer layer){
        using(var stream=Open(layer.Path))
        using(var r=new BinaryReader(stream)){
            Check(r.ReadByte()==104 && r.ReadByte()==115 && r.ReadByte()==106 && Be(r)==2);
            Check(Be(r)==Size.Width && Be(r)==Size.Height);
            int chunks=r.ReadByte();
            stream.Position=100;
            for(int k=0;k<chunks;k++){
                int len=Be(r),compressed=Be(r),x=Be(r),y=Be(r),w=Be(r),h=Be(r);
                Check(w>0 && h>0 && w<=Size.Width && h<=Size.Height && x>=0 && y>=0 && x<=Size.Width-w && y<=Size.Height-h);
                Check(len==w*h*4 && compressed>0 && compressed<=len+1024*1024 && compressed<=stream.Length-stream.Position);
                byte[] data=r.ReadBytes(compressed),raw=new byte[len];
                Check(data.Length==compressed && ZSTD_decompress(raw,(UIntPtr)len,data,(UIntPtr)compressed).ToUInt64()==(ulong)len);
                // The draft stores rows from bottom to top, relative to the canvas.
                for(int j=0;j<h;j++){
                    int d=((Size.Height-1-y-j)*Size.Width+x)*4;
                    for(int i=j*w*4,end=i+w*4;i<end;i+=4,d+=4){
                        int alpha=raw[i+3];
                        if(alpha==0)continue;
                        int a=(int)(alpha*layer.Opacity+0.5f);
                        if(a==0)continue;
                        int old=dest[d+3]*(255-a),total=a*255+old;
                        for(int c=0;c<3;c++){
                            int src=Math.Min(255,(raw[i+2-c]*255+alpha/2)/alpha);
                            dest[d+c]=(byte)((src*a*255+dest[d+c]*old+total/2)/total);
                        }
                        dest[d+3]=(byte)((total+127)/255);
                    }
                }
            }
            Check(stream.Position==stream.Length);
        }
    }
    public void Export(string path,string reference=null,bool allowEmpty=false){
        Check(Size.Width>0 && Size.Height>0 && Size.Width<=8192 && Size.Height<=8192 && (long)Size.Width*Size.Height<=20000000);
        byte[] pixels=new byte[Size.Width*Size.Height*4];
        var layers=Layers();
        bool written=false;
        foreach(var layer in layers){
            if(layer.Visible && layer.Opacity>0 && File.Exists(layer.Path)){Blend(pixels,layer);written=true;}
        }
        if(!written && !allowEmpty)throw new InvalidDataException("没有可见图层。确需清空贴图请点「立即同步」。");
        // Restore unmodified transparent RGB, including the invisible padding
        // outside parts of an atlas. This also makes undo return the exact PNG.
        if(File.Exists(reference)){
            bool same=true;
            using(var original=new Bitmap(reference)){
                Check(original.Size==Size);
                byte[] src=new byte[pixels.Length];
                var bits=original.LockBits(new Rectangle(Point.Empty,Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try{Marshal.Copy(bits.Scan0,src,0,src.Length);}finally{original.UnlockBits(bits);}
                for(int i=0;i<src.Length;i+=4){
                    int a=pixels[i+3];
                    if(a!=src[i+3]){same=false;continue;}
                    for(int c=i;c<i+3;c++){
                        if(pixels[c]==src[c])continue;
                        if(a==0 || (a<255 && Math.Abs((pixels[c]*a+127)/255-(src[c]*a+127)/255)<=1))pixels[c]=src[c];
                        else same=false;
                    }
                }
            }
            if(same){File.Copy(reference,path);return;}
        }
        using(var b=new Bitmap(Size.Width,Size.Height,PixelFormat.Format32bppArgb)){
            var bits=b.LockBits(new Rectangle(Point.Empty,Size),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try{Marshal.Copy(pixels,0,bits.Scan0,pixels.Length);}finally{b.UnlockBits(bits);}
            b.Save(path,ImageFormat.Png);
        }
    }
}
