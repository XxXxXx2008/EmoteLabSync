using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// The name shown in the model list is never used as the destination path.
sealed class TextureFolder {
    public readonly string Folder,Label,Key;
    public TextureFolder(string folder) {
        var info=new DirectoryInfo(folder);
        Folder=info.FullName;
        bool custom=String.Equals(info.Name,"Custom Textures",StringComparison.OrdinalIgnoreCase) && info.Parent!=null;
        string label=custom ? info.Parent.Name : info.Name;
        if (String.IsNullOrWhiteSpace(label) || label.Contains(":") || label.Contains("\\")) label="PNG";
        Label=label;
        // Support upgrading a pre-release installation without renaming an open PSD.
        string legacy=Path.Combine(Paths.Home,"State",Label);
        string marker=Path.Combine(legacy,"source-directory.txt");
        if(custom && File.Exists(marker) && Locations.Same(Locations.Read(marker),Folder)) {
            Key=Label;
        } else {
            using(var sha=SHA256.Create()){
                var hash=sha.ComputeHash(Encoding.UTF8.GetBytes(Folder.ToUpperInvariant()));
                Key=Label.Substring(0,Math.Min(38,Label.Length))+"-"+BitConverter.ToString(hash,0,6).Replace("-","").ToLowerInvariant();
            }
        }
    }
    public override string ToString(){ return Label; }
    public string[] Files(){
        return Directory.EnumerateFiles(Folder,"*.png",SearchOption.TopDirectoryOnly)
            .Where(Locations.IsPng)
            .OrderBy(x=>Regex.Replace(Path.GetFileName(x),@"_\d+(?=\.)",m=>m.Value.Substring(1).PadLeft(6,'0'))).ToArray();
    }
}

static class Locations {
    public static readonly string Settings=Path.Combine(Paths.Home,"texture-location.txt");
    const string Data=@"EmoteLab_Data\StreamingAssets\Texture Cache";
    public static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    public static bool IsPng(string path){return Same(Path.GetExtension(path),".png") && Path.GetFileNameWithoutExtension(path).Length>0;}
    public static string Read(string path) {
        try {return File.Exists(path)?File.ReadAllText(path).Trim():"";}
        catch(Exception e){Paths.Log(e.Message);return "";}
    }
    public static string Normalize(string value) {
        if(String.IsNullOrWhiteSpace(value))throw new ArgumentException("请选择一个文件夹。");
        string p=Environment.ExpandEnvironmentVariables(value.Trim().Trim('"')).Replace('/','\\');
        if(!Path.IsPathRooted(p) || p.StartsWith(@"\\?\") || p.StartsWith(@"\\.\") ||
            (!p.StartsWith(@"\\") && (p.Length<3 || p[1]!=':' || p[2]!='\\')))
            throw new ArgumentException("请输入完整的文件夹路径。");
        p=Path.GetFullPath(p);
        if(p.Length>Path.GetPathRoot(p).Length)p=p.TrimEnd('\\');
        return p;
    }
    static bool HasPng(string dir) {
        return Directory.Exists(dir) && Directory.EnumerateFiles(dir,"*.png").Any(IsPng);
    }
    public static List<TextureFolder> Resolve(string input) {
        var root=Normalize(input);
        if(!Directory.Exists(root))throw new DirectoryNotFoundException("找不到目录，请检查路径或重新选择。");
        var list=new List<TextureFolder>();
        foreach(var part in new[]{Data,@"StreamingAssets\Texture Cache","Texture Cache"}){
            if(Directory.Exists(Path.Combine(root,part))) {root=Path.Combine(root,part);break;}
        }
        var custom=Path.Combine(root,"Custom Textures");
        if(Directory.Exists(custom)) {
            if(HasPng(custom))list.Add(new TextureFolder(custom));
            return list;
        }
        if(!Same(Path.GetFileName(root),"Texture Cache") && HasPng(root)) {
            list.Add(new TextureFolder(root));return list;
        }
        foreach(var folder in Directory.GetDirectories(root).OrderByDescending(Directory.GetLastWriteTimeUtc)){
            string full=Path.Combine(folder,"Custom Textures");
            try{ if(HasPng(full))list.Add(new TextureFolder(full)); }
            catch(UnauthorizedAccessException){} catch(IOException){}
        }
        if(list.Count==0 && HasPng(root))list.Add(new TextureFolder(root));
        return list;
    }

    public static string RunningExe(string name) {
        foreach(var process in Process.GetProcessesByName(name)){
            using(process) {
                try { if(!process.HasExited) return process.MainModule.FileName; }
                catch(Exception) { /* a process may exit between enumeration and lookup */ }
            }
        }
        return null;
    }
    static string RegistryPath(string key,string field) {
        try { return Registry.GetValue(key,field,null) as string; }
        catch(Exception){return null;}
    }
    static string Vdf(string path,string field) {
        var m=Regex.Match(Read(path),"\""+field+"\"\\s*\"([^\"]+)\"",RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace(@"\\",@"\") : "";
    }
    internal static IEnumerable<string> SteamLibraries(string steam) {
        yield return steam;
        var vdf=Read(Path.Combine(steam,@"steamapps\libraryfolders.vdf"));
        foreach(Match m in Regex.Matches(vdf,"\"(?:path|[0-9]+)\"\\s*\"([^\"]+)\"",RegexOptions.IgnoreCase)){
            var path=m.Groups[1].Value.Replace(@"\\",@"\");
            if(Path.IsPathRooted(path))yield return path;
        }
    }
    static IEnumerable<string> Candidates(){
        var running=RunningExe("EmoteLab");
        if(!String.IsNullOrEmpty(running))yield return Path.GetDirectoryName(running);
        foreach(var hive in new[]{@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\",@"HKEY_LOCAL_MACHINE\SOFTWARE\",@"HKEY_CURRENT_USER\SOFTWARE\"}){
            yield return RegistryPath(hive+@"Microsoft\Windows\CurrentVersion\Uninstall\Steam App 4301100","InstallLocation");
        }
        var steamRoots=new[]{
            RegistryPath(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath"),
            RegistryPath(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath"),
            RegistryPath(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam","InstallPath"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam")};
        foreach(var steam in steamRoots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)) {
            foreach(var library in SteamLibraries(steam).Distinct(StringComparer.OrdinalIgnoreCase)) {
                string apps=Path.Combine(library,"steamapps");
                string name=Vdf(Path.Combine(apps,"appmanifest_4301100.acf"),"installdir");
                if(String.IsNullOrWhiteSpace(name) || name.Contains("/") || name.Contains("\\") || name.Contains(":"))name="EmoteLab";
                yield return Path.Combine(apps,"common",name);
            }
        }
    }
    public static List<TextureFolder> Detect(out string source) {
        source="";
        foreach(var install in Candidates().Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)){
            try {
                string cache=Normalize(Path.Combine(install,Data));
                if(!Directory.Exists(cache))continue;
                var found=Resolve(cache);
                if(found.Count>0){source=cache;return found;}
            }catch(Exception e){Paths.Log(e.Message);}
        }
        return new List<TextureFolder>();
    }
    // An empty first line indicates automatic detection. Keep the chosen model separately.
    public static void Save(string root,string selected) {
        var lines=new[]{root??"",selected??""};
        File.WriteAllLines(Settings,lines,Encoding.UTF8);
    }
    public static void Load(out string root,out string selected) {
        root="";selected="";
        if(!File.Exists(Settings))return;
        var lines=File.ReadAllLines(Settings,Encoding.UTF8);
        if(lines.Length>0)root=lines[0];
        if(lines.Length>1)selected=lines[1];
    }
}
