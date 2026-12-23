using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Lunarion
{
    sealed class Option
    {
        public string Type,Label,Group;
        public int Min,Max;
        public object Default;
        public bool Accepts(object value)
        {
            if(Type=="boolean") return value is bool;
            if(Type=="color") return value is string s && Regex.IsMatch(s,@"\A#[0-9a-fA-F]{6}\z");
            return Type=="slider" && value is int i && i>=Min && i<=Max;
        }
    }
    sealed class Package
    {
        public const string Origin="https://scene.lunarion.invalid/";
        public const string Page=Origin+"index.html";
        public readonly string Name,Author,FileName,SettingsPath;
        public readonly Dictionary<string,Option> Options=new Dictionary<string,Option>();
        public readonly Dictionary<string,object> Values=new Dictionary<string,object>();
        public readonly Dictionary<string,byte[]> Resources=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        public readonly bool Audio,Mouse,Designed;
        public readonly JavaScriptSerializer Json=new JavaScriptSerializer {MaxJsonLength=65536,RecursionLimit=8};
        static readonly Dictionary<string,string> Types=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            [".css"]="text/css",[".js"]="text/javascript",[".png"]="image/png",[".jpg"]="image/jpeg",
            [".jpeg"]="image/jpeg",[".webp"]="image/webp",[".woff2"]="font/woff2",[".gif"]="image/gif"
        };
        public static string Mime(string url)=>url==Page ? "text/html; charset=utf-8" : Types[Path.GetExtension(url)];
        internal static byte[] Read(string path,int max)
        {
            if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
                throw new InvalidDataException("Ссылки и папки недоступны в веб-обоях.");
            using(var file=File.OpenRead(path))
            {
                if(file.Length>max) throw new InvalidDataException("Превышен размер веб-обоев.");
                var bytes=new byte[(int)file.Length];
                int pos=0;
                while(pos<bytes.Length)
                {
                    int n=file.Read(bytes,pos,bytes.Length-pos);
                    if(n==0) throw new EndOfStreamException();
                    pos+=n;
                }
                return bytes;
            }
        }
        Dictionary<string,object> ReadJson(string path)
        {
            var data=Encoding.UTF8.GetString(Read(path,65536)).TrimStart('\uFEFF');
            return Json.DeserializeObject(data) as Dictionary<string,object> ?? throw new InvalidDataException("Ожидается объект JSON.");
        }
        static T Get<T>(Dictionary<string,object> obj,string key,T fallback)
        {
            if(!obj.TryGetValue(key,out object v)) return fallback;
            if(v is T value) return value;
            throw new InvalidDataException("Проверьте поле "+key);
        }
        public Package(string file,bool design=false)
        {
            var path=Path.GetFullPath(file);
            if(!Regex.IsMatch(path,@"^[A-Za-z]:\\[^:]+\.[Hh][Tt][Mm][Ll]?\z") ||
                new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
                throw new InvalidDataException("Выберите HTML на локальном диске.");
            FileName=path;
            var root=Path.GetDirectoryName(path);
            var config=Path.ChangeExtension(path,".json");
            var manifest=design ? Studio.Manifest(Json) :
                File.Exists(config) ? ReadJson(config) : new Dictionary<string,object>();
            Designed=manifest.TryGetValue("studio",out var version) && Equals(version,1);
            Name=Get(manifest,"name",Path.GetFileNameWithoutExtension(path));
            Author=Get(manifest,"author","");
            Audio=Get(manifest,"audio",false);
            Mouse=Get(manifest,"mouse",false);
            if(!string.Equals(Get(manifest,"entry",Path.GetFileName(path)),Path.GetFileName(path),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Поле entry должно совпадать с именем HTML.");
            var controls=Get(manifest,"properties",new Dictionary<string,object>());
            if(controls.Count>32) throw new InvalidDataException("Допускается до 32 свойств.");
            foreach(var pair in controls)
            {
                if(!Regex.IsMatch(pair.Key,@"\A[a-zA-Z][a-zA-Z0-9_]{0,39}\z") || pair.Key=="constructor" || pair.Key=="prototype" ||
                   !(pair.Value is Dictionary<string,object> meta)) throw new InvalidDataException("Проверьте имя свойства.");
                var opt=new Option {Group=Designed ? Get(meta,"group","") : "",Label=Get(meta,"label",pair.Key),Type=Get(meta,"type",""),
                    Min=Get(meta,"min",0),Max=Get(meta,"max",100),Default=Get<object>(meta,"value",null)};
                if(opt.Min>=opt.Max || opt.Min< -100000 || opt.Max>100000 || !opt.Accepts(opt.Default) || opt.Label.Length>80)
                    throw new InvalidDataException("Проверьте свойство "+pair.Key);
                Options.Add(pair.Key,opt);
            }
            var assets=Get(manifest,"files",Array.Empty<object>());
            if(assets.Length>64) throw new InvalidDataException("Допускается до 64 ресурсов.");
            int remaining=32*1024*1024;
            foreach(object item in assets)
            {
                // No URL is ever resolved against the filesystem at request time.
                if(!(item is string name) || !Regex.IsMatch(name,@"\A[A-Za-z0-9_-][A-Za-z0-9_.-]{0,119}\z") ||
                    !Types.ContainsKey(Path.GetExtension(name))) throw new InvalidDataException("Недопустимый ресурс веб-обоев.");
                var bytes=Read(Path.Combine(root,name),Math.Min(remaining,8*1024*1024));
                remaining-=bytes.Length;
                Resources.Add(Origin+name,bytes);
            }
            var html=design ? Studio.Html("") : Encoding.UTF8.GetString(Read(path,4*1024*1024)).TrimStart('\uFEFF');
            html=Regex.Replace(html,@"^\s*<!doctype\s+html\s*>","",RegexOptions.IgnoreCase);
            using(var input=new StreamReader(typeof(Package).Assembly.GetManifestResourceStream("bridge.js")))
                Resources.Add(Page,Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><script>"+input.ReadToEnd()+"</script>"+html));
            ulong hash=14695981039346656037UL;
            foreach(char c in path.ToUpperInvariant()) hash=unchecked((hash^c)*1099511628211UL);
            SettingsPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Lunarion","Web",hash.ToString("x16")+".json");
            if(design) Reset(); else Load();
        }
        public void Reset()
        {
            Values.Clear();
            foreach(var pair in Options) Values.Add(pair.Key,pair.Value.Default);
        }
        public void Load()
        {
            Reset();
            if(!File.Exists(SettingsPath)) return;
            try {
                foreach(var p in ReadJson(SettingsPath))
                    if(Options.TryGetValue(p.Key,out var opt) && opt.Accepts(p.Value)) Values[p.Key]=p.Value;
            } catch(Exception) {Reset();}
        }
        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            string temp=SettingsPath+"."+Guid.NewGuid().ToString("N");
            try {
                File.WriteAllText(temp,Json.Serialize(Values));
                if(File.Exists(SettingsPath)) File.Replace(temp,SettingsPath,null);
                else File.Move(temp,SettingsPath);
            } finally {if(File.Exists(temp)) File.Delete(temp);}
        }
    }
}
