using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Lunarion
{
    public partial class Library
    {
        readonly DispatcherTimer idleTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        int editors;
        const string RestoreKey = @"Software\Lunarion\LibraryView";

        void ChangeIdle(object sender, RoutedEventArgs e)
        {
            if (smoke) return;
            try { Registry.SetValue(PreferencesKey,"UnloadLibrary",Idle.IsChecked==true ? 1 : 0); }
            catch (Exception ex) { Notify(ex.Message); }
        }
        void IdleTick(object sender,EventArgs args)
        {
            if (WindowState!=WindowState.Minimized || Idle.IsChecked!=true || closed) { idleTimer.Stop(); return; }
            if (editors>0 || meterTimer.IsEnabled || !Core.State().HasFlag(Status.Connected)) return;
            try
            {
                SaveView();
                Close();
            }
            catch (Exception) { idleTimer.Stop(); } // Keep the library reachable on failure.
        }
        void SaveView()
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RestoreKey))
            {
                key.SetValue("Section",section);
                key.SetValue("Shelf",currentShelf?.Name ?? "");
                key.SetValue("Type",kind ?? "");
                key.SetValue("File",selected?.FullPath ?? "");
                key.SetValue("Search",Search.Text);
                key.SetValue("Sort",alphabetical ? 1 : 0);
                key.SetValue("Properties",drawer ? 1 : 0);
            }
        }
        void RestoreView()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RestoreKey))
                {
                    if (key==null) return;
                    string Get(string id) => key.GetValue(id) as string ?? "";
                    string page = Get("Section");
                    if (!new[]{"All","Favorites","Mine","BuiltIn","Collections","Playlists","History","Settings"}.Contains(page)) return;
                    currentShelf=catalog.Shelves.FirstOrDefault(x => x.Name==Get("Shelf") && x.Playlist==(page=="Playlists"));
                    drawer=(key.GetValue("Properties") as int?)==1;
                    alphabetical=(key.GetValue("Sort") as int?)==1;
                    SortText.Text=alphabetical ? "По названию" : "По умолчанию";
                    Sort.ToolTip=SortText.Text;
                    Sort.Background=alphabetical ? Selection : (System.Windows.Media.Brush)FindResource("Panel");
                    var pick=catalog.Find(Get("File"));
                    OpenSection(page);
                    if (page!="Settings")
                    {
                        kind=Get("Type").Length==0 ? null : Get("Type");
                        Search.Text=Get("Search");
                        selected=pick;
                        ApplyFilterStyle(); Rebuild();
                        cards.FirstOrDefault(x=>x.Item==selected)?.BringIntoView();
                    }
                }
                Registry.CurrentUser.DeleteSubKey(RestoreKey,false);
            }
            catch (Exception) { OpenSection("All"); }
        }
    }
}
