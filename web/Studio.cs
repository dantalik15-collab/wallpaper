using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace Lunarion
{
    // Projects are normal HTML packages. Only the embedded template is run
    // while authoring. Imported values must match the built-in schema.
    sealed class Studio
    {
        static string Text(string name)
        {
            using(var input=new StreamReader(typeof(Studio).Assembly.GetManifestResourceStream(name)))
                return input.ReadToEnd();
        }
        internal static Dictionary<string,object> Manifest(JavaScriptSerializer json) =>
            json.Deserialize<Dictionary<string,object>>(Text("Studio.json"));
        internal static string Html(string background) => Text("Studio.html").Replace("__PHOTO__",background);
        public readonly Package Scene;
        public string Title {get; private set;}="Северное сияние";
        public string Picture {get; private set;}="";
        public bool Editing {get;}
        byte[] image;

        public Studio(string file)
        {
            var root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Scene=new Package(Path.Combine(root,"Lunarion","Studio.html"),true);
            if(file==null) return;
            var old=new Package(file);
            if(!old.Designed) throw new InvalidDataException("Выберите проект HTML-конструктора.");
            Editing=true;
            Title=Path.GetFileNameWithoutExtension(file);
            foreach(var pair in Scene.Options)
                if(old.Values.TryGetValue(pair.Key,out var value) && pair.Value.Accepts(value))
                    Scene.Values[pair.Key]=value;
            foreach(var asset in old.Resources)
            {
                if(asset.Key==Package.Page) continue;
                if(image!=null) throw new InvalidDataException("В проекте предусмотрен один фон.");
                SetPicture(asset.Value,Path.GetExtension(asset.Key));
            }
        }

        public void Import(string path)
        {
            SetPicture(Package.Read(path,8*1024*1024),Path.GetExtension(path).ToLowerInvariant());
            Scene.Values["moon"]=Scene.Values["mountains"]=Scene.Values["lights"]=false;
        }
        void SetPicture(byte[] data,string ext)
        {
            if(data!=null)
            {
                if(ext!=".png" && ext!=".jpg" && ext!=".jpeg") throw new InvalidDataException("Поддерживаются JPG и PNG.");
                using(var stream=new MemoryStream(data,false))
                {
                    var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
                    if(!(decoder is JpegBitmapDecoder || decoder is PngBitmapDecoder))
                        throw new InvalidDataException("Проверьте формат изображения.");
                    var frame=decoder.Frames[0];
                    if((long)frame.PixelWidth*frame.PixelHeight>32000000)
                        throw new InvalidDataException("Изображение больше 32 мегапикселей.");
                }
            }
            if(image!=null) Scene.Resources.Remove(Package.Origin+Picture);
            image=data;
            Picture=data==null ? "" : "bg-"+Guid.NewGuid().ToString("N")+ext;
            if(data!=null) Scene.Resources.Add(Package.Origin+Picture,data);
            Scene.Values["photo"]=Picture;
        }
        public void RemovePicture()=>SetPicture(null,"");
        public void Preset(int index)
        {
            Scene.Reset();RemovePicture();
            var v=Scene.Values;
            if(index==1)
            {
                Title="Орбита";
                v["sky"]="#070921";v["horizon"]="#41194C";
                v["moon"]=v["mountains"]=v["lights"]=false;
                v["enableMusic"]=true;v["clockSize"]=65;v["clockY"]=v["spectrumY"]=50;
            }
            else if(index==2)
            {
                Title="После заката";
                v["sky"]="#1F1239";v["horizon"]="#F58877";v["lights"]=false;
                v["clockX"]=30;v["clockY"]=32;v["enableMusic"]=true;v["circle"]=false;
                v["spectrumY"]=80;v["warm"]="#FFAE8C";
            }
            else Title="Северное сияние";
        }

        // Export to a fresh set of sibling files. Never overwrite another
        // wallpaper, a cover with the same basename or a user-supplied photo.
        public string Export(string file,byte[] poster)
        {
            string path=Path.GetFullPath(file);
            if(!string.Equals(Path.GetExtension(path),".html",StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
                throw new IOException("Сохраните .html на внутреннем диске.");
            var config=Manifest(Scene.Json);
            config["entry"]=Path.GetFileName(path);
            config["name"]=Path.GetFileNameWithoutExtension(path);
            var fields=(Dictionary<string,object>)config["properties"];
            foreach(var pair in fields)
                ((Dictionary<string,object>)pair.Value)["value"]=Scene.Values[pair.Key];
            var created=new List<string>();
            void Write(string name,byte[] data)
            {
                if(File.Exists(name)) throw new IOException("Файл "+Path.GetFileName(name)+" уже существует. Выберите другое имя.");
                using(var stream=new FileStream(name,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created.Add(name);
                    stream.Write(data,0,data.Length);
                }
            }
            try
            {
                var asset="";
                if(image!=null)
                {
                    asset="bg-"+Guid.NewGuid().ToString("N")+Path.GetExtension(Picture);
                    config["files"]=new[]{asset};
                    Write(Path.Combine(Path.GetDirectoryName(path),asset),image);
                }
                Write(Path.ChangeExtension(path,".json"),Encoding.UTF8.GetBytes(Scene.Json.Serialize(config)));
                Write(Path.ChangeExtension(path,".png"),poster);
                Write(path,Encoding.UTF8.GetBytes(Html(asset)));
                return path;
            }
            catch
            {
                foreach(var name in created) {try {File.Delete(name);} catch(IOException) {}}
                throw;
            }
        }
    }
}
