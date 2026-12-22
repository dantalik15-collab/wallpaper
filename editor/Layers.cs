using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lunarion
{
    public partial class Studio
    {
        void Refresh()
        {
            Caption();
            Fps.Content = $"●   {project.Fps} FPS  ▾";
            Length.Content = $"Цикл   {project.Duration} с  ▾";
            Info.Text = project.Neon ? "Процедурный фон    ·    16∶9" : $"{project.Width} × {project.Height}    ·    16∶9    ·    По размеру";
            LayerList.Children.Clear();
            for (int i=project.Layers.Count-1; i>=-1; --i)
            {
                int id = i;
                var fx = i<0 ? null : project.Layers[i];
                var box = new DockPanel();
                if (fx!=null)
                {
                    var eye = new Button { ToolTip = fx.Visible ? "Скрыть" : "Показать",
                        Content = new System.Windows.Shapes.Path { Data = Geometry.Parse(
                            fx.Visible ? "M1,12 Q12,-3 23,12 Q12,27 1,12 M9,12 A3,3 0 1 0 15,12 A3,3 0 1 0 9,12" :
                            "M1,12 Q12,-3 23,12 Q12,27 1,12 M3,2 L21,22") } };
                    eye.Click += (s,e) => { Record(); fx.Visible = !fx.Visible; Refresh(); };
                    box.Children.Add(eye);
                }
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                var icon = new Border { Width = 35,Height = 27,CornerRadius = new CornerRadius(5),Margin = new Thickness(0,0,9,0) };
                if (fx==null)
                {
                    icon.Background = new ImageBrush(previewPhoto ?? (previewPhoto=project.Neon ? new TransformedBitmap(view.Image.Clone(),new ScaleTransform(.125,.125)) : project.Thumbnail())) { Stretch=Stretch.UniformToFill };
                    icon.Margin = new Thickness(36,0,9,0);
                }
                else
                {
                    icon.Background = new LinearGradientBrush(((SolidColorBrush)ColorOf(fx.Kind)).Color,Color.FromRgb(32,31,54),58);
                    icon.Child = new TextBlock { Text = new[]{"","╱╱","❄","≋","✦","✧","≈"}[fx.Kind],
                        FontSize=18, HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
                }
                panel.Children.Add(icon);
                panel.Children.Add(new TextBlock { Text=fx?.Name ?? "Фон",VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold });
                var pick = new Button { Content=panel, Padding=new Thickness(1,5,0,5),HorizontalContentAlignment=HorizontalAlignment.Left };
                pick.Click += (s,e) => { index=id; if (Layer==null) SetTool(0); Refresh(); };
                box.Children.Add(pick);
                var row = new Border { Background = index==id ? FocusBrush : Brushes.Transparent, Child=box, CornerRadius=new CornerRadius(8),
                    Opacity = fx!=null && !fx.Visible ? .6 : 1, Margin=new Thickness(0,2,0,2) };
                LayerList.Children.Add(row);
            }
            writing = true;
            var l = Layer;
            Properties.Visibility = ShowIf(l!=null);
            RemoveButton.IsEnabled = Paint.IsEnabled = Eraser.IsEnabled = AddKey.IsEnabled = l!=null;
            Up.IsEnabled = l!=null && index<project.Layers.Count-1;
            Down.IsEnabled = index>0;
            Duplicate.IsEnabled = l!=null && project.Layers.Count<Project.Limit;
            if (l!=null)
            {
                LayerName.Text=l.Name;
                Visible.IsChecked=l.Visible;
                Alpha.Value=l.ValueAt(KeyTime);
                Speed.Value=l.Speed; Density.Value=l.Density; Angle.Value=l.Angle;
            }
            Depth.Value=project.Parallax;
            writing = false;
            Values();
            ShowMask();
            Tracks();
            UpdateScene();
        }
        BitmapSource previewPhoto;
        void Values()
        {
            AlphaValue.Text = Alpha.Value+"%";
            SpeedValue.Text = (Speed.Value/100).ToString("0.##")+"×";
            DensityValue.Text = Density.Value+"%";
            AngleValue.Text = Angle.Value+"°";
            DepthValue.Text = Depth.Value+"%";
        }
        void Change(object s,RoutedPropertyChangedEventArgs<double> e)
        {
            if (writing || project==null) return;
            var slider = (Slider)s;
            if (drag!=slider || Mouse.LeftButton!=MouseButtonState.Pressed) Record();
            drag = slider;
            project.Parallax=(int)Depth.Value;
            var l=Layer;
            if (l!=null)
            {
                if (slider==Alpha)
                {
                    if (l.Keys.Count>0)
                    {
                        if (playing) SetPlaying(false);
                        if (l.Keys.Count>=100 && !l.Keys.ContainsKey(KeyTime)) { Refresh(); Info.Text="До 100 ключей на слой"; return; }
                        l.Keys[KeyTime]=(int)Alpha.Value;
                        Tracks();
                    }
                    else l.Opacity=(int)Alpha.Value;
                }
                l.Speed=(int)Speed.Value; l.Density=(int)Density.Value; l.Angle=(int)Angle.Value;
            }
            Values(); UpdateScene();
        }
        void Choose(Button owner,int[] values,Func<int,string> label,Action<int> callback)
        {
            if (project==null) return;
            var menu=new ContextMenu { PlacementTarget=owner,Placement=PlacementMode.Bottom,Style=(Style)FindResource("Choices") };
            foreach (int i in values)
            {
                var option=new MenuItem { Header=label(i),Style=(Style)FindResource("Choice") };
                option.Click += (s,e) => callback(i);
                menu.Items.Add(option);
            }
            menu.IsOpen=true;
        }
        void ChooseFps(object s,RoutedEventArgs e) => Choose(Fps,new[]{24,30,60},i=>i+" кадр/с",i=>
        {
            Record(); project.Fps=i; Refresh();
        });
        void ChooseLength(object s,RoutedEventArgs e) => Choose(Length,new[]{5,10,15,30,60,120},i=>i+" с",i=>
        {
            Record();
            position=Seconds*i/project.Duration; clock.Restart(); project.Duration=i;
            Refresh();
        });
        void ToggleLayer(object s,RoutedEventArgs e)
        {
            if (Layer==null) return;
            Record(); Layer.Visible=Visible.IsChecked==true; Refresh();
        }
        void Add(object s,RoutedEventArgs e)
        {
            if (project==null) return;
            if (project.Layers.Count>=Project.Limit) { Info.Text="До 8 слоёв эффектов в одной сцене"; return; }
            Choose((Button)s,new[]{1,2,3,4,5,6},i=>SceneLayer.Names[i],i=>Insert(SceneLayer.Make(i)));
        }
        void Insert(SceneLayer layer)
        {
            Record(); project.Layers.Insert(++index,layer); SetTool(0); Refresh();
        }
        void CopyLayer(object s,RoutedEventArgs e) => Insert(Layer.Copy());
        void MoveLayer(object s,RoutedEventArgs e)
        {
            int to=index+int.Parse((string)((Button)s).Tag);
            Record(); var l=Layer;
            project.Layers.RemoveAt(index); project.Layers.Insert(to,l); index=to; Refresh();
        }
        void Remove(object s,RoutedEventArgs e)
        {
            Record(); project.Layers.RemoveAt(index);
            index=Math.Min(index,project.Layers.Count-1);
            SetTool(0); Refresh();
        }

        WriteableBitmap overlay;
        readonly byte[] overlayPixels = new byte[SceneLayer.W*SceneLayer.H*4];
        Point previous;
        void Tool(object s,RoutedEventArgs e) => SetTool(int.Parse((string)((Button)s).Tag));
        void SetTool(int id)
        {
            if (id!=0 && (project==null || Layer==null)) return;
            if (id!=0)
            {
                SetPlaying(false);
                mx=my=0; Draw(position);
            }
            tool=id;
            Pointer.Background = id==0 ? FocusBrush : Brushes.Transparent;
            Paint.Background = id==1 ? FocusBrush : Brushes.Transparent;
            Eraser.Background = id==2 ? FocusBrush : Brushes.Transparent;
            Radius.IsEnabled = id!=0;
            Ring.Visibility=Visibility.Collapsed;
            CanvasBox.Cursor = id==0 ? Cursors.Arrow : Cursors.Cross;
            ShowMask();
        }
        void MaskAll(object s,RoutedEventArgs e) { Record(); Layer.Fill(255); SetTool(0); Refresh(); }
        void MaskEmpty(object s,RoutedEventArgs e) { Record(); Layer.Fill(0); SetTool(1); Refresh(); }
        void ShowMask()
        {
            bool show = tool!=0 && Layer!=null;
            Overlay.Visibility=ShowIf(show);
            Hint.Text=show ? "Фиолетовым показана область эффекта" : "Перетащите изображение или сцену";
            if (Layer==null) return;
            bool full = Layer.Mask.All(b=>b==255);
            MaskHelp.Text = full ? "Весь кадр. Первый мазок кисти выделит область эффекта." :
                "Кисть добавляет область, ластик убирает. V — просмотр.";
            if (!show) return;
            if (overlay==null)
            {
                overlay = new WriteableBitmap(SceneLayer.W,SceneLayer.H,96,96,PixelFormats.Bgra32,null);
                Overlay.Source=overlay;
            }
            // The shader samples the painted mask in the same coordinates as the photograph.
            double inset = project.Parallax*.00045;
            Overlay.RenderTransformOrigin=new Point(.5,.5);
            Overlay.RenderTransform=new ScaleTransform(1/(1-2*inset),1/(1-2*inset));
            CanvasBox.ClipToBounds=true;
            for (int i=0; i<Layer.Mask.Length; ++i)
            {
                overlayPixels[4*i]=255; overlayPixels[4*i+1]=69;
                overlayPixels[4*i+2]=165; overlayPixels[4*i+3]=Layer.Mask[i];
            }
            overlay.WritePixels(new Int32Rect(0,0,SceneLayer.W,SceneLayer.H),overlayPixels,SceneLayer.W*4,0);
        }
        Point MaskPoint(Point p)
        {
            double inset=project.Parallax*.00045;
            return new Point((inset+p.X/CanvasBox.ActualWidth*(1-2*inset))*SceneLayer.W,
                             (inset+p.Y/CanvasBox.ActualHeight*(1-2*inset))*SceneLayer.H);
        }
        void StrokeStart(object s,MouseButtonEventArgs e)
        {
            if (tool==0 || Layer==null || e.ChangedButton!=MouseButton.Left) return;
            Record(); painting=true; CanvasBox.CaptureMouse();
            if (tool==1 && Layer.Mask.All(b=>b==255)) Layer.Fill(0);
            previous=MaskPoint(e.GetPosition(CanvasBox));
            StrokeMove(s,e);
        }
        void StrokeMove(object s,MouseEventArgs e)
        {
            if (project==null || CanvasBox.ActualWidth==0) return;
            var p=e.GetPosition(CanvasBox);
            if (tool==0)
            {
                if (playing) { mx=(float)(2*p.X/CanvasBox.ActualWidth-1); my=(float)(2*p.Y/CanvasBox.ActualHeight-1); }
                return;
            }
            double size=2*Radius.Value*CanvasBox.ActualWidth/SceneLayer.W/(1-project.Parallax*.0009);
            Ring.Width=Ring.Height=size; Ring.Visibility=Visibility.Visible;
            Canvas.SetLeft(Ring,p.X-size/2); Canvas.SetTop(Ring,p.Y-size/2);
            if (!painting) return;
            var end=MaskPoint(p);
            var delta=end-previous;
            int count=Math.Max(1,Math.Min(2048,(int)Math.Ceiling(delta.Length/(Radius.Value*.35))));
            for (int i=1; i<=count; ++i)
            {
                var point = previous+delta*((double)i/count);
                Layer.Dab(point.X,point.Y,Radius.Value,tool==2);
            }
            previous=end;
            ShowMask();
        }
        void StrokeEnd(object s,MouseButtonEventArgs e) { if (painting) CanvasBox.ReleaseMouseCapture(); }
        void StrokeLost(object s,MouseEventArgs e) { if (painting) { painting=false; UpdateScene(); } }
        void Leave(object s,MouseEventArgs e) { Ring.Visibility=Visibility.Collapsed; if (playing) mx=my=0; }
    }
}
