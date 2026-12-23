using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading.Tasks;

namespace Lunarion
{
    public partial class Personalize
    {
        internal async Task CheckPanel(string directory,Action<bool,string> check)
        {
            var host=new Canvas();
            Content=null;host.Children.Add(Frame);Content=host;
            async Task Shot(string name,int w,int h)
            {
                Frame.Width=w;Frame.Height=h;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                UpdateLayout();
                check(Frame.ActualWidth==w && Frame.ActualHeight==h && Surface.ActualWidth>300,name+" layout");
                var target=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                target.Render(Frame);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(target));
                using(var file=File.Create(Path.Combine(directory,name+".png"))) png.Save(file);
            }
            byte[] Pixels()
            {
                var bitmap=view.Image;
                var pixels=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];
                bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
                return pixels;
            }
            await Shot("properties",1330,846);
            await Shot("properties-large",1920,1080);
            var before=Pixels();
            SetPalette(1); RefreshPreview();
            await Shot("amber",960,620);
            check(!before.SequenceEqual(Pixels()),"Neon palette changes pixels");
            Compare(null,null);
            check(before.SequenceEqual(Pixels()),"Compare original");
            Compare(null,null);
            page=1;Build();
            Controls.Children.OfType<Slider>().First().Value=22;
            check(current[Field.Brightness]==22,"Color slider");
            RefreshPreview();
            await Shot("color",1280,760);
            page=2;Build();
            SetBrush(1);paint.Dab(105,110,42,false);current.Mask=paint.Mask;
            SetBrush(0);
            current[Field.Snow]=100;
            RefreshPreview();
            page=3;Build();
            current.Text="Лунная ночь";
            current[Field.Clock]=1;
            RefreshPreview();
            Build();
            await Shot("widgets",1280,760);
            var legacy=current.Encode();
            check(Variant.Decode(legacy).DecayMs==85,"Spectrum defaults for 0.5.0");
            var toggle=Controls.Children.OfType<DockPanel>().SelectMany(p=>p.Children.OfType<CheckBox>()).Last();
            toggle.IsChecked=true;
            toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            var knobs=Controls.Children.OfType<Slider>().ToArray();
            knobs[0].Value=145; knobs[1].Value=155; knobs[2].Value=65;
            RefreshPreview();
            check(current[Field.Meter]==1 && current.Sensitivity==145 && current.Bass==155 && current.DecayMs==65,
                "Spectrum controls");
            await Shot("spectrum",1280,820);
            var encoded=current.Encode();
            check(Variant.Decode(encoded).Encode().SequenceEqual(encoded),"Mask, clock and caption round trip");
            var path=Path.Combine(directory,"Сцена.lunar");
            var source=File.ReadAllBytes(path);
            current.Save(path,1);
            check(Variant.Read(path,1).Encode().SequenceEqual(encoded) && Variant.Read(path)==null,"Separate slot");
            current.Save(path);
            check(source.SequenceEqual(File.ReadAllBytes(path)),"Original scene unchanged");
            Reset(null,null);RefreshPreview();
            check(before.SequenceEqual(Pixels()),"Reset preview");
        }
    }
}
