using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lunarion
{
    public partial class Personalize : Window
    {
        readonly Entry entry;
        readonly Project project;
        readonly SceneView view;
        readonly Stopwatch clock=new Stopwatch();
        readonly DispatcherTimer debounce=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(55)};
        readonly DispatcherTimer render=new DispatcherTimer(DispatcherPriority.Background);
        readonly bool testing;
        readonly DateTime revision;
        Variant current;
        bool compare, expanded, playing, sent, finished, listening;
        int page;
        float mouseX,mouseY;
        bool Live => !testing && string.Equals(Core.Current,entry.FullPath,StringComparison.OrdinalIgnoreCase) &&
            Core.State().HasFlag(Status.Ready);
        internal Personalize(Entry item,bool test=false)
        {
            InitializeComponent();
            testing=test; entry=item;
            revision=File.GetLastWriteTimeUtc(entry.FullPath);
            current=Variant.Read(entry.FullPath) ?? new Variant();
            if(entry.IsScene) project=Project.Read(entry.FullPath);
            TitleText.Text=entry.Title;
            Title="Lunarion · Свойства · "+entry.Title;
            Width=Math.Min(Width,SystemParameters.WorkArea.Width*.95);
            Height=Math.Min(Height,SystemParameters.WorkArea.Height*.94);
            view=new SceneView(entry.FullPath,Math.Min(960,(int)(Width*.55)/16*16),current);
            FrameImage.Source=view.Image;
            render.Interval=TimeSpan.FromMilliseconds(1000.0/Math.Min(30,view.Fps));
            render.Tick+=(s,e)=>Draw();
            debounce.Tick+=(s,e)=>RefreshPreview();
            Loaded+=(s,e)=>{
                InitPages();
                SetPlaying(!test);
                State.Text=Live ? "●   На рабочем столе" : "●   Предпросмотр";
                Note.Text=Live ? "Изменения видны на рабочем столе. «Отмена» вернёт прежний вид." :
                    "Настройки сохранятся отдельно. Для установки выберите «Применить» в библиотеке.";
            };
            Closed+=(s,e)=>{
                debounce.Stop(); render.Stop();
                if(!finished && sent) Send(null);
                view.Dispose();
            };
            StateChanged+=(s,e)=>{
                Frame.Margin=WindowState==WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness();
                view.Listen(playing && WindowState!=WindowState.Minimized);
                if(WindowState==WindowState.Minimized) render.Stop();
                else if(playing) render.Start();
            };
            Stage.SizeChanged+=(s,e)=>Fit();
        }
        void Resize(object s,SizeChangedEventArgs e)
        {
            if(Sidebar==null) return;
            Sidebar.Width=Math.Max(312,Math.Min(410,Frame.ActualWidth*.29));
            Stage.Margin=new Thickness(Frame.ActualWidth<970 ? 10 : 23,12,Frame.ActualWidth<970 ? 10 : 23,12);
            TitleText.FontSize=Frame.ActualWidth<970 ? 18 : 25;
            Fit();
        }
        void Fit()
        {
            double w=Math.Max(2,Math.Min(Stage.ActualWidth,(Stage.ActualHeight-165)*16/9));
            Surround.Width=w; Surround.Height=w*9/16;
        }
        void Minimize(object s,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
        void Maximize(object s,RoutedEventArgs e)
        {
            if(WindowState==WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        }
        void Expand(object s,RoutedEventArgs e)
        {
            expanded=!expanded;
            Sidebar.Visibility=expanded ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumnSpan(Stage,expanded ? 2 : 1);
        }
        void Keys(object s,KeyEventArgs e)
        {
            if(e.Key==Key.Escape)
            {
                if(expanded) Expand(s,e);
                else if(brush!=0) SetBrush(0);
                else Close();
                e.Handled=true;
            }
            if(e.Key==Key.Space && !(Keyboard.FocusedElement is TextBox))
            {
                Play(s,e); e.Handled=true;
            }
        }
        void Play(object s,RoutedEventArgs e)=>SetPlaying(!playing);
        void SetPlaying(bool run)
        {
            if(run) SetBrush(0);
            playing=run;
            view.Listen(run && WindowState!=WindowState.Minimized);
            if(run) {clock.Start();render.Start();}
            else {clock.Stop();render.Stop();}
            PauseIcon.Data=(Geometry)FindResource(run ? "Pause" : "Play");
        }
        void Draw()
        {
            try {view.Draw(clock.Elapsed.TotalSeconds,mouseX,mouseY);}
            catch(Exception ex) {SetPlaying(false); Note.Text="Не удалось вывести кадр. "+ex.Message;}
        }
        bool Send(Variant look)
        {
            if(testing) return false;
            try
            {
                // The controller accepts commands only from the matching library process.
                return Core.Appearance(new WindowInteropHelper(Owner).Handle,entry.FullPath,look);
            }
            catch {return false;}
        }
        void Changed()
        {
            if(!listening) return;
            if(compare) EndComparison();
            Message.Text="Есть изменения";
            if(!debounce.IsEnabled) debounce.Start();
        }
        void RefreshPreview()
        {
            debounce.Stop();
            try
            {
                var look=compare ? new Variant() : current;
                view.Apply(look);
                Draw();
                if(Live)
                {
                    bool ok=Send(look);
                    sent|=ok;
                    State.Text=ok ? "●   На рабочем столе" : "●   Предпросмотр";
                    if(!ok) Note.Text="Проверьте версию ядра. Изменения доступны в предпросмотре.";
                }
            }
            catch(Exception ex) {Note.Text=ex.Message;}
        }
        void EndComparison()
        {
            compare=false; Badge.Visibility=Visibility.Collapsed;
            Original.Content="Оригинал";Original.ClearValue(BackgroundProperty);
        }
        void Compare(object s,RoutedEventArgs e)
        {
            SetBrush(0);
            if(compare) EndComparison();
            else
            {
                compare=true; Badge.Visibility=Visibility.Visible;
                Original.Content="Мой вариант";Original.Background=Resource("Violet");
            }
            RefreshPreview();
        }
        void Reset(object s,RoutedEventArgs e)
        {
            current=new Variant();
            Build(); Changed();
        }
        void Cancel(object s,RoutedEventArgs e)=>Close();
        bool Write(int slot)
        {
            try
            {
                if(!File.Exists(entry.FullPath) || revision!=File.GetLastWriteTimeUtc(entry.FullPath))
                    throw new IOException("Файл изменился. Закройте окно и выберите обои заново.");
                current.Save(entry.FullPath,slot);
                return true;
            }
            catch(Exception ex) {Note.Text=ex.Message;return false;}
        }
        void Save(object s,RoutedEventArgs e)
        {
            if(!Write(0)) return;
            debounce.Stop();
            if((sent || Live) && !Send(null)) MessageBox.Show(this,"Настройки сохранены. Для обновления фона примените обои повторно.","Lunarion");
            finished=true; DialogResult=true;
        }
        void Presets(object s,RoutedEventArgs e)
        {
            var menu=new ContextMenu {Style=(Style)FindResource("Choices"),PlacementTarget=Slots,Placement=PlacementMode.Top};
            for(int i=1;i<=3;i++)
            {
                int slot=i;
                bool exists=Variant.Read(entry.FullPath,slot)!=null;
                if(exists) Item(menu,"Открыть вариант "+i,()=>{
                    current=Variant.Read(entry.FullPath,slot) ?? new Variant(); Build();Changed();
                });
                Item(menu,(exists ? "Заменить вариант " : "Записать вариант ")+i,()=>{
                    if(exists && MessageBox.Show(this,"Заменить вариант "+slot+"?","Lunarion",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
                    if(Write(slot)) Message.Text="Записан вариант "+slot;
                });
            }
            menu.IsOpen=true;
        }
        void Item(ContextMenu menu,string text,Action click)
        {
            var item=new MenuItem {Header=text,Style=(Style)FindResource("Choice")};
            item.Click+=(s,e)=>click();menu.Items.Add(item);
        }
    }
}
