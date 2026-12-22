using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lunarion
{
    public partial class Studio
    {
        internal Window AccessDialog()
        {
            var panel=new StackPanel { Margin=new Thickness(24,8,24,20) };
            var root=new DockPanel { LastChildFill=true };
            var dlg=new Window { Owner=this,Title="Настройки для пользователя",Width=520,
                Height=Math.Min(720,SystemParameters.WorkArea.Height*.88),Background=(Brush)FindResource("Panel"),
                Foreground=Brushes.White,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,FontSize=14,
                Content=new Border { BorderThickness=new Thickness(1),BorderBrush=(Brush)FindResource("Line"),Child=root } };
            var header=new StackPanel { Margin=new Thickness(24,22,24,6) };
            header.Children.Add(new TextBlock { Text="Настройки для пользователя",FontSize=21,FontWeight=FontWeights.SemiBold });
            header.Children.Add(new TextBlock { Text="Выберите свойства сцены, доступные в библиотеке. Сохраните проект после правок.",
                Style=(Style)FindResource("Small"),Margin=new Thickness(0,8,0,10) });
            DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
            var footer=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(16) };
            var ok=new Button { Content="Готово",Style=(Style)FindResource("Primary") };
            footer.Children.Add(new Button { Content="Отмена",IsCancel=true,Margin=new Thickness(0,0,12,0) });
            footer.Children.Add(ok);
            DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
            root.Children.Add(new ScrollViewer { Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            int global=project.Global;
            var layers=project.Copy().Layers;
            void Option(string label,bool current,Action<bool> set)
            {
                var line=new DockPanel {Margin=new Thickness(0,6,0,6)};
                var box=new CheckBox { IsChecked=current,Style=(Style)FindResource("Switch"),ToolTip=label };
                box.Click+=(s,e)=>set(box.IsChecked==true);
                DockPanel.SetDock(box,Dock.Right);line.Children.Add(box);
                line.Children.Add(new TextBlock { Text=label,VerticalAlignment=VerticalAlignment.Center });
                panel.Children.Add(line);
            }
            string[] groups={"Параллакс","Палитра неоновой сцены","Высота гор и свечение","Звёзды и полосы на солнце"};
            for (int i=0;i<(project.Neon?4:1);++i)
            {
                int flag=1<<i;
                Option(groups[i],(global&flag)!=0,on=>global=on ? global|flag : global&~flag);
            }
            string[] options={"Видимость","Интенсивность","Скорость","Плотность","Направление","Цвет"};
            for(int i=layers.Count-1;i>=0;--i)
            {
                var l=layers[i];
                panel.Children.Add(new Border { Style=(Style)FindResource("Rule") });
                panel.Children.Add(new TextBlock { Text=l.Name+"   ·   Название в библиотеке",Foreground=Accent,FontWeight=FontWeights.SemiBold });
                var nameBox=new TextBox { Text=string.IsNullOrEmpty(l.Label) ? l.Name : l.Label,MaxLength=48,
                    Background=Background,Foreground=Brushes.White,CaretBrush=Brushes.White,Padding=new Thickness(9),
                    BorderBrush=(Brush)FindResource("Line"),Margin=new Thickness(0,9,0,8) };
                nameBox.TextChanged+=(s,e)=>l.Label=nameBox.Text.Trim();
                panel.Children.Add(nameBox);
                for(int j=0;j<options.Length;++j)
                {
                    int flag=1<<j;
                    Option(options[j],(l.Exposed&flag)!=0,on=>l.Exposed=on ? l.Exposed|flag : l.Exposed&~flag);
                }
            }
            ok.Click+=(s,e)=>{
                Record();
                project.Global=global; project.Layers=layers;
                Refresh(); dlg.DialogResult=true;
            };
            return dlg;
        }
        void Publish(object sender,RoutedEventArgs e)
        {
            if(project==null) return;
            bool resume=playing;
            SetPlaying(false);
            AccessDialog().ShowDialog();
            if(resume) SetPlaying(true);
        }
    }
}
