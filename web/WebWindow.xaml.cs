using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace Lunarion
{
    public partial class WebWindow : Window
    {
        readonly Package package;
        readonly Session player;
        readonly bool standalone;
        bool full,paused;
        WindowState restore;
        internal WebWindow(Package source,Session session,bool preview,Studio builder=null)
        {
            InitializeComponent();
            package=source; player=session; standalone=preview;
            Title="Lunarion · "+package.Name;
            Heading.Text=package.Name; Credit.Text=package.Author;
            Width=Math.Min(Width,SystemParameters.WorkArea.Width*.94);
            Height=Math.Min(Height,SystemParameters.WorkArea.Height*.94);
            Viewport.Content=player.Surface;
            Stage.SizeChanged+=(s,e)=>Fit();
            StateChanged+=(s,e)=>{
                Frame.Margin=!full && WindowState==WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness();
                player.PauseRequested=paused || WindowState==WindowState.Minimized;
            };
            InitStudio(builder);
            Build();
            if(preview) Expand(null,null);
        }
        void Fit()
        {
            PresetLabel.Visibility=Stage.ActualWidth<485 ? Visibility.Collapsed : Visibility.Visible;
            double w=Math.Max(1,Math.Min(Stage.ActualWidth,(Stage.ActualHeight-120)*16/9));
            Viewport.Width=full ? double.NaN : w;
            Viewport.Height=full ? double.NaN : w*9/16;
        }
        void Build()
        {
            Fields.Children.Clear();
            if(section!=null) BuildSection();
            foreach(var pair in package.Options)
            {
                var opt=pair.Value;
                if(section!=null && opt.Group!=section) continue;
                string key=pair.Key;
                if(studio?.Picture.Length>0 && (key=="sky" || key=="horizon")) continue;
                object val=package.Values[key];
                var line=new DockPanel { Margin=new Thickness(0,12,0,7) };
                var name=new TextBlock {Text=opt.Label,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
                void Change(object v) {package.Values[key]=v;custom=changed=true;player.Refresh();}
                FrameworkElement control;
                Slider slider=null;
                if(opt.Type=="boolean")
                {
                    var toggle=new CheckBox {IsChecked=(bool)val,Style=(Style)FindResource("Switch")};
                    toggle.Click+=(s,e)=>Change(toggle.IsChecked==true);
                    control=toggle;
                }
                else if(opt.Type=="color")
                {
                    var chip=new Button {Width=52,Height=26,BorderBrush=(Brush)FindResource("Line"),
                        Background=new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)val))};
                    chip.Click+=(s,e)=>{
                        using(var picker=new System.Windows.Forms.ColorDialog { FullOpen=true,
                            Color=System.Drawing.ColorTranslator.FromHtml((string)package.Values[key]) })
                        {
                            if(picker.ShowDialog()!=System.Windows.Forms.DialogResult.OK) return;
                            var c=picker.Color;
                            chip.Background=new SolidColorBrush(Color.FromRgb(c.R,c.G,c.B));
                            Change($"#{c.R:X2}{c.G:X2}{c.B:X2}");
                        }
                    };
                    control=chip;
                }
                else
                {
                    var number=new TextBlock {Text=val.ToString(),Foreground=(Brush)FindResource("Lav")};
                    slider=new Slider {Minimum=opt.Min,Maximum=opt.Max,Value=(int)val,IsMoveToPointEnabled=true,IsSnapToTickEnabled=true};
                    slider.ValueChanged+=(s,e)=>{int n=(int)slider.Value;number.Text=n.ToString();Change(n);};
                    control=number;
                }
                DockPanel.SetDock(control,Dock.Right);
                line.Children.Add(control);line.Children.Add(name);Fields.Children.Add(line);
                if(slider!=null) Fields.Children.Add(slider);
            }
            void Hint(string text)=>Fields.Children.Add(new TextBlock {Text=text,Style=(Style)FindResource("Small"),Margin=new Thickness(0,17,0,0)});
            if(package.Options.Count==0) Hint("Автор страницы не добавил настраиваемых свойств.");
            if(package.Audio && (section==null || section=="Музыка")) Hint("Спектр системного звука · 26 полос");
            if(package.Mouse) Hint("Сцена реагирует на положение курсора.");
        }
        internal void Ready() => SaveButton.IsEnabled=package.Options.Count>0;
        void Minimize(object s,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
        void Maximize(object s,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        void Expand(object s,RoutedEventArgs e)
        {
            if(!full) restore=WindowState;
            full=!full;
            Header.Visibility=Sidebar.Visibility=Caption.Visibility=Tools.Visibility=full ? Visibility.Collapsed : Visibility.Visible;
            if(studio!=null) Presets.Visibility=full ? Visibility.Collapsed : Visibility.Visible;
            Stage.Margin=full ? new Thickness() : new Thickness(22,0,22,0);
            Grid.SetRow(Viewport,full?0:1);Grid.SetRowSpan(Viewport,full?3:1);
            ResizeMode=full ? ResizeMode.NoResize : ResizeMode.CanResize;
            WindowState=full ? WindowState.Maximized : restore;
            Frame.Margin=!full && WindowState==WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness();
            Fit();
        }
        void Keys(object sender,KeyEventArgs e)
        {
            if(saving){e.Handled=true;return;}
            if(studio!=null && e.Key==Key.S && Keyboard.Modifiers==ModifierKeys.Control && SaveButton.IsEnabled) Save(sender,e);
            else if(e.Key==Key.Escape) { if(full && !standalone) Expand(null,null); else Close(); }
            else if(e.Key==Key.Space) Toggle(null,null);
            else if(e.Key==Key.F11 && !standalone) Expand(null,null);
            else return;
            e.Handled=true;
        }
        void Toggle(object s,RoutedEventArgs e)
        {
            paused=!paused; player.PauseRequested=paused;
            Pause.Content=paused ? "Продолжить" : "Пауза";
        }
        void Reset(object s,RoutedEventArgs e)
        {
            if(studio!=null) {SetPreset(0);return;}
            package.Reset();Build();player.Refresh();
        }
        async void Save(object s,RoutedEventArgs e)
        {
            if(studio!=null){await SaveDesign();return;}
            try {package.Save();Close();}
            catch(Exception ex) {Note.Text=ex.Message;}
        }
        void Exit(object s,RoutedEventArgs e)=>Close();
    }
}
