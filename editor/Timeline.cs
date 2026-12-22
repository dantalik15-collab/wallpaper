using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Lunarion
{
    public partial class Studio
    {
        readonly Rectangle playhead = new Rectangle { Width=2,Fill=Brushes.White };
        const int Row=32, Ruler=32;
        void TimeText(double sec)
        {
            Time.Text=TimeSpan.FromSeconds(sec).ToString(@"mm\:ss\.f")+"  /  "+TimeSpan.FromSeconds(project.Duration).ToString(@"mm\:ss");
            Canvas.SetLeft(playhead,Math.Max(0,(Bars.ActualWidth-2)*sec/project.Duration));
        }
        void ScaleChanged(object sender,SizeChangedEventArgs e)
        {
            if (project!=null && e.WidthChanged) Tracks();
        }
        void Tracks()
        {
            TrackNames.Children.Clear();
            Bars.Children.Clear();
            double width=Bars.ActualWidth;
            int height=Ruler+Row*Math.Max(1,project.Layers.Count);
            Bars.Height=height;
            TrackNames.Children.Add(new TextBlock { Text="  Шкала времени",Padding=new Thickness(13,7,0,0),Height=Ruler,
                Foreground=(Brush)FindResource("Muted"),FontSize=12 });
            for (int i=0; i<=6; ++i)
            {
                double x=(width-1)*i/6;
                Bars.Children.Add(new Line { X1=x,X2=x,Y1=23,Y2=height,Stroke=(Brush)FindResource("Line") });
                var label = new TextBlock { Text=(i*project.Duration/6.0).ToString("0.#")+" с",FontSize=12,Foreground=(Brush)FindResource("Muted") };
                Bars.Children.Add(label);
                Canvas.SetLeft(label,i==6 ? x-34 : x);
                Canvas.SetTop(label,5);
            }
            if (project.Layers.Count==0)
                Bars.Children.Add(new TextBlock { Text="Добавьте эффект, чтобы начать анимацию",Margin=new Thickness(0,Ruler,0,0),Foreground=Accent });
            for (int i=project.Layers.Count-1; i>=0; --i)
            {
                int id=i;
                var l=project.Layers[i];
                var nameButton=new Button { Content=l.Name,HorizontalContentAlignment=HorizontalAlignment.Left,
                    Height=Row,Padding=new Thickness(20,3,3,3),Foreground=i==index ? Accent : Brushes.White };
                nameButton.Click+=(s,e)=>{ index=id; Refresh(); };
                TrackNames.Children.Add(nameButton);
                int y=Ruler+(project.Layers.Count-i-1)*Row;
                var track = new Rectangle { RadiusX=5,RadiusY=5,Width=Math.Max(0,width),Height=Row-6,
                    Opacity=l.Visible ? i==index ? .92 : .55 : .18,Fill=ColorOf(l.Kind) };
                Canvas.SetTop(track,y+2);
                Bars.Children.Add(track);
                foreach (var key in l.Keys)
                {
                    var mark = new Rectangle { Width=9,Height=9,Fill=Brushes.White,RenderTransformOrigin=new Point(.5,.5),
                        RenderTransform=new RotateTransform(45),ToolTip=$"{key.Key*project.Duration/10000.0:0.00} с  ·  {key.Value}%" };
                    Canvas.SetTop(mark,y+10); Canvas.SetLeft(mark,Math.Max(1,key.Key*width/10000-4));
                    Bars.Children.Add(mark);
                }
            }
            Bars.Children.Add(playhead); playhead.Height=height;
            TimeText(Seconds);
            DeleteKey.IsEnabled=!playing && Layer?.Keys.ContainsKey(KeyTime)==true;
            KeyHint.Text=Layer?.Keys.Count>0 ? "Ключи непрозрачности  ·  "+Layer.Keys.Count : "Непрозрачность";
        }
        void Seek(double fraction)
        {
            SetPlaying(false);
            position=Math.Min(.9999,Math.Max(0,fraction))*project.Duration;
            if (Layer!=null)
            {
                int closest=Layer.Keys.Keys.OrderBy(k=>Math.Abs(k-KeyTime)).DefaultIfEmpty(-1).First();
                if (closest>=0 && Math.Abs(closest-KeyTime)*Bars.ActualWidth/10000<7)
                    position=closest*project.Duration/10000.0;
                writing=true;
                Alpha.Value=Layer.Keys.TryGetValue(KeyTime,out int value) ? value : Layer.Opacity;
                writing=false;
                Values();
            }
            DeleteKey.IsEnabled=Layer?.Keys.ContainsKey(KeyTime)==true;
            Draw(position);
        }
        void Scrub(object s,MouseButtonEventArgs e)
        {
            if (project==null) return;
            var p=e.GetPosition(Bars);
            int row=project.Layers.Count-1-(int)((p.Y-Ruler)/Row);
            if (p.Y>=Ruler && row>=0 && row!=index) { index=row; Refresh(); }
            Bars.CaptureMouse();
            Scrubbing(s,e);
        }
        void Scrubbing(object s,MouseEventArgs e)
        {
            if (Bars.IsMouseCaptured && Bars.ActualWidth>0) Seek(e.GetPosition(Bars).X/Bars.ActualWidth);
        }
        void ScrubEnd(object s,MouseButtonEventArgs e) => Bars.ReleaseMouseCapture();
        void Keyframe(object s,RoutedEventArgs e)
        {
            if (Layer==null) return;
            SetPlaying(false);
            if (Layer.Keys.Count>=100 && !Layer.Keys.ContainsKey(KeyTime)) { Info.Text="До 100 ключей на слой"; return; }
            Record();
            Layer.Keys[KeyTime]=(int)Alpha.Value;
            Refresh();
        }
        void RemoveKey(object s,RoutedEventArgs e)
        {
            if (Layer?.Keys.ContainsKey(KeyTime)!=true) return;
            Record(); Layer.Keys.Remove(KeyTime); Refresh();
        }
    }
}
