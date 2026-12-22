using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Lunarion
{
    public partial class Personalize
    {
        int brush, radius=18;
        const int W=SceneLayer.W,H=SceneLayer.H;
        Point last;
        readonly SceneLayer paint=new SceneLayer();
        readonly int[] tint=new int[W*H];
        WriteableBitmap overlay;

        void MaskControls()
        {
            var buttons=new UniformGrid {Columns=3};
            buttons.Children.Add(ActionButton("Кисть",()=>SetBrush(1)));
            buttons.Children.Add(ActionButton("Ластик",()=>SetBrush(2)));
            buttons.Children.Add(ActionButton("Готово",()=>SetBrush(0)));
            Controls.Children.Add(buttons);
            Range("Радиус кисти",radius,2,64,v=>radius=v,"");
            Controls.Children.Add(ActionButton("На весь кадр",()=>{SetBrush(0);current.Mask=Array.Empty<byte>();Changed();}));
            Help("Выберите кисть и закрасьте область на кадре. Фиолетовым отмечено, где действуют цвет и погода. Нажмите «Готово» или Esc, чтобы скрыть выделение.");
        }
        void SetBrush(int mode)
        {
            if(Surface.IsMouseCaptured) Surface.ReleaseMouseCapture();
            brush=mode;
            Surface.Cursor=mode==0 ? Cursors.Arrow : Cursors.Cross;
            if(mode==0) { Painted.Source=null;return; }
            if(compare) Compare(null,null);
            SetPlaying(false);
            mouseX=mouseY=0; Draw();
            if(current.Mask.Length==0)
            {
                paint.Mask=new byte[W*H];
                if(mode==2) paint.Fill(255);
            }
            else paint.Mask=current.Mask;
            ShowMask();
        }
        void ShowMask()
        {
            if(overlay==null) overlay=new WriteableBitmap(W,H,96,96,PixelFormats.Bgra32,null);
            for(int i=0;i<tint.Length;i++) tint[i]=(paint.Mask[i]<<24)|0xc795ff;
            overlay.WritePixels(new Int32Rect(0,0,W,H),tint,W*4,0);
            Painted.Source=overlay;
        }
        Point OnFrame(MouseEventArgs e)
        {
            var p=e.GetPosition(Surface);
            return new Point(W*Math.Min(1,Math.Max(0,p.X/Math.Max(1,Surface.ActualWidth))),
                             H*Math.Min(1,Math.Max(0,p.Y/Math.Max(1,Surface.ActualHeight))));
        }
        void BrushDown(object sender,MouseButtonEventArgs e)
        {
            if(brush==0 || !Surface.CaptureMouse()) return;
            last=OnFrame(e);
            current.Mask=paint.Mask;
            BrushMove(sender,e);
        }
        void BrushMove(object sender,MouseEventArgs e)
        {
            var p=OnFrame(e);
            if(brush==0)
            {
                mouseX=(float)(p.X*2/W-1);
                mouseY=(float)(p.Y*2/H-1);
                return;
            }
            if(!Surface.IsMouseCaptured) return;
            var delta=p-last;
            int steps=Math.Max(1,(int)Math.Ceiling(delta.Length*2/radius));
            for(int i=1;i<=steps;i++)
                paint.Dab(last.X+delta.X*i/steps,last.Y+delta.Y*i/steps,radius,brush==2);
            last=p;
            ShowMask();
        }
        void BrushUp(object sender,MouseButtonEventArgs e)
        {
            if(Surface.IsMouseCaptured) Surface.ReleaseMouseCapture();
        }
        void BrushLost(object sender,MouseEventArgs e)
        {
            if(brush!=0) Changed();
        }
        void SelectBadge()
        {
            var dialog=new OpenFileDialog {Filter="Изображения|*.png;*.jpg;*.jpeg;*.bmp"};
            if(dialog.ShowDialog(this)!=true) return;
            try
            {
                var source=Entry.LoadStill(dialog.FileName,384,out _,out _);
                var bitmap=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);
                var pixels=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];
                bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
                current.Width=bitmap.PixelWidth;current.Height=bitmap.PixelHeight;
                current.Badge=pixels;Changed();
            }
            catch {Note.Text="Не удалось открыть изображение. Попробуйте другой файл.";}
        }
    }
}
