using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Lunarion
{
    // Keep field order in sync with src/look.h. Minus one means inherit from the author.
    enum Field { Brightness, Contrast, Saturation, Warmth, Hue, Blur, Zoom, PanX, PanY, Rate,
        Rain, Snow, Fog, Cursor, Clock, Date, Meter, Depth, SunTop, SunBottom, Horizon,
        Peaks, GridNear, GridFar, Mountain, Glow, Stars, Bands, TextColor, Position, Filter, Size }

    sealed class Variant
    {
        public int[] Values={0,100,100,0,0,0,100,0,0,100,0,0,0,0,0,0,0,-1,
            0xfff77c,0xff337b,0x00b3ff,0x56abff,0xf42cae,0x8664ff,100,75,1,1,0xffffff,0,0,100};
        public int this[Field key] { get=>Values[(int)key]; set=>Values[(int)key]=value; }
        public int[][] Layers=Enumerable.Range(0,8).Select(i=>new[]{-1,100,-1,-1,180,-1}).ToArray();
        public string Text="";
        public byte[] Badge=Array.Empty<byte>(), Mask=Array.Empty<byte>();
        public int Width,Height;
        public int Sensitivity=100, Bass=125, DecayMs=85;
        public byte[] Encode()
        {
            using (var stream = new MemoryStream())
            using (var b = new BinaryWriter(stream))
            {
                b.Write(0x31564e4c);
                foreach (int v in Values) b.Write(v);
                foreach (var l in Layers) foreach (int v in l) b.Write(v);
                b.Write(Text.Length); b.Write(Encoding.Unicode.GetBytes(Text));
                b.Write(Width); b.Write(Height); b.Write(Badge);
                b.Write(Mask.Length==0 ? 0 : 1); b.Write(Mask);
                if(this[Field.Meter]!=0 && (Sensitivity!=100 || Bass!=125 || DecayMs!=85))
                {
                    b.Write(0x31445541); // AUD1. Keep unmodified 0.5.0 variants byte-compatible.
                    b.Write(Sensitivity); b.Write(Bass); b.Write(DecayMs);
                }
                return stream.ToArray();
            }
        }
        public static Variant Decode(byte[] bytes)
        {
            var v=new Variant();
            using (var r=new BinaryReader(new MemoryStream(bytes)))
            {
                int Read(int min,int max)
                {
                    int n=r.ReadInt32();
                    if(n<min || n>max) throw new InvalidDataException();
                    return n;
                }
                if (r.ReadInt32()!=0x31564e4c) throw new InvalidDataException();
                int[] lo={-100,0,0,-100,-180,0,100,-100,-100,25,0,0,0,0,0,0,0,-1,0,0,0,0,0,0,0,0,0,0,0,0,0,40};
                const int rgb=0xffffff;
                int[] hi={100,200,200,100,180,100,250,100,100,250,100,100,100,1,1,1,1,100,rgb,rgb,rgb,rgb,rgb,rgb,200,100,1,1,rgb,3,4,200};
                for (int i=0;i<v.Values.Length;i++) v.Values[i]=Read(lo[i],hi[i]);
                foreach(var l in v.Layers)
                {
                    l[0]=Read(-1,1); l[1]=Read(0,200); l[2]=Read(-1,300);
                    l[3]=Read(-1,100); l[4]=Read(-90,180); l[5]=Read(-1,rgb);
                }
                v.Text=Encoding.Unicode.GetString(r.ReadBytes(Read(0,80)*2));
                v.Width=Read(0,384); v.Height=Read(0,384);
                if ((v.Width==0)!=(v.Height==0)) throw new InvalidDataException();
                v.Badge=r.ReadBytes(v.Width*v.Height*4);
                int size=Read(0,1)*512*288;
                v.Mask=r.ReadBytes(size);
                if(v.Mask.Length!=size) throw new InvalidDataException();
                if(r.BaseStream.Position!=bytes.Length)
                {
                    if(r.ReadInt32()!=0x31445541) throw new InvalidDataException();
                    v.Sensitivity=Read(25,300); v.Bass=Read(0,250); v.DecayMs=Read(35,300);
                    if(r.BaseStream.Position!=bytes.Length) throw new InvalidDataException();
                }
            }
            return v;
        }
        public static string Location(string path,int slot=0)
        {
            ulong hash=14695981039346656037UL;
            foreach (char c in path) hash=unchecked((hash^c)*1099511628211UL);
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Lunarion","Variants",hash.ToString("x16")+(slot==0?"":"-"+slot)+".bin");
        }
        public static Variant Read(string path,int slot=0,bool updatedSample=false)
        {
            string location=Location(path,slot);
            if(!File.Exists(location)) return null;
            try
            {
                using(var r=new BinaryReader(File.OpenRead(location)))
                {
                    if(r.BaseStream.Length>1048576 || r.ReadInt32()!=path.Length ||
                        Encoding.Unicode.GetString(r.ReadBytes(path.Length*2))!=path) return null;
                    long stamp=r.ReadInt64();
                    if(!updatedSample && stamp!=File.GetLastWriteTimeUtc(path).ToFileTimeUtc()) return null;
                    return Decode(r.ReadBytes((int)(r.BaseStream.Length-r.BaseStream.Position)));
                }
            }
            catch (Exception e) when(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) {return null;}
        }
        public void Save(string path,int slot=0)
        {
            var bytes=Encode();
            string dest=Location(path,slot);
            if(slot==0 && bytes.SequenceEqual(new Variant().Encode())) {if(File.Exists(dest)) File.Delete(dest); return;}
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            string tmp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var b=new BinaryWriter(File.Open(tmp,FileMode.CreateNew)))
                {
                    b.Write(path.Length); b.Write(Encoding.Unicode.GetBytes(path));
                    b.Write(File.GetLastWriteTimeUtc(path).ToFileTimeUtc()); b.Write(bytes);
                }
                if(File.Exists(dest)) File.Replace(tmp,dest,null);
                else File.Move(tmp,dest);
            }
            finally {if(File.Exists(tmp)) File.Delete(tmp);}
        }
    }
}
