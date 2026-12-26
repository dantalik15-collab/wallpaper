using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Lunarion
{
    public partial class Library
    {
        internal async Task Smoke(string directory)
        {
            try
            {
                void Check(bool result, string label)
                {
                    if (!result) throw new InvalidOperationException(label);
                    File.AppendAllText(Path.Combine(directory, "checks.txt"), label + Environment.NewLine);
                }
                async Task Shot(string name, int width, int height)
                {
                    // The virtual monitor on hosted runners may cap the HWND at 1044 px.
                    // Arrange the real client grid at the requested logical size.
                    Frame.Width = width; Frame.Height = height;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    UpdateLayout();
                    Check(Frame.ActualWidth == width && Frame.ActualHeight == height, name + " dimensions");
                    if (section == "All")
                    {
                        int row = cards.TakeWhile(c => c.TranslatePoint(new Point(), Tiles).Y < Tiles.ItemHeight).Count();
                        Check(row == columns, $"Rendered row {row} of {columns} columns, width {Scroller.ViewportWidth}");
                    }
                    var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    target.Render(Frame);
                    var corner = new byte[4];
                    target.CopyPixels(new Int32Rect(width - 9, height - 9, 1, 1), corner, 4, 0);
                    Check(corner[3] == 255, "Unclipped " + name);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(target));
                    using (var file = File.Create(Path.Combine(directory, name + ".png"))) encoder.Save(file);
                }

                UpgradeSmoke(directory,Check);
                Check(cards.Count == 13 && selected != null, "Bundled wallpapers");
                for (int i = 0; i < 250 && (decoding || !selected.Loaded); i++) await Task.Delay(100);
                foreach (var item in catalog.Items)
                {
                    if (!item.Loaded) (await Task.Run(item.Decode))();
                    if (item.IsWeb)
                    {
                        Check(item.Cover!=null && item.Kind=="HTML" && item.Duration=="WebView2",item.Title+" HTML cover");
                        continue;
                    }
                    if (item.IsScene)
                    {
                        Check(item.Cover!=null && item.Duration=="00:30" && item.Rate.StartsWith("30"),item.Title+" "+item.Issue);
                        continue;
                    }
                    Check(item.Cover != null && item.Resolution == "1920 × 1080" &&
                          item.Duration == "00:08" && item.Rate.StartsWith("24"), item.Title + " " + item.Issue);
                }
                Favorite(selected);
                Check(new Catalog(directory).Items.First().Favorite, "Favorite round trip");
                OpenSection("Favorites");
                Check(cards.Count == 1, "Favorites filter");
                OpenSection("All");
                Search.Text = "токио";
                Check(cards.Count == 1 && selected.Title == "Токио", "Search");
                Search.Clear();
                SelectItem(catalog.Items.First(), true);
                // A Canvas lets the client extend beyond the CI desktop without
                // adding a layout clip or centering a smaller grid on that desktop.
                var host = new Canvas();
                Content = null;
                host.Children.Add(Frame);
                Content = host;
                await Shot("compact", 1024, 640);
                Check(columns == 2 && Pane.IsVisible, $"Compact layout, columns = {columns}");
                await Shot("library", 1280, 720);
                Check(columns == 3 && Pane.IsVisible, $"Window layout, columns = {columns}");
                await Shot("large", 1920, 1080);
                Check(columns == 4 && Pane.IsVisible, $"Large layout, columns = {columns}");
                await Shot("narrow", 800, 540);
                Check(Shade.IsVisible && Pane.IsVisible, "Overlay on narrow windows");
                TogglePane(this, null);
                Check(!Pane.IsVisible, "Close properties");
                OpenSection("Settings");
                Check(Options.IsVisible && !Body.IsVisible, "Settings page");
                await Shot("settings", 1280, 940);
                Profile(Profiles.Children[0],null);
                Check(MaxPause.IsChecked == true && Battery.IsChecked == true && seconds == 3, "Eco profile");
                Profile(Profiles.Children[2],null);
                Check(Unload.IsChecked == false && !Delay.IsEnabled, "Quality profile");
                Profile(Profiles.Children[1],null);
                Check(Unload.IsChecked == true && seconds == 10 && Delay.IsEnabled, "Balance profile");
                string test = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Lunarion-Test.mp4");
                ImportPaths(new[] { test, test, "bad.txt" });
                Check(cards.Count == 14 && selected.FullPath == test, "Import with duplicate");
                Remove(this, null);
                Check(cards.Count == 13 && File.Exists(test), "Remove without deleting video");
                UndoClick(this, null);
                Check(cards.Count == 14, "Undo");
                var group = new Shelf { Name = "Ночь", Playlist = true, Seconds = 15 };
                catalog.Shelves.Add(group);
                Link(group,catalog.Items[1]);
                Link(group,catalog.Items[2]);
                OpenSection("Playlists");
                Check(cards.Count == 2 && RunList.IsVisible, "Playlist membership");
                await Shot("playlist", 1280, 760);
                MoveEntry(cards[0].Item,1);
                selected.Alias = "Тестовое имя";
                Save();
                var saved = new Catalog(directory);
                Check(saved.Shelves.Single().Entries(saved).Last().Title == "Тестовое имя", "Rename and playlist order persisted");
                Link(group,selected);
                Check(cards.Count == 1, "Remove from playlist");
                OpenSection("All");
                kind = "HTML";
                Rebuild();
                Check(cards.Count==3 && selected.IsWeb && WebHint.IsVisible,"HTML filter");
                await Shot("html",1280,800);
                kind = "Изображение";
                Rebuild();
                Check(cards.Count == 0, "Still image filter");
                kind = null;
                Rebuild();
                var actions = new Choices(cards[0]);
                actions.Add("Команда", () => {});
                actions.IsOpen = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(actions.IsVisible, "Context menu");
                actions.IsOpen = false;
                var gif = Path.Combine(directory, "motion.gif");
                ImportPaths(new[] { gif });
                StartMovie();
                await Task.Delay(420);
                Check(GifFrame.Source != null && playing, "Animated GIF preview");
                StopMovie();
                Check(GifFrame.Source == null, "GIF preview released");
                ImportPaths(new[] { Path.Combine(directory, "compact.png") });
                var photo = selected;
                for (int i = 0; !photo.Loaded && i < 100; ++i) await Task.Delay(50);
                Check(photo.IsStill && photo.Cover != null && photo.Resolution == "1024 × 640", "Image thumbnail");
                var scenePath = Path.Combine(directory,"Сцена.lunar");
                ImportPaths(new[] {scenePath});
                var scene = selected;
                for (int i=0; !scene.Loaded && i<100; ++i) await Task.Delay(50);
                Check(scene.IsScene && scene.Cover!=null && scene.Rate.StartsWith("60"),"Editor scene imported");
                StartMovie();
                await Task.Delay(250);
                Check(playing && GifFrame.Source!=null,"Editor scene preview");
                StopMovie();
                Check(GifFrame.Source==null,"Editor scene released");
                var dialog=new Personalize(catalog.Items.Single(x=>x.FileName=="Neon.lunar"),true) {Owner=this};
                dialog.Show();
                try {await dialog.CheckPanel(directory,Check);}
                finally {dialog.Close();}
                var adjusted=new Variant();
                adjusted[Field.Brightness]=21;
                adjusted.Save(photo.FullPath);
                (await Task.Run(photo.Decode))();
                Check(photo.Cover?.PixelWidth==384 && photo.Resolution=="1024 × 640","Custom still cover");
                new Variant().Save(photo.FullPath);
                Check(Variant.Read(photo.FullPath)==null,"Return to original renderer");
                using(var video=new SceneView(test,384,adjusted))
                {
                    video.Draw(.22);
                    Check(video.Image.PixelWidth==384 && video.Fps>=24,"WPF video adjustment");
                }
                if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
                {
                    var sender = new WindowInteropHelper(this).Handle;
                    for (int i = 0; i < 60 && !Core.State().HasFlag(Status.Connected); i++) await Task.Delay(100);
                    var state = Core.State();
                    Check(state.HasFlag(Status.Connected) && !state.HasFlag(Status.Video), "Core handshake");
                    Check(Core.Command(sender, ActionId.Unload), "IPC setting");
                    await Task.Delay(300);
                    Check((state ^ Core.State()) == Status.Unload, "Core setting changed");
                    Check(Core.Command(sender, ActionId.Unload), "Restore core setting");
                    Check(!Core.Command(sender, ActionId.Apply, "invalid"), "Reject invalid source");
                    Check(Core.Command(sender, ActionId.Reload), "Reload rules");
                    OpenSection("Mine");
                    kind="Сцена"; Search.Text="Сцена"; Rebuild();
                    SaveView();
                    OpenSection("All");
                    RestoreView();
                    Check(section=="Mine" && selected==scene && Search.Text=="Сцена" && kind=="Сцена","Restore library after idle");
                    var design=Path.Combine(directory,"Studio","Фото.html");
                    ImportPaths(new[]{design});
                    var authored=selected;
                    for(int i=0;!authored.Loaded && i<100;i++) await Task.Delay(50);
                    Check(authored.IsWeb && authored.FullPath==design && authored.Cover!=null &&
                        EditScene.Visibility==Visibility.Visible && NewWeb.IsVisible,"Studio cover and edit action");
                    OpenSection("Settings");
                    MeasureMinute(this,null);
                    Check(meterTimer.IsEnabled, "Minute sampling started");
                    for (int i = 0; i < 75 && meterTimer.IsEnabled; ++i) await Task.Delay(1000);
                    Check(!meterTimer.IsEnabled && clock.Elapsed.TotalSeconds >= 60 && engine.Cpu.Count > 20 &&
                          engine.Memory.Count == library.Memory.Count && MemUi.Points.Count == library.Cpu.Count &&
                          engine.Memory.Min() > 0 && library.Memory.Min() > 0, "60 second two-process report");
                    Options.ScrollToEnd();
                    await Shot("diagnostics", 1280, 900);
                }
                Application.Current.Shutdown(0);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(directory, "failure.txt"), ex.ToString());
                Application.Current.Shutdown(1);
            }
        }
    }
}
