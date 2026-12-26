using System;
using System.IO;

namespace Lunarion
{
    static class WebSettings
    {
        public static string Location(string path)
        {
            ulong hash=14695981039346656037UL;
            foreach(char c in path.ToUpperInvariant()) hash=unchecked((hash^c)*1099511628211UL);
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Lunarion","Web",hash.ToString("x16")+".json");
        }
    }
}
