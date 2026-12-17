using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

// Compile with /main:LocationTests in an isolated output directory (see test.ps1).
static class LocationTests {
    static int passed;
    static void Check(bool ok,string name) {
        if(!ok)throw new Exception(name);
        Console.WriteLine("OK "+name);passed++;
    }
    static void Png(string file,Color color) {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        using(var bmp=new Bitmap(16,16)){
            using(var g=Graphics.FromImage(bmp)) g.Clear(color);
            bmp.Save(file,ImageFormat.Png);
        }
    }
    static Engine Owner(MainWindow w){
        return (Engine)typeof(MainWindow).GetField("engine",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(w);
    }
    [STAThread] static int Main() {
        Application.EnableVisualStyles();
        string temp=Path.Combine(Path.GetTempPath(),"EL-tests-"+Guid.NewGuid().ToString("N"));
        string check=Path.Combine(Paths.Home,"fixtures");
        string custom=Path.Combine(check,@"EmoteLab_Data\StreamingAssets\Texture Cache\角色 A\Custom Textures");
        string other=Path.Combine(temp,"角色 A");
        string file=Path.Combine(other,"part.PNG");
        string old=Path.Combine(custom,"part.png");
        string model=Path.GetDirectoryName(custom),cache=Path.GetDirectoryName(model);
        try{
            Png(old,Color.Blue);Png(file,Color.Orange);
            Png(Path.Combine(cache,@"角色 B\Custom Textures\other.png"),Color.Green);
            File.WriteAllText(Path.Combine(other,"not.png.txt"),"skip");
            string automatic;
            var auto=Locations.Detect(out automatic);
            Console.WriteLine("Local discovery: "+automatic+" ("+auto.Count+" model folders)");
            Check(Locations.Resolve(check).Count==2,"installation root");
            Check(Locations.Resolve(cache).Count==2,"cache with multiple models");
            Check(Locations.Resolve(model).Single().Folder==custom,"model folder");
            Check(Locations.Resolve(custom).Single().Files().Single()==old,"Custom Textures");
            Check(Locations.Resolve(other+"\\").Single().Files().Single()==file,"arbitrary PNG directory on "+Path.GetPathRoot(other));
            Check(Locations.Resolve(custom)[0].Key!=Locations.Resolve(other)[0].Key,"same label, isolated working files");
            string steam=Path.Combine(check,"steamapps");Directory.CreateDirectory(steam);
            File.WriteAllText(Path.Combine(steam,"libraryfolders.vdf"),"\"path\"\t\""+temp.Replace(@"\",@"\\")+"\"");
            Check(Locations.SteamLibraries(check).Contains(temp),"secondary Steam library");
            Locations.Save(check,custom);
            using(var w=new MainWindow(new string[0])){
                var owner=Owner(w);
                Check(w.Model==Locations.Resolve(custom)[0].Key,"restore selected model on startup");
                Check(w.ChangeSource(other,"",false),"switch to custom directory");
                Check(!w.ChangeSource(steam,"",false),"reject empty folder");
                Check(!w.ChangeSource(Path.Combine(temp,"missing"),"",false),"reject missing folder");
                string root,selected;
                Locations.Load(out root,out selected);
                Check(root==other&&selected==other,"invalid choice retains previous directory");
                Check(!w.Commit(owner,old,old,Paths.Hash(old),false),"retired writer blocked");
                Check(!w.Commit(Owner(w),file,old,Paths.Hash(old),false),"wrong destination blocked");
                string oldHash=Paths.Hash(file);
                Check(w.Commit(Owner(w),old,file,oldHash,false) && Paths.Hash(file)==Paths.Hash(old),"replace from "+Path.GetPathRoot(old)+" to "+Path.GetPathRoot(file));
                bool blocked=false;
                try{w.Commit(Owner(w),old,file,oldHash,false);}catch(IOException){blocked=true;}
                Check(blocked && !Directory.EnumerateFiles(other,"*.tmp").Any(),"external conflict and staging cleanup");
                Check(w.ChangeSource(check,custom,false),"return to multiple models");
                Check(w.Controls.OfType<Button>().Any(b=>b.Text=="选择目录") &&
                      w.Controls.OfType<Button>().Any(b=>b.Text=="自动识别"),"location controls available");
                w.Close();
            }
            using(var w=new MainWindow(new string[0])){
                Check(w.Model==Locations.Resolve(custom)[0].Key,"selection persists after restart");
                if(auto.Count>0){
                    Check(w.ChangeSource("",selected:"",initial:false),"switch back to automatic recognition");
                    string root,selected;Locations.Load(out root,out selected);
                    Check(root=="" && auto.Any(f=>Locations.Same(f.Folder,selected)),"automatic preference persisted");
                }
                w.Close();
            }
            Console.WriteLine("{0} passed",passed);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{
            if(File.Exists(file))File.Delete(file);
            if(File.Exists(Path.Combine(other,"not.png.txt"))) File.Delete(Path.Combine(other,"not.png.txt"));
            if(Directory.Exists(other))Directory.Delete(other);
            if(Directory.Exists(temp))Directory.Delete(temp);
        }
    }
}
