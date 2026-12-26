using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;

namespace Lunarion
{
    public partial class Library
    {
        static void UpgradeSmoke(string directory, Action<bool,string> check)
        {
            const string neon = @"Web\NeonPulse.html";
            string root = Path.Combine(directory,"upgrade");
            string Install(string folder, bool app)
            {
                string dir = Path.Combine(root,folder);
                Directory.CreateDirectory(Path.Combine(dir,@"Samples\Web"));
                if (app)
                {
                    File.WriteAllText(Path.Combine(dir,"Lunarion.exe"),"");
                    File.WriteAllText(Path.Combine(dir,"Lunarion.Core.exe"),"");
                }
                string file = Path.Combine(dir,"Samples",neon);
                File.WriteAllText(file,"old");
                return file;
            }
            string a=Install("0.6.0",true), b=Install("0.7.0",true), personal=Install("personal",false);
            string target=Path.Combine(Catalog.Samples,neon);
            string video=Path.Combine(root,@"0.6.0\Samples\Forest.mp4");
            string currentVideo=Path.Combine(Catalog.Samples,"Forest.mp4");
            File.WriteAllText(video,"old");
            var data = new LibraryData {
                Edition=6,
                Items=new List<Entry> {
                    new Entry { FileName=a,Favorite=true }, new Entry { FileName=b },
                    new Entry { FileName=personal }, new Entry { FileName=neon,Bundled=true },
                    new Entry { FileName="Forest.mp4",Bundled=true }, new Entry { FileName=video,Alias="Лес" }
                },
                Shelves=new List<Shelf> {
                    new Shelf { Name="List",Playlist=true,Files=new List<string>{b,video,a,neon,personal} },
                    new Shelf { Name="Collection",Files=new List<string>{a,b} }
                }
            };
            using (var stream=File.Create(Path.Combine(root,"library.json")))
                new DataContractJsonSerializer(typeof(LibraryData)).WriteObject(stream,data);
            const string value="{\"barSmoothing\":73}";
            string source=WebSettings.Location(b), dest=WebSettings.Location(target);
            Directory.CreateDirectory(Path.GetDirectoryName(source));
            // WebView2 smoke may already have written the default settings.
            byte[] original=File.Exists(dest) ? File.ReadAllBytes(dest) : null;
            bool checkVideo=!File.Exists(Variant.Location(currentVideo,3));
            try
            {
                File.Delete(dest);
                File.WriteAllText(source,value);
                var variant=new Variant { Text="Forest" };
                variant.Save(video,3);
                var migrated=new Catalog(root,new[]{a,video});
                var item=migrated.Find(target);
                check(migrated.Items.Count==3 && item.Bundled && item.Favorite && item.Title=="Neon Pulse" &&
                    item==migrated.Add(a) && item==migrated.Find(b) && !migrated.Find(personal).Bundled,
                    "Upgrade merges three bundled copies and keeps personal namesakes");
                check(migrated.Shelves.First().Files.SequenceEqual(new[]{neon,"Forest.mp4",personal}) &&
                    migrated.Shelves.Last().Entries(migrated).Single()==item && migrated.Find(video).Title=="Лес",
                    "Upgrade keeps aliases, collection and playlist order");
                check(File.ReadAllText(dest)==value && (!checkVideo || Variant.Read(currentVideo,3)?.Text=="Forest"),
                    "Upgrade transfers saved web settings and MP4 variants");
                File.WriteAllText(dest,"{}");
                var again=new Catalog(root);
                check(again.Items.Count==3 && again.Find(target).Favorite && Directory.GetFiles(root,"*.bak").Length==1 &&
                    File.ReadAllText(a)=="old" && File.Exists(personal) && File.ReadAllText(dest)=="{}","Upgrade is idempotent and keeps originals");
            }
            finally
            {
                File.Delete(source);
                File.Delete(Variant.Location(video,3));
                if(original==null) File.Delete(dest);
                else File.WriteAllBytes(dest,original);
                if(checkVideo) File.Delete(Variant.Location(currentVideo,3));
            }
        }
    }
}
