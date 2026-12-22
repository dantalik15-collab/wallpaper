using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lunarion
{
    sealed class SceneLayer
    {
        public const int W = 512, H = 288;
        public static readonly string[] Names = { "Фон", "Дождь", "Снег", "Туман", "Звёзды", "Светлячки", "Вода" };
        public int Kind, Opacity = 80, Speed = 100, Density = 55, Angle;
        public int Exposed = 63;
        public string Label = "";
        public bool Visible = true;
        public SortedDictionary<int,int> Keys = new SortedDictionary<int,int>();
        public byte[] Mask = new byte[W*H];
        public string Name => Names[Kind];
        public static SceneLayer Make(int kind)
        {
            var fx = new SceneLayer { Kind = kind, Opacity = kind == 3 ? 48 : 80, Angle = kind == 1 ? -12 : 0 };
            fx.Fill(255);
            return fx;
        }
        public void Fill(byte value)
        {
            for (int i = 0; i < Mask.Length; ++i) Mask[i] = value;
        }
        public int ValueAt(int tick)
        {
            if (Keys.Count==0) return Opacity;
            if (Keys.TryGetValue(tick,out int exact)) return exact;
            var first=Keys.First();
            var last=Keys.Last();
            int a=last.Key-10000,b=first.Key+10000,lo=last.Value,hi=first.Value;
            foreach (var k in Keys)
            {
                if (k.Key>tick) { b=k.Key; hi=k.Value; break; }
                a=k.Key; lo=k.Value;
            }
            return (int)Math.Round(lo+(hi-lo)*(double)(tick-a)/(b-a));
        }
        public SceneLayer Copy()
        {
            var e = (SceneLayer)MemberwiseClone();
            e.Keys = new SortedDictionary<int,int>(Keys);
            e.Mask = (byte[])Mask.Clone();
            return e;
        }
        public void Dab(double x, double y, double radius, bool erase)
        {
            for (int j = Math.Max(0,(int)(y-radius)); j < Math.Min(H,y+radius); ++j)
            for (int i = Math.Max(0,(int)(x-radius)); i < Math.Min(W,x+radius); ++i)
            {
                double r = Math.Sqrt((i-x)*(i-x)+(j-y)*(j-y))/radius;
                int a = (int)(Math.Max(0,Math.Min(1,(1-r)*4))*255);
                int index = j*W+i;
                Mask[index] = (byte)(erase ? Math.Min(Mask[index],255-a) : Math.Max(Mask[index],a));
            }
        }
    }

    // LUNAR002 is a self-contained little-endian file. Never dereference paths from a project.
    sealed class Project
    {
        public const int Limit = 8;
        public int Width, Height, Fps = 30, Duration = 30, Parallax = 18;
        public bool Neon;
        public int Global = 65535;
        public byte[] Photo;
        public List<SceneLayer> Layers = new List<SceneLayer>();
        public Project Copy()
        {
            var p = (Project)MemberwiseClone(); // The photo is immutable.
            p.Layers = Layers.Select(l => l.Copy()).ToList();
            return p;
        }
        public static Project FromImage(BitmapSource src)
        {
            int n = Math.Min(240, Math.Min(src.PixelWidth/16,src.PixelHeight/9));
            if (n < 1) throw new InvalidDataException("Слишком маленькое изображение.");
            int w = n*16, h = n*9;
            var crop = new CroppedBitmap(src,new System.Windows.Int32Rect((src.PixelWidth-w)/2,(src.PixelHeight-h)/2,w,h));
            var image = new FormatConvertedBitmap(crop,PixelFormats.Bgr32,null,0);
            var project = new Project { Width = w, Height = h, Photo = new byte[w*h*4] };
            image.CopyPixels(project.Photo,w*4,0);
            return project;
        }
        public BitmapSource Thumbnail()
        {
            var src = BitmapSource.Create(Width,Height,96,96,PixelFormats.Bgr32,null,Photo,Width*4);
            double scale = Math.Min(1,512.0/Width);
            var small = new TransformedBitmap(src,new ScaleTransform(scale,scale));
            var copy = new WriteableBitmap(small);
            copy.Freeze();
            return copy;
        }
        public static Project Read(string path)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                int ReadInt(int min,int max)
                {
                    int v = r.ReadInt32();
                    if (v < min || v > max) throw new InvalidDataException("Повреждены настройки сцены.");
                    return v;
                }
                byte[] ReadBlock(int length)
                {
                    var bytes = r.ReadBytes(length);
                    if (bytes.Length != length) throw new EndOfStreamException();
                    return bytes;
                }
                string magic=Encoding.ASCII.GetString(ReadBlock(8));
                if (r.BaseStream.Length > 36*1024*1024 || (magic!="LUNAR001" && magic!="LUNAR002"))
                    throw new InvalidDataException("Неизвестная версия проекта.");
                int w = ReadInt(16,3840), h = ReadInt(9,2160);
                if (w*9 != h*16) throw new InvalidDataException();
                var p = new Project { Width = w, Height = h, Photo = ReadBlock(w*h*4), Fps = r.ReadInt32(),
                    Duration = ReadInt(5,120), Parallax = ReadInt(0,100) };
                if (p.Fps != 24 && p.Fps != 30 && p.Fps != 60) throw new InvalidDataException();
                int count = ReadInt(0,Limit);
                for (int i=0; i<count; ++i)
                {
                    var l = new SceneLayer { Kind = ReadInt(1,6), Visible = ReadInt(0,1)==1, Opacity = ReadInt(0,100),
                        Speed = ReadInt(10,300), Density = ReadInt(1,100), Angle = ReadInt(-90,90) };
                    int keys = ReadInt(0,100), prev = -1;
                    for (int k=0; k<keys; ++k)
                    {
                        prev = ReadInt(prev+1,9999);
                        l.Keys.Add(prev,ReadInt(0,100));
                    }
                    p.Layers.Add(l);
                }
                foreach (var l in p.Layers) l.Mask = ReadBlock(SceneLayer.W*SceneLayer.H);
                if (magic=="LUNAR002")
                {
                    if (r.ReadInt32()!=0x3250554c) throw new InvalidDataException();
                    p.Neon=ReadInt(0,1)==1;
                    p.Global=ReadInt(0,65535);
                    foreach (var l in p.Layers)
                    {
                        l.Exposed=ReadInt(0,63);
                        l.Label=Encoding.Unicode.GetString(ReadBlock(ReadInt(0,48)*2));
                    }
                }
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException();
                return p;
            }
        }
        public byte[] Config()
        {
            using (var stream = new MemoryStream(16+Layers.Count*(SceneLayer.W*SceneLayer.H+828)))
            using (var b = new BinaryWriter(stream))
            {
                b.Write(Fps); b.Write(Duration); b.Write(Parallax); b.Write(Layers.Count);
                foreach (var l in Layers)
                {
                    b.Write(l.Kind); b.Write(l.Visible ? 1 : 0); b.Write(l.Opacity);
                    b.Write(l.Speed); b.Write(l.Density); b.Write(l.Angle); b.Write(l.Keys.Count);
                    foreach (var k in l.Keys) { b.Write(k.Key); b.Write(k.Value); }
                }
                foreach (var l in Layers) b.Write(l.Mask);
                b.Write(0x3250554c); b.Write(Neon ? 1 : 0); b.Write(Global);
                foreach (var l in Layers)
                {
                    b.Write(l.Exposed);
                    b.Write(l.Label.Length);
                    b.Write(Encoding.Unicode.GetBytes(l.Label));
                }
                return stream.ToArray();
            }
        }
        public void Save(string path)
        {
            string tmp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using (var b = new BinaryWriter(new FileStream(tmp,FileMode.CreateNew,FileAccess.Write)))
                {
                    b.Write(Encoding.ASCII.GetBytes("LUNAR002"));
                    b.Write(Width); b.Write(Height); b.Write(Photo); b.Write(Config());
                }
                if (File.Exists(path)) File.Replace(tmp,path,null);
                else File.Move(tmp,path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
