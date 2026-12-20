using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

// PSD v1, RGB 8-bit. Read SAI's merged preview so SAI does all compositing.
static class SaiPsd {
    static short I16(BinaryReader r) { return IPAddress.NetworkToHostOrder(r.ReadInt16()); }
    static int I32(BinaryReader r) { return IPAddress.NetworkToHostOrder(r.ReadInt32()); }
    static void Short(BinaryWriter w,int n){w.Write(IPAddress.HostToNetworkOrder((short)n));}
    static void Long(BinaryWriter w,int n){w.Write(IPAddress.HostToNetworkOrder(n));}
    static void Tag(BinaryWriter w,string s){w.Write(Encoding.ASCII.GetBytes(s));}
    static void Require(bool ok){if(!ok) throw new InvalidDataException("PSD 未写完或格式不兼容，未替换贴图。");}
    static void Skip(BinaryReader r){
        int length=I32(r);
        if (length<0 || length>r.BaseStream.Length-r.BaseStream.Position) throw new EndOfStreamException();
        r.BaseStream.Position+=length;
    }
    static byte[] Pack(byte[] data,int w,int h,out byte[] counts){
        counts=new byte[h*2];
        using(var ms=new MemoryStream()){
            for(int row=0;row<h;row++){
                long start=ms.Position;
                int i=row*w,end=i+w;
                while(i<end){
                    int j=i+1;
                    while(j<end && j<i+128 && data[j]==data[i]) j++;
                    if(j-i>=3){
                        ms.WriteByte((byte)(257-(j-i)));ms.WriteByte(data[i]);i=j;
                    } else {
                        j=i+1;
                        while(j<end && j<i+128 && !(j+2<end && data[j]==data[j+1] && data[j]==data[j+2]))j++;
                        ms.WriteByte((byte)(j-i-1));ms.Write(data,i,j-i);i=j;
                    }
                }
                int n=(int)(ms.Position-start);
                counts[2*row]=(byte)(n>>8);counts[2*row+1]=(byte)n;
            }
            return ms.ToArray();
        }
    }
    static long OpenSize(BinaryWriter w){long p=w.BaseStream.Position;Long(w,0);return p;}
    static void CloseSize(BinaryWriter w,long p) {
        long end=w.BaseStream.Position;
        w.BaseStream.Position=p;Long(w,checked((int)(end-p-4)));w.BaseStream.Position=end;
    }
    static void Layer(BinaryWriter wr,string english,string label,int width,int height,byte[][] encoded) {
        Long(wr,0);Long(wr,0);Long(wr,height);Long(wr,width);Short(wr,4);
        foreach(int c in new[]{3,0,1,2}){
            Short(wr,c==3?-1:c);Long(wr,encoded==null ? 3:2+2*height+encoded[c].Length);
        }
        Tag(wr,"8BIMnorm");wr.Write(new byte[]{255,0,8,0});
        long extra=OpenSize(wr);Long(wr,0); Long(wr,0);
        wr.Write((byte)english.Length);Tag(wr,english);
        for(int n=english.Length+1;n%4!=0;n++)wr.Write((byte)0);
        Tag(wr,"8BIMluni");Long(wr,4+2*label.Length);Long(wr,label.Length);wr.Write(Encoding.BigEndianUnicode.GetBytes(label));
        CloseSize(wr,extra);
    }
    public static void Create(string path,string psd,string mark="") {
        using(var b=new Bitmap(path)){
            int w=b.Width,h=b.Height;
            if(w>8192||h>8192||(long)w*h>20000000) throw new IOException("画布超出支持范围。");
            var bits=b.LockBits(new Rectangle(Point.Empty,b.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            var raw=new byte[w*h*4];Marshal.Copy(bits.Scan0,raw,0,raw.Length);b.UnlockBits(bits);
            byte[][] enc=new byte[4][],lengths=new byte[4][],merged=new byte[4][];
            int[] offsets={2,1,0,3};
            for(int c=0;c<4;c++){
                byte[] pixels=new byte[w*h];
                for(int i=0;i<pixels.Length;i++)pixels[i]=raw[4*i+offsets[c]];
                enc[c]=Pack(pixels,w,h,out lengths[c]);
            }
            using(var wr=new BinaryWriter(new FileStream(psd,FileMode.CreateNew,FileAccess.Write,FileShare.None))){
                Tag(wr,"8BPS");Short(wr,1);wr.Write(new byte[6]);Short(wr,4);
                Long(wr,h);Long(wr,w);Short(wr,8);Short(wr,3);
                Long(wr,0);
                Long(wr,14);Tag(wr,"8BIM");Short(wr,1024);Short(wr,0);Long(wr,2);Short(wr,1);
                long section=OpenSize(wr),layers=OpenSize(wr);
                Short(wr,-2);
                Layer(wr,"Base"+mark,"原贴图"+mark,w,h,enc); Layer(wr,"Draw","绘制",1,1,null);
                foreach(int c in new[]{3,0,1,2}){Short(wr,1);wr.Write(lengths[c]);wr.Write(enc[c]);}
                for(int j=0;j<4;j++){Short(wr,0);wr.Write((byte)0);}
                if(wr.BaseStream.Position%2!=0)wr.Write((byte)0);
                CloseSize(wr,layers);Long(wr,0);CloseSize(wr,section);
                Short(wr,1);
                for(int c=0;c<3;c++){
                    var m=new byte[w*h];
                    for(int i=0;i<m.Length;i++)m[i]=(byte)(255-((255-raw[4*i+offsets[c]])*raw[4*i+3]+127)/255);
                    merged[c]=Pack(m,w,h,out lengths[c]);
                }
                merged[3]=enc[3];
                for(int c=0;c<4;c++)wr.Write(lengths[c]);
                for(int c=0;c<4;c++)wr.Write(merged[c]);
            }
        }
    }
    static void Unpack(byte[] bytes,int from,int limit,byte[] dest,int index,int width){
        int end=index+width*4;
        while(from<limit){
            int control=bytes[from++];
            if(control==128)continue;
            int len=control<128?control+1:257-control;
            Require(index+len*4<=end);
            if(control<128){
                Require(from+len<=limit);
                while(len-->0){dest[index]=bytes[from++];index+=4;}
            } else {
                Require(from<limit);byte sample=bytes[from++];
                while(len-->0){dest[index]=sample;index+=4;}
            }
        }
        Require(index==end);
    }
    static byte[] Composite(BinaryReader r,Size expected) {
        Require(I32(r)==0x38425053 && I16(r)==1);
        r.BaseStream.Position+=6;
        int channels=I16(r), height=I32(r),width=I32(r);
        if(width!=expected.Width||height!=expected.Height)throw new InvalidDataException("画布大小已改变。请恢复 "+expected.Width+" × "+expected.Height+"。");
        Require(width>0 && height>0 && ((long)width*height)<=20000000);
        Require(I16(r)==8 && I16(r)==3);
        Skip(r);Skip(r);
        int layerSection=I32(r);
        long end=r.BaseStream.Position+layerSection;
        Require(layerSection>6 && end<r.BaseStream.Length && I32(r)>=2);
        int layers=I16(r);
        Require(channels==3 || (channels==4 && layers<0));
        r.BaseStream.Position=end;
        int compression=I16(r); Require(compression==0||compression==1);
        int[] rows=new int[channels*height];
        int total=0;
        for(int j=0;j<rows.Length;j++){
            rows[j]=compression==1 ? (ushort)I16(r) : width;
            Require(rows[j]>0 && rows[j]<=2*width+128);
            total=checked(total+rows[j]);
        }
        Require(total<=r.BaseStream.Length-r.BaseStream.Position);
        byte[] src=r.ReadBytes(total);Require(src.Length==total);
        byte[] data=new byte[width*height*4];
        int p=0;int[] offset={2,1,0,3};
        for(int c=0;c<channels;c++)for(int y=0;y<height;y++){
            int row=y*width*4+offset[c],n=rows[c*height+y];
            if(compression==1)Unpack(src,p,p+n,data,row,width);
            else for(int x=0;x<width;x++)data[row+x*4]=src[p+x];
            p+=n;
        }
        if(channels==3)for(int i=3;i<data.Length;i+=4)data[i]=255;
        return data;
    }
    static void Unmatte(byte[] data,byte[] original) {
        for(int i=0;i<data.Length;i+=4){
            int a=data[i+3];
            if(a==255)continue;
            if(original!=null && original[i+3]==a) {
                bool same=true;
                if (a!=0) for(int c=i;c<i+3;c++) {
                    int expected=255-((255-original[c])*a+127)/255;
                    if(Math.Abs(expected-data[c])>1){same=false; break;}
                }
                if(same){data[i]=original[i];data[i+1]=original[i+1];data[i+2]=original[i+2];continue;}
            }
            if(a==0){data[i]=data[i+1]=data[i+2]=0;continue;}
            for(int c=i;c<i+3;c++) data[c]=(byte)Math.Max(0,255-((255-data[c])*255+a/2)/a);
        }
    }
    public static void Export(string psd,string png,Size expected,string originalPath) {
        byte[] data;
        using(var f=new FileStream(psd,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var r=new BinaryReader(f)) data=Composite(r,expected);
        byte[] original=null;
        if(File.Exists(originalPath))using(var b=new Bitmap(originalPath)){
            if(b.Size==expected){
                original=new byte[data.Length];
                var bits=b.LockBits(new Rectangle(Point.Empty,expected),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                Marshal.Copy(bits.Scan0,original,0,original.Length);b.UnlockBits(bits);
            }
        }
        Unmatte(data,original);
        if(original!=null && System.Linq.Enumerable.SequenceEqual(original,data)){
            File.Copy(originalPath,png); return;
        }
        using(var result=new Bitmap(expected.Width,expected.Height,PixelFormat.Format32bppArgb)){
            var bits=result.LockBits(new Rectangle(Point.Empty,expected),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            Marshal.Copy(data,0,bits.Scan0,data.Length);result.UnlockBits(bits);
            result.Save(png,ImageFormat.Png);
        }
    }
}
