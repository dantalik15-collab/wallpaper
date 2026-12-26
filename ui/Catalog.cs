using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lunarion
{
    [DataContract]
    sealed class Entry : INotifyPropertyChanged
    {
        [DataMember] public string FileName { get; set; }
        [DataMember] public bool Favorite { get; set; }
        [DataMember] public bool Bundled { get; set; }
        public string FullPath => Bundled ? Path.Combine(Catalog.Samples, FileName) : FileName;
        [DataMember(EmitDefaultValue = false)] public string Alias { get; set; }
        public string Title => !string.IsNullOrWhiteSpace(Alias) ? Alias : Bundled && Catalog.Titles.TryGetValue(FileName, out var name)
            ? name : Path.GetFileNameWithoutExtension(FileName);
        public string Origin => Bundled ? "Коллекция Lunarion" : "Мои обои";
        public string Format => Path.GetExtension(FileName).TrimStart('.').ToUpperInvariant();
        public bool IsWeb => Format=="HTML" || Format=="HTM";
        public bool IsScene => Format == "LUNAR";
        public bool IsGif => Format == "GIF";
        public bool IsStill => Format == "PNG" || Format == "JPG" || Format == "JPEG" || Format == "WEBP";
        public string Kind => IsWeb ? "HTML" : IsScene ? "Сцена" : IsStill ? "Изображение" : IsGif ? "GIF" : "Видео";
        public BitmapSource Cover { get; private set; }
        public string Resolution { get; private set; } = "—";
        public string Rate { get; private set; } = "—";
        public string Duration { get; private set; } = "—";
        public string Size { get; private set; } = "—";
        public string Issue { get; private set; }
        public bool Loaded { get; private set; }
        public event PropertyChangedEventHandler PropertyChanged;
        public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

        [StructLayout(LayoutKind.Sequential)]
        struct VideoInfo
        {
            public int Width, Height, ThumbWidth, ThumbHeight;
            public double Fps, Seconds;
        }

        [DllImport("Lunarion.Media.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        static extern int ReadCover(string path, out VideoInfo info, [Out] byte[] pixels, int limit);

        internal static BitmapSource SampleFrame()
        {
            const int limit = 1024;
            var bytes = new byte[limit*limit*4];
            Marshal.ThrowExceptionForHR(ReadCover(Path.Combine(Catalog.Samples,"Moonlake.mp4"),out var info,bytes,limit));
            var photo = BitmapSource.Create(info.ThumbWidth,info.ThumbHeight,96,96,PixelFormats.Bgr32,null,bytes,info.ThumbWidth*4);
            photo.Freeze();
            return photo;
        }

        // Called from one worker at a time. Only frozen bitmaps cross to the UI.
        public Action Decode()
        {
            const int limit = 512;

            try
            {
                var length = new FileInfo(FullPath).Length;
                if(IsWeb)
                {
                    // Do not run imported JavaScript to populate the library.
                    string poster=Path.ChangeExtension(FullPath,".png");
                    BitmapSource coverImage=null;
                    if(File.Exists(poster))
                    {
                        try {coverImage=LoadStill(poster,limit,out _,out _);}
                        catch { /* A cover is optional. */ }
                    }
                    return ()=>{
                        Loaded=true; Cover=coverImage; Issue=null;
                        Resolution="Адаптивное"; Rate="Задаёт страница"; Duration="WebView2";
                        Size=$"{length/1024.0:0.0} КиБ";
                        Changed();
                    };
                }
                var variant=Variant.Read(FullPath);
                BitmapSource StyledCover(BitmapSource fallback)
                {
                    try
                    {
                        using(var view=new SceneView(FullPath,384,variant))
                        {
                            var result=view.Image.Clone();
                            result.Freeze();
                            return result;
                        }
                    }
                    catch when(fallback!=null) {return fallback;}
                }
                if (IsScene)
                {
                    var project = Project.Read(FullPath);
                    var src=project.Neon ? StyledCover(null) : project.Thumbnail();
                    if(!project.Neon && variant!=null) src=StyledCover(src);
                    string dimensions = project.Neon ? "Процедурная сцена" : $"{project.Width} × {project.Height}";
                    string rate = $"{project.Fps} кадр/с";
                    string duration = TimeSpan.FromSeconds(project.Duration).ToString(@"mm\:ss");
                    return () =>
                    {
                        Loaded = true;
                        Cover = src;
                        Issue = null;
                        Resolution = dimensions;
                        Rate = rate;
                        Duration = duration;
                        Size = length<104858 ? $"{length / 1024.0:0.0} КиБ" : $"{length / 1048576.0:0.0} МиБ";
                        Changed();
                    };
                }
                if (IsStill || IsGif)
                {
                    var src = LoadStill(FullPath, limit, out int width, out int height);
                    if(variant!=null) src=StyledCover(src);
                    return () =>
                    {
                        Loaded = true;
                        Cover = src;
                        Issue = null;
                        Resolution = $"{width} × {height}";
                        Size = length<104858 ? $"{length / 1024.0:0.0} КиБ" : $"{length / 1048576.0:0.0} МиБ";
                        Changed();
                    };
                }
                var bytes = new byte[limit * limit * 4];
                int result = ReadCover(FullPath, out var info, bytes, limit);
                BitmapSource cover = null;
                if (result >= 0)
                {
                    cover = BitmapSource.Create(info.ThumbWidth, info.ThumbHeight, 96, 96,
                        PixelFormats.Bgr32, null, bytes, info.ThumbWidth * 4);
                    cover.Freeze();
                }
                if(variant!=null) cover=StyledCover(cover);
                return () =>
                {
                    Loaded = true;
                    Cover = cover;
                    Issue = cover == null ? "Миниатюра недоступна" : null;
                    if (info.Width > 0) Resolution = $"{info.Width} × {info.Height}";
                    if (info.Fps > 0) Rate = $"{info.Fps:0.##} кадр/с";
                    if (info.Seconds > 0 && info.Seconds < 8640000)
                    {
                        var span = TimeSpan.FromSeconds(info.Seconds);
                        Duration = $"{(int)span.TotalMinutes:00}:{span.Seconds:00}";
                    }
                    Size = length<104858 ? $"{length / 1024.0:0.0} КиБ" : $"{length / 1048576.0:0.0} МиБ";
                    Changed();
                };
            }
            catch (Exception e)
            {
                var issue = IsScene ? "Проверьте файл сцены" : e is IOException || e is UnauthorizedAccessException
                    ? "Файл недоступен" : IsStill || IsGif ? "Нет декодера изображения" : "Проверьте Lunarion.Media.dll";
                return () => { Loaded = true; Issue = issue; Changed(); };
            }
        }

        public static BitmapSource LoadStill(string path, int limit, out int width, out int height)
        {
            using (var file = File.OpenRead(path))
            {
                var frame = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                width = frame.PixelWidth;
                height = frame.PixelHeight;
                if (width <= 0 || height <= 0 || (long)width * height > 64000000)
                    throw new InvalidDataException();
                file.Position = 0;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = file;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                if (limit > 0 && Math.Max(width, height) > limit)
                {
                    if (width > height) bitmap.DecodePixelWidth = limit;
                    else bitmap.DecodePixelHeight = limit;
                }
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }

        public void ForgetCover() { Cover = null; Loaded = false; Changed(); }
    }

    [DataContract]
    sealed class Shelf
    {
        [DataMember] public string Name { get; set; }
        [DataMember] public bool Playlist { get; set; }
        [DataMember] public int Seconds = 60;
        [DataMember] public List<string> Files = new List<string>();
        public IEnumerable<Entry> Entries(Catalog catalog)
        {
            foreach (var file in Files)
            {
                var item = catalog.Items.FirstOrDefault(e => string.Equals(e.FileName, file, StringComparison.OrdinalIgnoreCase));
                if (item != null) yield return item;
            }
        }
    }
    [DataContract]
    sealed class LibraryData
    {
        [DataMember] public List<Entry> Items;
        [DataMember] public List<Shelf> Shelves;
        [DataMember] public int Edition;
        [DataMember] public string SamplesRoot;
    }
    sealed class Catalog
    {
        public static readonly string Samples = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Samples");
        public static readonly Dictionary<string, string> Titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Moonlake.mp4"] = "Лунное озеро", ["Sunset.mp4"] = "Закат",
            ["Tokyo.mp4"] = "Токио", ["Depths.mp4"] = "Глубина", ["Forest.mp4"] = "Тихий лес",
            ["Mars.mp4"] = "Марс", ["Lighthouse.mp4"] = "Маяк", ["Aurora.mp4"] = "Полярная ночь",
            ["Temple.mp4"] = "Осенний храм", ["Neon.lunar"]="Неоновый перевал",
            [@"Web\CosmicRift.html"]="Cosmic Rift", [@"Web\NeonPulse.html"]="Neon Pulse",
            [@"Web\MidnightRoom.html"]="Midnight Room"
        };
        readonly string file;
        readonly DataContractJsonSerializer json = new DataContractJsonSerializer(typeof(LibraryData));
        public readonly List<Shelf> Shelves = new List<Shelf>();
        public readonly List<Entry> Items = new List<Entry>();
        public bool Recovered { get; private set; }

        readonly SampleUpgrade upgrade;
        const int edition = 7;

        public Catalog(string directory, IEnumerable<string> recent = null)
        {
            Directory.CreateDirectory(directory);
            file = Path.Combine(directory, "library.json");
            LibraryData data = null;
            if (File.Exists(file))
            {
                try
                {
                    using (var stream = File.OpenRead(file))
                    {
                        var legacy = stream.ReadByte() == '[';
                        stream.Position = 0;
                        data = legacy
                            ? new LibraryData { Items = (List<Entry>)new DataContractJsonSerializer(typeof(List<Entry>)).ReadObject(stream) }
                            : (LibraryData)json.ReadObject(stream);
                        if (data?.Items == null) throw new SerializationException();
                    }
                }
                catch (Exception e) when (!(e is IOException || e is UnauthorizedAccessException))
                {
                    File.Move(file, file + "." + DateTime.UtcNow.Ticks + ".bak");
                    Recovered = true;
                    data = null;
                }
            }
            var entries = data?.Items ?? new List<Entry>();
            upgrade = new SampleUpgrade(data?.SamplesRoot,entries.Select(e=>e?.FileName).Concat(recent ?? Array.Empty<string>()));
            bool changed = data?.Edition != edition || data.SamplesRoot != Samples;
            if (data == null)
            {
                foreach (var name in Titles.Keys)
                    if (File.Exists(Path.Combine(Samples,name))) Items.Add(new Entry {FileName=name,Bundled=true});
            }
            else
            {
                foreach (var entry in entries)
                {
                    if (entry?.FileName == null || (entry.Bundled && !Titles.ContainsKey(entry.FileName))) continue;
                    if (!ValidPath(entry.FullPath)) continue;
                    bool original = entry.Bundled;
                    if (!original && upgrade.Name(entry.FileName) is string name)
                    {
                        entry.FileName = name;
                        entry.Bundled = true;
                        changed = true;
                    }
                    var existing = Find(entry.FullPath);
                    if (existing == null) Items.Add(entry);
                    else
                    {
                        existing.Favorite |= entry.Favorite;
                        if (!string.IsNullOrWhiteSpace(entry.Alias) && (original || string.IsNullOrWhiteSpace(existing.Alias)))
                            existing.Alias = entry.Alias;
                    }
                }
                if (data.Shelves != null)
                    foreach (var shelf in data.Shelves.Where(s=>s?.Files!=null && !string.IsNullOrWhiteSpace(s.Name)))
                    {
                        var files = shelf.Files.Select(f=>upgrade.Name(f) ?? f).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        changed |= !files.SequenceEqual(shelf.Files);
                        shelf.Files = files;
                        Shelves.Add(shelf);
                    }
                if (data.Edition<5) Add(Path.Combine(Samples,"Neon.lunar"));
                if (data.Edition<6)
                    foreach(var name in Titles.Keys.Where(n=>n.EndsWith(".html"))) Add(Path.Combine(Samples,name));
            }
            if (changed)
            {
                upgrade.TransferSettings();
                Save(backup:true);
            }
        }

        public const string Extensions = "*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.webm;*.mkv;*.jpg;*.jpeg;*.png;*.webp;*.gif;*.lunar;*.html;*.htm";
        static readonly HashSet<string> Supported = new HashSet<string>(Extensions.Split(';').Select(x => x.Substring(1)),
                                                                      StringComparer.OrdinalIgnoreCase);
        public static bool ValidPath(string path) => !string.IsNullOrWhiteSpace(path) && path.Length > 3 &&
            path[1] == ':' && path[2] == '\\' && path.IndexOfAny(Path.GetInvalidPathChars()) == -1 &&
            Supported.Contains(Path.GetExtension(path));

        public string Resolve(string path) => upgrade.Resolve(path);
        public Entry Find(string path)
        {
            path = Resolve(path);
            return Items.FirstOrDefault(e => string.Equals(e.FullPath, path, StringComparison.OrdinalIgnoreCase));
        }

        public Entry Add(string path)
        {
            path = Resolve(path);
            if (!ValidPath(path) || !File.Exists(path)) return null;
            path = Path.GetFullPath(path);
            var existing = Find(path);
            if (existing != null) return existing;
            var sample=Titles.Keys.FirstOrDefault(name=>string.Equals(Path.Combine(Samples,name),path,StringComparison.OrdinalIgnoreCase));
            var item = new Entry { FileName = sample ?? path, Bundled = sample!=null };
            Items.Insert(0, item);
            return item;
        }

        public void Save(bool backup=false)
        {
            var temp = file + ".tmp";
            using (var stream = File.Create(temp)) json.WriteObject(stream, new LibraryData { Edition=edition, SamplesRoot=Samples, Items = Items, Shelves = Shelves });
            if (File.Exists(file)) File.Replace(temp, file, backup ? file+"."+DateTime.UtcNow.Ticks+".bak" : null);
            else File.Move(temp, file);
        }
    }
}
