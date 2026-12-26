using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Lunarion
{
    // Only the files shipped in Samples have an identity across portable installations.
    sealed class SampleUpgrade
    {
        static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
        readonly HashSet<string> roots = new HashSet<string>(Paths) { Catalog.Samples };
        readonly Dictionary<string,string> names = new Dictionary<string,string>(Paths);
        public SampleUpgrade(string previous, IEnumerable<string> paths)
        {
            if (!string.IsNullOrEmpty(previous) && previous.EndsWith(@"\Samples",StringComparison.OrdinalIgnoreCase)
                && Catalog.ValidPath(previous + @"\Moonlake.mp4")) roots.Add(previous);
            foreach (var path in paths.Where(Catalog.ValidPath))
            {
                int i = path.LastIndexOf(@"\Samples\", StringComparison.OrdinalIgnoreCase);
                if (i < 2 || !Catalog.Titles.ContainsKey(path.Substring(i+9))) continue;
                string folder = path.Substring(0,i+1);
                if (File.Exists(folder+"Lunarion.exe") && File.Exists(folder+"Lunarion.Core.exe"))
                    roots.Add(folder+"Samples");
            }
            foreach (string name in Catalog.Titles.Keys)
                if (File.Exists(Path.Combine(Catalog.Samples,name)))
                    foreach (string root in roots) names[Path.Combine(root,name)] = name;
        }

        public string Name(string path) => path != null && names.TryGetValue(path,out var name) ? name : null;
        public string Resolve(string path) => Name(path) is string name ? Path.Combine(Catalog.Samples,name) : path;

        public void TransferSettings()
        {
            foreach (var name in names.Values.Distinct())
            {
                var target = Path.Combine(Catalog.Samples,name);
                var paths = roots.Select(r=>Path.Combine(r,name));
                if (name.EndsWith(".html"))
                {
                    // Transfer just the saved values. Package.Load validates each against the new manifest.
                    var dest = WebSettings.Location(target);
                    if (File.Exists(dest)) continue;
                    var source = paths.Select(WebSettings.Location).Where(File.Exists)
                        .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                    if (source != null && new FileInfo(source).Length <= 65536 &&
                        (File.GetAttributes(source) & FileAttributes.ReparsePoint)==0)
                        File.Copy(source,dest);
                    continue;
                }
                for (int slot=0; slot<=3; ++slot)
                {
                    if (Variant.Read(target,slot)!=null) continue;
                    // Rebind a validated variant to the new media timestamp, including in-place upgrades.
                    var saved = paths.Where(p=>File.Exists(Variant.Location(p,slot)))
                        .OrderByDescending(p=>File.GetLastWriteTimeUtc(Variant.Location(p,slot)))
                        .Select(p=>Variant.Read(p,slot,updatedSample:true)).FirstOrDefault(v=>v!=null);
                    saved?.Save(target,slot);
                }
            }
        }
    }
}
