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
            // Render the live WPF controls and the separate web child surface.
            using(var input=new MemoryStream(cover))
            {
                var poster=BitmapFrame.Create(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                var preview=new Image {Source=poster,Stretch=Stretch.Fill};
                session.Surface.Children.Add(preview);
                window.Frame.Width=1280;window.Frame.Height=760;
                window.UpdateLayout();
                var target=new RenderTargetBitmap(1280,760,96,96,PixelFormats.Pbgra32);
                target.Render(window.Frame);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(target));
                using(var output=File.Create(Path.Combine(smoke,"studio.png"))) encoder.Save(output);
                window.Frame.ClearValue(FrameworkElement.WidthProperty);
                window.Frame.ClearValue(FrameworkElement.HeightProperty);
                session.Surface.Children.Remove(preview);
                window.UpdateLayout();
            }
            studio.Export(project,cover);
            var created=new Package(project);
            Assert(created.Designed && created.Options.Count==28 && File.Exists(Path.ChangeExtension(project,".png")),"new HTML, manifest and cover");
            bool collision=false;
            try {studio.Export(project,cover);} catch(IOException) {collision=true;}
            Assert(collision && File.ReadAllBytes(Path.ChangeExtension(project,".png")).SequenceEqual(cover),"refuse overwrite");
            foreach(int i in new[]{1,2})
            {
                ((Button)((System.Windows.Controls.Primitives.UniformGrid)
                    ((DockPanel)window.Presets.Child).Children[1]).Children[i]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
        }
    }
    public partial class WebWindow
    {
        internal void ClearTestChanges()=>changed=false;
    }
}
