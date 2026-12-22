using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Lunarion
{
    public partial class Studio
    {
        internal async Task Smoke(string folder)
        {
            void Check(bool ok,string label)
            {
                if (!ok) throw new InvalidOperationException(label);
                File.AppendAllText(Path.Combine(folder,"editor.txt"),label+Environment.NewLine);
            }
            async Task Capture(string label,int w,int h)
            {
                Frame.Width=w; Frame.Height=h;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                UpdateLayout();
                Check(Frame.ActualWidth==w && Frame.ActualHeight==h && CanvasBox.ActualWidth>260,label);
                var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                bitmap.Render(Frame);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream=File.Create(Path.Combine(folder,label+".png"))) png.Save(stream);
            }
            var host=new Canvas();
            Content=null; host.Children.Add(Frame); Content=host;
            Seek(.4);
            Check(Layer.Kind==4 && project.Layers.Count==3 && Display.Source!=null,"Demo scene loaded");
            await Capture("editor",1440,900);
            await Capture("editor-large",1920,1080);
            await Capture("editor-small",800,540);
            Insert(SceneLayer.Make(2));
            MaskEmpty(this,null);
            Layer.Dab(220,132,50,false);
            ShowMask(); UpdateScene();
            Check(Layer.Mask.Any(x=>x==255) && Layer.Mask.Any(x=>x==0),"Brush and mask");
            await Capture("editor-brush",1280,720);
            SetTool(0);
            Alpha.Value=24;
            Keyframe(this,null);
            Seek(.75);
            Alpha.Value=72;
            Check(Layer.Keys.Count==2 && Layer.Keys[7500]==72,"Timeline opacity");
            Undo(this,null); Check(Layer.Keys.Count==1,"Undo");
            Redo(this,null); Check(Layer.Keys.Count==2,"Redo");
            var dialog=AccessDialog();
            dialog.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            dialog.Close();
            project.Layers[0].Label="Зарево";
            project.Layers[0].Exposed=17;
            project.Global=0;
            project.Fps=60;
            var path=Path.Combine(folder,"Сцена.lunar");
            project.Save(path);
            var config=project.Config();
            LoadPath(path);
            Seek(.75);
            Check(project.Layers[0].Label=="Зарево" && project.Layers[0].Exposed==17 && project.Global==0,"Author settings");
            Check(config.SequenceEqual(project.Config()) && project.Fps==60,"Project round trip");
            File.WriteAllBytes(Path.Combine(folder,"invalid.lunar"),new byte[24]);
            try { Project.Read(Path.Combine(folder,"invalid.lunar")); throw new Exception("Bad project"); }
            catch (InvalidDataException) { }
            LoadPath(Path.Combine(Catalog.Samples,"Neon.lunar"));
            Check(project.Neon && view.Image.PixelWidth==1024,"Procedural background preview resolution");
            Insert(SceneLayer.Make(6));
            Seek(.5);
            LoadPath(Path.Combine(folder,"editor.png"));
            Check(project.Layers.Count==0 && project.Width==1440 && project.Height==810,"Image import and crop");
            Insert(SceneLayer.Make(1));
            SetPlaying(true);
            await Task.Delay(300);
            Check(frame>0,"Realtime preview");
            dirty=false;
            Close();
        }
    }
}
