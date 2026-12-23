using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lunarion
{
    public partial class App
    {
        async Task CheckStudio(Studio studio,WebWindow window)
        {
            void Assert(bool ok,string label)
            {
                if(!ok) throw new InvalidOperationException(label);
                File.AppendAllText(Path.Combine(smoke,"web.txt"),"Studio "+label+Environment.NewLine);
            }
            var folder=Path.Combine(smoke,"Studio");
            Directory.CreateDirectory(folder);
            var project=Path.Combine(folder,"Сияние.html");
            var cover=await session.StudioCover();
            Assert(cover.Length>4000 && window.Tabs.Children.Count==4,"preview and four sections");
            studio.Export(project,cover);
            var created=new Package(project);
            Assert(created.Designed && created.Options.Count==28 && File.Exists(Path.ChangeExtension(project,".png")),"new HTML, manifest and cover");
            bool collision=false;
            try {studio.Export(project,cover);} catch(IOException) {collision=true;}
            Assert(collision && File.ReadAllBytes(Path.ChangeExtension(project,".png")).SequenceEqual(cover),"refuse overwrite");
            foreach(int i in new[]{1,2})
            {
                ((Button)window.PresetButtons.Children[i]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await session.StudioCover();
                Assert(await session.Core.ExecuteScriptAsync("s.enableMusic && s.circle==="+(i==1?"true":"false"))=="true","music preset "+i);
                // The next preset must not open the confirmation dialog during CI.
                window.ClearTestChanges();
            }
            studio.Import(Path.ChangeExtension(project,".png"));
            studio.Scene.Values["clockX"]=28;
            window.RefreshDesign();
            var updated=await session.StudioCover();
            Assert(await session.Core.ExecuteScriptAsync("!!photo && s.clockX===28")=="true","live photo and clock");
            string copy=studio.Export(Path.Combine(folder,"Фото.html"),updated);
            var again=new Studio(copy);
            Assert(again.Editing && again.Picture!="" && Equals(again.Scene.Values["clockX"],28),"reopen photo project");
            window.ClearTestChanges();
            // The runner's virtual display is narrower than a typical monitor.
            // Arrange the real chrome offscreen with a captured WebView2 frame.
            studio.Preset(0);
            window.RefreshDesign();
            window.ClearTestChanges();
            ((Button)window.Tabs.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var host=new Canvas();
            window.Content=null;
            host.Children.Add(window.Frame);
            window.Content=host;
            using(var input=new MemoryStream(cover))
            {
                var poster=BitmapFrame.Create(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                window.Viewport.Content=new Image {Source=poster,Stretch=Stretch.Fill};
                async Task Shot(string name,int width,int height)
                {
                    window.Frame.Width=width;window.Frame.Height=height;
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    var target=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                    target.Render(window.Frame);
                    var corner=new byte[4];
                    target.CopyPixels(new Int32Rect(width-8,height-8,1,1),corner,4,0);
                    var save=window.SaveButton.TranslatePoint(new Point(),window.Frame);
                    Assert(corner[3]==255 && save.X+window.SaveButton.ActualWidth<=width &&
                        save.Y+window.SaveButton.ActualHeight<=height && window.Viewport.ActualWidth>300,
                        "full controls "+name);
                    var encoder=new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(target));
                    using(var output=File.Create(Path.Combine(smoke,name+".png")))encoder.Save(output);
                }
                await Shot("studio",1280,760);
                await Shot("studio-compact",800,540);
                await Shot("studio-large",1920,1080);
            }
        }
    }
    public partial class WebWindow
    {
        internal void ClearTestChanges()=>custom=changed=false;
    }
}
