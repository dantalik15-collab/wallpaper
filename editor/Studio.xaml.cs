using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lunarion
{
    public partial class Studio : Window
    {
        static readonly string[] ColorsByKind = { "#676781","#578AFF","#85CFF9","#8B78BC","#9B68F6","#DD905B","#4F9DAD" };
        static Brush ColorOf(int kind) => (Brush)new BrushConverter().ConvertFromString(ColorsByKind[kind]);
        Brush Accent => (Brush)FindResource("Lav");
        static Visibility ShowIf(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
        static readonly Brush FocusBrush = new SolidColorBrush(Color.FromRgb(65,46,99));
        readonly List<Project> past = new List<Project>(), future = new List<Project>();
        readonly Stopwatch clock = new Stopwatch();
        Project project;
        SceneView view;
        string file, name;
        int index = -1, tool;
        bool writing, dirty, painting, pending, playing, compact, timeline = true, subscribed;
        double position;
        float mx, my;
        long frame = -1;
        Slider drag;
        SceneLayer Layer => index >= 0 && index < project.Layers.Count ? project.Layers[index] : null;
        double Seconds => playing ? (position+clock.Elapsed.TotalSeconds)%project.Duration : position;
        int KeyTime => Math.Min(9999,(int)Math.Round(position/project.Duration*10000));

        public Studio()
        {
            InitializeComponent();
            EnableProject(false);
            Width = Math.Min(Width,SystemParameters.WorkArea.Width*.95);
            Height = Math.Min(Height,SystemParameters.WorkArea.Height*.94);
            foreach (var slider in new[] { Alpha, Speed, Density, Angle, Depth })
            {
                slider.PreviewMouseLeftButtonDown += (s,e) => { drag = null; };
                slider.LostMouseCapture += (s,e) => drag = null;
                slider.PreviewMouseLeftButtonUp += (s,e) => drag = null;
            }
            StateChanged += (s,e) =>
            {
                Frame.Margin = WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
                Listen();
            };
            Closing += (s,e) => { if (!Confirm()) e.Cancel = true; };
            Closed += (s,e) => { CompositionTarget.Rendering -= Render; view?.Dispose(); };
        }
        void Minimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        void Maximize(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        void Dismiss(object s, RoutedEventArgs e) => Close();
        void Error(Exception ex) => MessageBox.Show(this,ex.Message,"Lunarion · Редактор",MessageBoxButton.OK,MessageBoxImage.Error);

        internal async Task Start(string path)
        {
            Frame.IsEnabled = false;
            Info.Text = "Подготовка сцены…";
            try
            {
                if (path != null) LoadPath(path);
                else
                {
                    var p = Project.FromImage(await Task.Run(Entry.SampleFrame));
                    var lake = SceneLayer.Make(6);
                    var mist = SceneLayer.Make(3);
                    var sky = SceneLayer.Make(4);
                    mist.Opacity = 30;
                    mist.Keys.Add(0,15); mist.Keys.Add(5000,50);
                    sky.Density = 80;
                    for (int i=0; i<lake.Mask.Length; i++)
                    {
                        double y = (i/SceneLayer.W)/(double)SceneLayer.H, x = i%SceneLayer.W/(double)SceneLayer.W;
                        sky.Mask[i] = (byte)(255*Math.Max(0,Math.Min(1,(.42-y)*9)));
                        mist.Mask[i] = (byte)(255*Math.Exp(-Math.Pow((y-.62)*7,2)));
                        lake.Mask[i] = (byte)(255*Math.Max(0,Math.Min(1,(y-.765-(x>.70 ? .09 : 0))*32)));
                    }
                    p.Layers.AddRange(new[] {lake,mist,sky});
                    LoadProject(p,null,"Лунное озеро");
                }
            }
            catch (Exception ex)
            {
                if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") throw;
                Error(ex);
                if (project == null) Info.Text = "Откройте изображение или проект .lunar";
            }
            finally { Frame.IsEnabled = true; }
        }
        void LoadPath(string path)
        {
            bool saved = string.Equals(Path.GetExtension(path),".lunar",StringComparison.OrdinalIgnoreCase);
            var p = saved ? Project.Read(path) : Project.FromImage(Entry.LoadStill(path,3840,out _,out _));
            LoadProject(p,saved ? path : null,Path.GetFileNameWithoutExtension(path));
        }
        void EnableProject(bool on)
        {
            foreach (UIElement element in Frame.Children)
                if (Grid.GetRow(element)>=2) element.IsEnabled=on;
            if (!on) Back.IsEnabled=Forward.IsEnabled=false;
        }
        void LoadProject(Project p, string path, string title)
        {
            var next = new SceneView(p,p.Neon ? 1024 : Math.Min(p.Width,1024));
            view?.Dispose();
            view = next;
            project = p; name = title; file = path;
            EnableProject(true);
            previewPhoto = null; Display.Source = view.Image;
            position = 0; mx = my = 0; frame = -1;
            past.Clear(); future.Clear();
            dirty = false;
            index = project.Layers.Count-1;
            SetTool(0);
            Refresh();
            SetPlaying(true);
        }
        void Caption()
        {
            ProjectName.Text = name + (dirty ? "  •" : "");
            Title = "Lunarion · " + ProjectName.Text;
            Back.IsEnabled = past.Count>0;
            Forward.IsEnabled = future.Count>0;
        }
        bool Confirm()
        {
            if (!dirty) return true;
            var result = MessageBox.Show(this,"Сохранить изменения в проекте «"+name+"»?","Lunarion",
                MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
            return result == MessageBoxResult.No || (result == MessageBoxResult.Yes && Store(false));
        }
        async void Demo(object s,RoutedEventArgs e) { if (Confirm()) await Start(null); }
        const string Images = "Изображения|*.jpg;*.jpeg;*.png;*.webp";
        async void Open(object s,RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Сцены и изображения|*.lunar;*.jpg;*.jpeg;*.png;*.webp|Проекты Lunarion|*.lunar|"+Images };
            if (dlg.ShowDialog(this)==true && Confirm()) await Start(dlg.FileName);
        }
        async void Dropped(object s,DragEventArgs e)
        {
            if (Frame.IsEnabled && e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length>0 && Confirm())
                await Start(paths[0]);
        }
        void Replace(object s,RoutedEventArgs e)
        {
            if (project==null) return;
            var dlg = new OpenFileDialog { Filter = Images };
            if (dlg.ShowDialog(this)!=true) return;
            try
            {
                var image = Project.FromImage(Entry.LoadStill(dlg.FileName,3840,out _,out _));
                image.Layers = project.Layers; image.Fps = project.Fps;
                image.Global=project.Global; image.Parallax = project.Parallax; image.Duration = project.Duration;
                var next = new SceneView(image,Math.Min(image.Width,1024));
                Record();
                project = image; view.Dispose(); view = next; previewPhoto = null; Display.Source = view.Image;
                Refresh();
            }
            catch (Exception ex) { Error(ex); }
        }
        void Save(object s,RoutedEventArgs e) => Store(false);
        void SaveAs(object s,RoutedEventArgs e) => Store(true);
        bool Store(bool copy)
        {
            if (project==null) return false;
            try
            {
                string path = file;
                if(path!=null && string.Equals(Path.GetDirectoryName(path),Catalog.Samples,StringComparison.OrdinalIgnoreCase))
                    copy=true;
                if (copy || path==null)
                {
                    var dlg = new SaveFileDialog { FileName = name, Filter = "Сцена Lunarion|*.lunar", DefaultExt = ".lunar" };
                    if (dlg.ShowDialog(this)!=true) return false;
                    path = dlg.FileName;
                    if(string.Equals(path,Path.Combine(Catalog.Samples,"Neon.lunar"),StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Сохраните свою копию отдельно от встроенной сцены.");
                }
                if (!path.EndsWith(".lunar",StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\"))
                    throw new InvalidDataException("Выберите локальный файл с расширением .lunar.");
                project.Save(path);
                name = Path.GetFileNameWithoutExtension(path);
                file = path;
                dirty = false;
                Caption();
                Info.Text = "Сохранено  ·  "+path;
                // The launching library may already have exited.
                try
                {
                    using (var writer = new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))
                        writer.WriteLine(path);
                }
                catch (IOException) { }
                return true;
            }
            catch (Exception ex) { Error(ex); return false; }
        }
        async void Apply(object s,RoutedEventArgs e)
        {
            if (project==null || ((dirty || file==null) && !Store(false))) return;
            var button = (Button)s;
            button.IsEnabled = false;
            try
            {
                Core.Start();
                for (int i=0; i<35 && !Core.State().HasFlag(Status.Connected); i++) await Task.Delay(100);
                if (!Core.Command(new WindowInteropHelper(this).Handle,ActionId.Apply,file))
                    throw new InvalidOperationException("Нет связи с ядром. Завершите старую версию Lunarion через трей.");
                Info.Text = "Сцена отправлена на рабочий стол";
                SetPlaying(false);
            }
            catch (Exception ex) { Error(ex); }
            finally { button.IsEnabled = true; }
        }

        void Record()
        {
            past.Add(project.Copy());
            while (past.Count>20 || past.Select(p=>p.Photo).Distinct().Sum(x=>(long)x.Length)>67108864)
                past.RemoveAt(0);
            future.Clear();
            dirty = true;
            Caption();
        }
        void Restore(List<Project> from,List<Project> to)
        {
            if (from.Count==0 || painting) return;
            var next = from.Last();
            if (next.Photo!=project.Photo)
            {
                var replacement = new SceneView(next,next.Neon ? 1024 : Math.Min(next.Width,1024));
                view.Dispose(); view = replacement; previewPhoto = null; Display.Source = view.Image;
            }
            to.Add(project);
            project = next; from.RemoveAt(from.Count-1);
            index = Math.Min(index,project.Layers.Count-1);
            if (index<0 && project.Layers.Count>0) index=0;
            position %= project.Duration;
            dirty = true;
            SetTool(0); Refresh();
        }
        void Undo(object s,RoutedEventArgs e) => Restore(past,future);
        void Redo(object s,RoutedEventArgs e) => Restore(future,past);

        void Resize(object sender,SizeChangedEventArgs e)
        {
            if (TrackSpace==null) return;
            var w = Frame.ActualWidth;
            bool isCompact = w<1050;
            if (compact!=isCompact)
            {
                compact = isCompact;
                LeftPane.Visibility = ShowIf(!compact);
                RightPane.Visibility = Visibility.Visible;
            }
            LeftPane.Width = Math.Max(175,Math.Min(280,w*.17));
            RightPane.Width = Math.Max(222,Math.Min(340,w*.20));
            LabelWidth.Width = new GridLength(LeftPane.Width);
            AccessTitle.Visibility=ShowIf(w>=1100);
            DemoButton.Visibility = ShowIf(w>=890);
            Radius.Width = compact ? 64 : 102;
            TrackSpace.Height = new GridLength(timeline ? Math.Min(188,Math.Max(76,Frame.ActualHeight*.17)) : 0);
        }
        void ToggleLeft(object s,RoutedEventArgs e)
        {
            LeftPane.Visibility = ShowIf(LeftPane.Visibility!=Visibility.Visible);
            if (compact && LeftPane.Visibility==Visibility.Visible) RightPane.Visibility=Visibility.Collapsed;
        }
        void ToggleRight(object s,RoutedEventArgs e)
        {
            RightPane.Visibility = ShowIf(RightPane.Visibility!=Visibility.Visible);
            if (compact && RightPane.Visibility==Visibility.Visible) LeftPane.Visibility=Visibility.Collapsed;
        }
        void ToggleTimeline(object s,RoutedEventArgs e) { timeline = !timeline; Resize(null,null); }
        void Fit(object s,SizeChangedEventArgs e)
        {
            if (CanvasBox==null) return;
            double w = Math.Min(Viewport.ActualWidth,Viewport.ActualHeight*16/9);
            CanvasBox.Width = w; CanvasBox.Height = w*9/16;
        }

        void Listen()
        {
            bool on = playing && WindowState!=WindowState.Minimized;
            if (on==subscribed) return;
            if (on) CompositionTarget.Rendering += Render;
            else CompositionTarget.Rendering -= Render;
            subscribed = on;
        }
        void SetPlaying(bool on)
        {
            if (project==null) return;
            if (on && tool!=0) SetTool(0);
            if (playing && !on) position = Seconds;
            playing = on;
            clock.Restart();
            PlayIcon.Data = (Geometry)FindResource(on ? "Pause" : "Play");
            Listen();
            TimeText(Seconds);
            DeleteKey.IsEnabled = !playing && Layer?.Keys.ContainsKey(KeyTime)==true;
        }
        void Render(object s,EventArgs e)
        {
            double seconds = Seconds;
            long next = (long)(seconds*project.Fps);
            if (next==frame && !pending) return;
            frame = next;
            Draw(seconds);
        }
        void Draw(double seconds)
        {
            if (project==null) return;
            try
            {
                if (pending) { view.Update(project); pending = false; }
                view.Draw(seconds,mx,my);
                TimeText(seconds);
            }
            catch (Exception ex) { SetPlaying(false); Info.Text = "Ошибка Direct3D  ·  "+ex.Message; }
        }
        void UpdateScene()
        {
            pending = true;
            if (!playing) Draw(position);
        }
        void Play(object s,RoutedEventArgs e) => SetPlaying(!playing);
        void Rewind(object s,RoutedEventArgs e) { if (project!=null) Seek(0); }
        void Keys(object s,KeyEventArgs e)
        {
            if (!Frame.IsEnabled || painting) return;
            if ((Keyboard.Modifiers & ModifierKeys.Control)!=0)
            {
                if (e.Key==Key.O) Open(s,e);
                else if (e.Key==Key.S) Store((Keyboard.Modifiers & ModifierKeys.Shift)!=0);
                else if (e.Key==Key.Z) Undo(s,e);
                else if (e.Key==Key.Y) Redo(s,e);
                else return;
            }
            else if (project==null) return;
            else if (e.Key==Key.Space) Play(s,e);
            else if (e.Key==Key.B) SetTool(1);
            else if (e.Key==Key.E) SetTool(2);
            else if (e.Key==Key.V || e.Key==Key.Escape) SetTool(0);
            else if (e.Key==Key.K) Keyframe(s,e);
            else return;
            e.Handled = true;
        }
    }
}
