using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lunarion
{
    public partial class Personalize
    {
        Brush Resource(string key)=>(Brush)FindResource(key);
        Brush Accent=>Resource("Lav");
        static Brush Swatch(int c)=>new SolidColorBrush(Color.FromRgb((byte)(c>>16),(byte)(c>>8),(byte)c));
        Button ActionButton(string label,Action click)
        {
            var b=new Button {Content=label,Style=(Style)FindResource("Field"),Padding=new Thickness(8,5,8,5),FontSize=13};
            b.Click+=(s,e)=>click();
            return b;
        }
        void InitPages()
        {
            var tabs=new[]{"Сцена","Цвет","Эффекты","Виджеты"};
            page=project==null ? 1 : 0;
            for(int i=page;i<tabs.Length;i++)
            {
                int id=i;
                var b=ActionButton(tabs[i],()=>{page=id;Build();Scroll.ScrollToTop();});
                b.Padding=new Thickness(7,4,7,4); b.Tag=i;
                b.Height=33; b.BorderThickness=new Thickness(0);
                Tabs.Children.Add(b);
            }
            Build();
        }
        void Build()
        {
            listening=false;
            SetBrush(0); Controls.Children.Clear();
            foreach(Button b in Tabs.Children)
            {
                b.Background=(int)b.Tag==page ? new SolidColorBrush(Color.FromRgb(69,48,105)) : Brushes.Transparent;
                b.Foreground=(int)b.Tag==page ? Brushes.White : Resource("Muted");
            }
            switch(page)
            {
                case 0:ScenePage();break;
                case 1:ColorPage();break;
                case 2:EffectsPage();break;
                case 3:WidgetPage();break;
            }
            listening=true;
        }
        void Heading(string label)
        {
            if(Controls.Children.Count>0) Controls.Children.Add(new Border {Height=1,Background=Resource("Line"),Margin=new Thickness(0,14,0,4)});
            Controls.Children.Add(new TextBlock {Text=label,FontWeight=FontWeights.SemiBold,FontSize=16,Margin=new Thickness(0,12,0,9)});
        }
        void Help(string label)=>Controls.Children.Add(new TextBlock {Text=label,Style=(Style)FindResource("Small"),Margin=new Thickness(0,7,0,4)});
        void Row(string text,FrameworkElement element)
        {
            var row=new DockPanel {Margin=new Thickness(0,5,0,5)};
            DockPanel.SetDock(element,Dock.Right);
            row.Children.Add(element);
            row.Children.Add(new TextBlock {Text=text,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=text});
            Controls.Children.Add(row);
        }
        void Range(string text,int value,int lo,int hi,Action<int> put,string unit="%")
        {
            string Format(int v)=>unit=="×" ? (v/100.0).ToString("0.00")+"×" : v+unit;
            var number=new TextBlock {Text=Format(value),Foreground=Accent};
            Row(text,number);
            var slider=new Slider {Minimum=lo,Maximum=hi,Value=value,ToolTip=text,Margin=new Thickness(0,0,0,2)};
            slider.ValueChanged+=(s,e)=>{int v=(int)slider.Value;number.Text=Format(v);put(v);Changed();};
            Controls.Children.Add(slider);
        }
        void Range(string text,Field key,int lo,int hi,string unit="%")=>Range(text,current[key],lo,hi,n=>current[key]=n,unit);
        void Toggle(string label,bool value,Action<bool> put)
        {
            var box=new CheckBox {IsChecked=value,Style=(Style)FindResource("Switch"),ToolTip=label};
            box.Click+=(s,e)=>{put(box.IsChecked==true);Changed();};Row(label,box);
        }
        void Toggle(string text,Field key)=>Toggle(text,current[key]!=0,b=>current[key]=b?1:0);
        void Choice(string label,Field key,string[] values)
        {
            var b=ActionButton(values[current[key]]+"  ▾",()=>{});
            b.Click+=(s,e)=>{
                var menu=new ContextMenu {Style=(Style)FindResource("Choices"),PlacementTarget=b,Placement=PlacementMode.Bottom};
                for(int i=0;i<values.Length;i++)
                {
                    int id=i;
                    Item(menu,values[i],()=>{current[key]=id;b.Content=values[id]+"  ▾";Changed();});
                }
                menu.IsOpen=true;
            };
            Row(label,b);
        }
        void ColorRow(string label,int value,Action<int> set)
        {
            var hex=new TextBlock {Foreground=Resource("Muted"),FontFamily=new FontFamily("Consolas"),FontSize=12,VerticalAlignment=VerticalAlignment.Center};
            var chip=new Button {Width=42,Height=25,BorderBrush=Resource("Line"),ToolTip="Выбрать цвет"};
            void Paint(int c) {hex.Text=c<0 ? "Исходный" : "#"+c.ToString("X6");chip.Background=c<0 ? Resource("Line") : Swatch(c);}
            Paint(value);
            var panel=new StackPanel {Orientation=Orientation.Horizontal};
            hex.Margin=new Thickness(0,0,9,0); panel.Children.Add(hex);panel.Children.Add(chip);
            chip.Click+=(s,e)=>Pick(chip,value,v=>{value=v;Paint(v);set(v);Changed();});
            Row(label,panel);
        }
        void Pick(Button anchor,int original,Action<int> put)
        {
            var body=new StackPanel {Width=246,Margin=new Thickness(15)};
            var popup=new Popup {Child=new Border {Child=body,Background=Resource("Panel"),BorderBrush=Accent,
                BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10)},PlacementTarget=anchor,
                Placement=PlacementMode.Left,AllowsTransparency=true,StaysOpen=false};
            int rgb=original<0 ? 0xffffff : original;
            bool updating=false;
            var text=new TextBox {FontSize=15,MaxLength=7,Foreground=Brushes.White,CaretBrush=Brushes.White,Background=Background,Padding=new Thickness(9)};
            var sample=new Border {Height=36,CornerRadius=new CornerRadius(7),Margin=new Thickness(0,0,0,10)};
            var channels=new Slider[3];
            void Sync(bool changeText)
            {
                updating=true;
                for(int i=0;i<3;i++) channels[i].Value=(rgb>>(16-i*8))&255;
                if(changeText) text.Text="#"+rgb.ToString("X6");
                sample.Background=Swatch(rgb); updating=false;
            }
            body.Children.Add(sample);body.Children.Add(text);
            var chips=new UniformGrid {Columns=8,Margin=new Thickness(0,10,0,10)};
            foreach(int c in new[]{0xff4b7e,0xff9638,0xffdf49,0x6cf7bc,0x49acff,0xab72ff,0xffffff,0x090921})
            {
                var option=new Button {Height=26,Background=Swatch(c),Margin=new Thickness(1)};
                option.Click+=(s,e)=>{rgb=c;Sync(true);put(c);}; chips.Children.Add(option);
            }
            body.Children.Add(chips);
            text.TextChanged+=(s,e)=>{
                string str=text.Text.TrimStart('#');
                if(!updating && str.Length==6 && int.TryParse(str,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out int c))
                {rgb=c;Sync(false);put(c);}
            };
            for(int i=0;i<3;i++)
            {
                int shift=16-i*8;
                var slider=new Slider {Minimum=0,Maximum=255};
                channels[i]=slider;
                slider.ValueChanged+=(s,e)=>{
                    if(updating) return;
                    rgb=(rgb&~(255<<shift))|((int)slider.Value<<shift);Sync(true);put(rgb);
                };
                body.Children.Add(new TextBlock {Text=new[]{"Красный","Зелёный","Синий"}[i],Foreground=Resource("Muted")});
                body.Children.Add(slider);
            }
            var buttons=new UniformGrid {Columns=2,Margin=new Thickness(0,10,0,0)};
            buttons.Children.Add(ActionButton("Отмена",()=>{put(original);popup.IsOpen=false;}));
            buttons.Children.Add(ActionButton("Готово",()=>popup.IsOpen=false));
            body.Children.Add(buttons);Sync(true);popup.IsOpen=true;
        }
        void ScenePage()
        {
            if(project.Neon)
            {
                if((project.Global&2)!=0) Palette();
                if((project.Global&4)!=0)
                {
                    Heading("Ландшафт");
                    Range("Высота гор",Field.Mountain,0,200);
                    Range("Свечение солнца",Field.Glow,0,100);
                }
                if((project.Global&8)!=0)
                {
                    Toggle("Звёзды",Field.Stars);Toggle("Полосы на солнце",Field.Bands);
                }
            }
            for(int index=project.Layers.Count-1;index>=0;index--)
            {
                var layer=project.Layers[index]; var opt=current.Layers[index];
                int flags=layer.Exposed;
                if(flags==0) continue;
                Heading(string.IsNullOrWhiteSpace(layer.Label) ? layer.Name : layer.Label);
                if((flags&1)!=0) Toggle("Показывать",opt[0]==-1 ? layer.Visible : opt[0]==1,v=>opt[0]=v?1:0);
                if((flags&32)!=0) ColorRow("Цвет",opt[5],v=>opt[5]=v);
                if((flags&2)!=0) Range("Интенсивность",opt[1],0,200,v=>opt[1]=v);
                if((flags&4)!=0) Range("Скорость",opt[2]<0 ? layer.Speed : opt[2],10,300,v=>opt[2]=v,"×");
                if((flags&8)!=0) Range("Плотность",opt[3]<0 ? layer.Density : opt[3],1,100,v=>opt[3]=v);
                if((flags&16)!=0) Range("Направление",opt[4]>90 ? layer.Angle : opt[4],-90,90,v=>opt[4]=v,"°");
            }
            if((project.Global&1)!=0)
            {
                Heading("Камера");
                Range("Параллакс",current[Field.Depth]<0 ? project.Parallax : current[Field.Depth],0,100,v=>current[Field.Depth]=v);
            }
            if(Controls.Children.Count==0) Help("Автор оставил только общие настройки обоев.");
        }
        static readonly int[][] Palettes={
            new[]{0xfff77c,0xff337b,0x00b3ff,0x56abff,0xf42cae,0x8664ff},
            new[]{0xfff583,0xff524b,0xff8a19,0x53ddff,0xffb929,0x54dcff},
            new[]{0xc7f9ff,0xa261ff,0x534bfb,0xba9fff,0x20edde,0x407aff}};
        readonly BitmapSource[] samples=new BitmapSource[3];
        void SetPalette(int id)
        {
            Array.Copy(Palettes[id],0,current.Values,(int)Field.SunTop,6);
            Build();Changed();
        }
        void Palette()
        {
            Heading("Готовые варианты");
            var row=new UniformGrid {Columns=3};
            for(int i=0;i<3;i++)
            {
                int id=i;
                if(samples[i]==null)
                {
                    var style=new Variant();
                    Array.Copy(Palettes[i],0,style.Values,(int)Field.SunTop,6);
                    view.Apply(style);view.Draw(0);
                    samples[i]=new TransformedBitmap(view.Image.Clone(),new ScaleTransform(.28,.28));
                    samples[i].Freeze();
                }
                var panel=new StackPanel();
                panel.Children.Add(new Image {Source=samples[i],Stretch=Stretch.Uniform});
                panel.Children.Add(new TextBlock {Text=new[]{"Сумерки","Янтарь","Полюс"}[i],TextAlignment=TextAlignment.Center,FontSize=12,Margin=new Thickness(0,4,0,1)});
                bool match=Palettes[i].SequenceEqual(current.Values.Skip((int)Field.SunTop).Take(6));
                var button=new Button {Content=panel,Padding=new Thickness(3),Margin=new Thickness(2),HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    Background=match ? new SolidColorBrush(Color.FromRgb(62,44,92)) : Brushes.Transparent,BorderBrush=match ? Accent : Resource("Line")};
                button.Click+=(s,e)=>SetPalette(id);
                row.Children.Add(button);
            }
            Controls.Children.Add(row);
            view.Apply(current); Draw();
            Heading("Палитра");
            string[] labels={"Солнце сверху","Солнце снизу","Горизонт","Гребни гор","Сетка вблизи","Сетка вдали"};
            for(int i=0;i<6;i++)
            {
                int k=(int)Field.SunTop+i;
                ColorRow(labels[i],current.Values[k],n=>{current.Values[k]=n;foreach(Button b in row.Children){b.Background=Brushes.Transparent;b.BorderBrush=Resource("Line");}});
            }
        }
        void ColorPage()
        {
            Heading("Изображение");
            Choice("Фильтр",Field.Filter,new[]{"Без фильтра","Чёрно-белый","Закат","Лёд","Неон"});
            Range("Яркость",Field.Brightness,-100,100);
            Range("Контрастность",Field.Contrast,0,200);
            Range("Насыщенность",Field.Saturation,0,200);
            Range("Температура",Field.Warmth,-100,100);
            Range("Оттенок",Field.Hue,-180,180,"°");
            Range("Размытие",Field.Blur,0,100);
            Heading("Кадрирование");
            Range("Масштаб",Field.Zoom,100,250);
            Range("По горизонтали",Field.PanX,-100,100);
            Range("По вертикали",Field.PanY,-100,100);
            Help("Увеличьте масштаб, чтобы сдвигать кадр. Маска для цвета доступна в разделе «Эффекты».");
        }
        void EffectsPage()
        {
            Heading("Движение");
            Range("Скорость",Field.Rate,25,250,"×");
            Toggle("Свет за курсором",Field.Cursor);
            Heading("Погода");
            Range("Дождь",Field.Rain,0,100);
            Range("Снег",Field.Snow,0,100);
            Range("Туман",Field.Fog,0,100);
            Heading("Область цвета и погоды");
            MaskControls();
        }
        void WidgetPage()
        {
            Heading("Время и звук");
            Toggle("Часы",Field.Clock);Toggle("Дата",Field.Date);
            Toggle("Спектр музыки",current[Field.Meter]!=0,on=>{
                current[Field.Meter]=on?1:0;
                Build();
            });
            if(current[Field.Meter]!=0)
            {
                Range("Чувствительность",current.Sensitivity,25,300,v=>current.Sensitivity=v);
                Range("Акцент на басе",current.Bass,0,250,v=>current.Bass=v);
                Range("Время спада",current.DecayMs,35,300,v=>current.DecayMs=v," мс");
                Help("Бас в центре, высокие частоты по краям. Уменьшите время спада, чтобы лучше видеть отдельные удары.");
            }
            Help("Звук с устройства воспроизведения Windows по умолчанию. Микрофон не используется.");
            Heading("Надпись");
            var text=new TextBox {MaxLength=80,Text=current.Text,Background=Background,Padding=new Thickness(10),
                Foreground=Brushes.White,CaretBrush=Brushes.White,BorderBrush=Resource("Line"),ToolTip="Текст на обоях"};
            text.TextChanged+=(s,e)=>{current.Text=text.Text;Changed();};Controls.Children.Add(text);
            ColorRow("Цвет текста",current[Field.TextColor],v=>current[Field.TextColor]=v);
            Choice("Положение",Field.Position,new[]{"Сверху","По центру","Ниже центра","Снизу"});
            Range("Размер",Field.Size,40,200);
            Heading("Изображение поверх обоев");
            var buttons=new UniformGrid {Columns=2};
            buttons.Children.Add(ActionButton("Выбрать…",SelectBadge));
            buttons.Children.Add(ActionButton("Убрать",()=>{current.Badge=Array.Empty<byte>();current.Width=current.Height=0;Changed();}));
            Controls.Children.Add(buttons);
            Help("Логотип или стикер появится справа внизу. Поддерживается прозрачность PNG.");
        }
    }
}
