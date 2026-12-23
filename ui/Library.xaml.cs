using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lunarion
{
    public partial class Library : Window
    {
        readonly Catalog catalog;
        readonly bool smoke;
        readonly DispatcherTimer statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        readonly DispatcherTimer previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        readonly List<Tile> cards = new List<Tile>();
        Entry selected;
        IDisposable animation;
        string section = "All";
        bool alphabetical, drawer = true, playing, decoding, closed;
        int columns = 1;
        string active;
        Status status;
        Action undoAction;
        const string PreferencesKey = @"HKEY_CURRENT_USER\Software\Lunarion";
        static Visibility ShowIf(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        static Brush Selection => new LinearGradientBrush(Color.FromRgb(79,54,124), Color.FromRgb(53,39,79), 15);

        internal Library(Catalog data, bool test)
        {
            catalog = data;
            smoke = test;
            InitializeComponent();
            Width = Math.Min(Width, SystemParameters.WorkArea.Width * .94);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height * .93);
            idleTimer.Tick += IdleTick;
            statusTimer.Tick += (s,e) => Sync();
            toastTimer.Tick += (s,e) => { toastTimer.Stop(); Notice.Visibility = Visibility.Collapsed; undoAction = null; };
            previewTimer.Tick += (s,e) => { previewTimer.Stop(); StartMovie(); };
            Loaded += (s,e) =>
            {
                Idle.IsChecked = !smoke && (Registry.GetValue(PreferencesKey,"UnloadLibrary",0) as int?) == 1;
                AutoPreview.IsChecked = !smoke && (Registry.GetValue(PreferencesKey,"AutoPreview",0) as int?) == 1;
                if (!smoke)
                {
                    drawer = Frame.ActualWidth >= 1020;
                    var path = Core.Current;
                    selected = catalog.Add(path);
                    if (selected != null) Save();
                    Sync();
                    statusTimer.Start();
                }
                if (smoke) Sync();
                OpenSection("All");
                if (!smoke) RestoreView();
                if (catalog.Recovered) Notify("Повреждённый список сохранён с расширением .bak");
            };
            Closed += (s,e) => { closed = true; idleTimer.Stop(); EndMeter(); statusTimer.Stop(); toastTimer.Stop(); StopMovie(); };
            Scroller.SizeChanged += (s,e) => LayoutCards();

        }

        void Notify(string text, Action undo = null)
        {
            undoAction = undo;
            NoticeText.Text = text;
            Undo.Visibility = ShowIf(undo != null);
            Notice.Visibility = Visibility.Visible;
            toastTimer.Stop();
            toastTimer.Start();
        }
        void UndoClick(object sender, RoutedEventArgs e)
        {
            var undo = undoAction;
            undoAction = null;
            Notice.Visibility = Visibility.Collapsed;
            undo?.Invoke();
        }
        bool Save()
        {
            try { catalog.Save(); return true; }
            catch (Exception ex) { Notify("Не удалось сохранить библиотеку. " + ex.Message); return false; }
        }

        void Resize(object sender, SizeChangedEventArgs e) { if (IsLoaded) Adapt(); }
        void Adapt()
        {
            bool compact = Frame.ActualWidth < 1280;
            bool overlay = Frame.ActualWidth < 1020;
            NavWidth.Width = new GridLength(compact ? 69 : 200);
            foreach (var b in Navigation.Children.OfType<Button>().Append(Preferences))
            {
                b.Height = Math.Min(43, Math.Max(30, (Frame.ActualHeight-26)/10-4));
                var label = ((StackPanel)b.Content).Children[1];
                label.Visibility = ShowIf(!compact);
                b.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            }
            ScreenText.Visibility = SortText.Visibility = ShowIf(Frame.ActualWidth >= 1120);
            bool opened = drawer && selected != null && section != "Settings";
            Pane.Visibility = ShowIf(opened);
            Drawer.IsEnabled = selected != null;
            Drawer.Background = opened ? Selection : (Brush)FindResource("Panel");
            Grid.SetColumn(Pane, overlay ? 0 : 1);
            Grid.SetColumnSpan(Pane, overlay ? 2 : 1);
            Shade.Visibility = ShowIf(overlay && opened);
            Pane.Width = Frame.ActualWidth >= 1560 ? 364 : 318;
            PreviewBox.Height = (Pane.Width - 34) * 9 / 16;
        }
        void LayoutCards()
        {
            if (Scroller.ActualWidth < 10) return;
            // Reserve the platform scrollbar even before WPF has measured the first row.
            double area = Math.Max(1, Scroller.ActualWidth - Math.Max(20, SystemParameters.VerticalScrollBarWidth + 3));
            columns = Math.Max(1, Math.Min(6, (int)(area / (Frame.ActualWidth < 1480 ? 215 : 275))));
            Tiles.ItemWidth = Math.Floor(area / columns);
            Tiles.ItemHeight = Math.Round((Tiles.ItemWidth - 14) * 9 / 16) + 60;
            LoadVisible();
        }

        void Scrolled(object sender, ScrollChangedEventArgs e) => LoadVisible();
        IEnumerable<Entry> Visible()
        {
            if (drawer && selected != null) yield return selected;
            if (double.IsNaN(Tiles.ItemHeight) || Tiles.ItemHeight <= 0) yield break;
            int start = (int)(Scroller.VerticalOffset / Tiles.ItemHeight) * columns;
            int end = start + (2 + (int)Math.Ceiling(Scroller.ActualHeight / Tiles.ItemHeight)) * columns;
            for (int i = start; i < Math.Min(end, cards.Count); ++i) yield return cards[i].Item;
        }
        async void LoadVisible()
        {
            if (decoding || !IsLoaded) return;
            decoding = true;
            try
            {
                while (!closed && section != "Settings" && WindowState != WindowState.Minimized)
                {
                    var next = Visible().FirstOrDefault(x => !x.Loaded);
                    if (next == null) break;
                    var commit = await Task.Run(next.Decode);
                    if (closed) return;
                    commit();
                    if (catalog.Items.Count(x => x.Cover != null) > 48)
                    {
                        var keep = new HashSet<Entry>(Visible());
                        foreach (var item in catalog.Items.Where(x => x.Cover != null && !keep.Contains(x)).Take(12))
                            item.ForgetCover();
                    }
                }
            }
            finally { decoding = false; }
        }

        void OpenSection(string value)
        {
            StopMovie();
            if (section != value) kind = null;
            section = value;
            UpdateShelf();
            var settings = value == "Settings";
            Body.Visibility = ShowIf(!settings);
            Options.Visibility = ShowIf(settings);
            foreach (var b in Navigation.Children.OfType<Button>().Append(Preferences))
            {
                bool current = (string)b.Tag == value;
                b.Background = current ? Selection : Brushes.Transparent;
                b.BorderBrush = current ? new SolidColorBrush(Color.FromRgb(94,69,136)) : Brushes.Transparent;
                if (current) TitleText.Text = (string)b.ToolTip;
            }
            if (settings) { ReadControls(); Sync(); return; }
            Search.Clear();
            ApplyFilterStyle();
            Scroller.ScrollToTop();
            Rebuild();
        }

        void Rebuild()
        {
            string query = Search.Text.Trim();
            IEnumerable<Entry> list = Source().Where(x => (kind == null || x.Kind == kind)
                && x.Title.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
            if (section == "Favorites") list = list.Where(x => x.Favorite);
            if (section == "Mine") list = list.Where(x => !x.Bundled);
            if (section == "BuiltIn") list = list.Where(x => x.Bundled);
            if (alphabetical) list = list.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase);
            cards.Clear();
            Tiles.Children.Clear();
            foreach (var item in list)
            {
                var tile = new Tile(item);
                tile.Pick.Click += (s,e) => SelectItem(item, true);
                tile.Pick.MouseDoubleClick += (s,e) => { SelectItem(item, true); Apply(s,e); };
                tile.Like.Click += (s,e) => Favorite(item);
                tile.PreviewMouseRightButtonUp += (s,e) => { e.Handled = true; TileMenu(tile); };
                tile.PreviewKeyDown += (s,e) => { if (e.Key == Key.Apps) TileMenu(tile); };
                cards.Add(tile);
                Tiles.Children.Add(tile);
            }
            Empty.Visibility = ShowIf(cards.Count == 0);
            EmptyText.Text = query.Length > 0 || kind != null ? "Нет подходящих обоев" : InShelf
                ? (currentShelf == null ? "Нажмите +, чтобы создать первый список" : "Добавьте обои через правую кнопку мыши в библиотеке")
                : section == "History" ? "Здесь появятся установленные обои" : section == "Favorites"
                ? "Нажмите на сердечко на карточке обоев" : "Перетащите сюда файлы или нажмите «Добавить»";
            var pick = cards.Any(x => x.Item == selected) ? selected : cards.FirstOrDefault()?.Item;
            foreach (var card in cards) card.Highlight(card.Item == pick);
            SelectItem(pick, false);
            LayoutCards();
        }

        void SelectItem(Entry entry, bool reveal)
        {
            if (entry != selected || !reveal) StopMovie();
            if (entry != selected)
            {
                cards.FirstOrDefault(x => x.Item == selected)?.Highlight(false);
                cards.FirstOrDefault(x => x.Item == entry)?.Highlight(true);
            }
            selected = entry;
            if (reveal) drawer = true;
            Pane.DataContext = entry;
            Adapt();
            if (entry == null) return;
            UpdateFavorite();
            WebHint.Visibility=ShowIf(entry.IsWeb);
            PreviewButton.ToolTip=entry.IsWeb ? "Веб-предпросмотр в отдельном окне" : "Предпросмотр";
            bool design=entry.IsWeb && !entry.Bundled && HasStudioMarker(entry.FullPath);
            EditScene.Visibility = ShowIf(entry.IsStill || entry.IsScene || design);
            EditScene.Content = design ? "Открыть в конструкторе" : entry.IsScene ? "Редактировать сцену" : "Оживить изображение";
            bool playable = !entry.IsStill || Variant.Read(entry.FullPath)!=null;
            PreviewButton.Visibility = ShowIf(playable);
            RemoveButton.Visibility = ShowIf(!entry.Bundled);
            LoadVisible();
            if (!entry.IsWeb && playable && drawer && AutoPreview.IsChecked == true && !playing && section != "Settings") previewTimer.Start();
        }
        void UpdateFavorite()
        {
            DetailHeart.Fill = selected.Favorite ? (Brush)FindResource("Lav") : Brushes.Transparent;
            FavoriteText.Text = selected.Favorite ? "Убрать из избранного" : "В избранное";
        }
        void Favorite(Entry entry)
        {
            entry.Favorite = !entry.Favorite;
            entry.Changed();
            Save();
            if (section == "Favorites") Rebuild();
            else if (selected == entry) UpdateFavorite();
        }
        void ToggleFavorite(object sender, RoutedEventArgs e) { if (selected != null) Favorite(selected); }
        void TogglePane(object sender, RoutedEventArgs e)
        {
            drawer = !drawer;
            if (!drawer) StopMovie();
            SelectItem(selected, false);
        }
        void HidePane(object sender, MouseButtonEventArgs e) => TogglePane(sender,e);
        void Navigate(object sender, RoutedEventArgs e) => OpenSection((string)((Button)sender).Tag);
        void SearchChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            Hint.Visibility = ShowIf(Search.Text.Length == 0);
            ClearSearch.Visibility = ShowIf(Search.Text.Length > 0);
            Scroller.ScrollToTop();
            Rebuild();
        }
        void SortItems(object sender, RoutedEventArgs e)
        {
            alphabetical = !alphabetical;
            SortText.Text = alphabetical ? "По названию" : "По умолчанию";
            Sort.ToolTip = SortText.Text;
            Sort.Background = alphabetical ? Selection : (Brush)FindResource("Panel");
            Rebuild();
        }
        void Clear(object sender, RoutedEventArgs e) { Search.Clear(); Search.Focus(); }
        static bool HasStudioMarker(string path)
        {
            // Read only the fixed header. Never execute scripts to classify a project.
            try {
                const string marker="<!doctype html><!-- Lunarion Studio 1 -->";
                using(var input=new StreamReader(path))
                {
                    var prefix=new char[marker.Length];
                    return input.ReadBlock(prefix,0,prefix.Length)==prefix.Length && new string(prefix)==marker;
                }
            } catch {return false;}
        }
        void NewDesign(object sender,RoutedEventArgs e)=>LaunchEditor(true,null);
        void Editor(object sender, RoutedEventArgs e)
        {
            var item=selected;
            if(sender==EditScene && item?.IsWeb==true) LaunchEditor(true,item.FullPath);
            else LaunchEditor(false,item!=null && (item.IsScene || item.IsStill) ? item.FullPath : null);
        }
        void LaunchEditor(bool design,string file)
        {
            StopMovie();
            var exe=design ? "Lunarion.Web.exe" : "Lunarion.Editor.exe";
            var info = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,exe))
            {
                UseShellExecute = false, RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                Arguments = (design ? "--design " : "") + (file == null ? "" : "\"" + file + "\"")
            };
            try
            {
                var editor = Process.Start(info);
                ++editors;
                editor.OutputDataReceived += (s,line) =>
                {
                    string saved = line.Data;
                    if (saved == null) { editor.Dispose(); Dispatcher.BeginInvoke(new Action(() => --editors)); return; }
                    if (!Catalog.ValidPath(saved) || !saved.EndsWith(design ? ".html" : ".lunar",StringComparison.OrdinalIgnoreCase)) return;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (closed || !File.Exists(saved)) return;
                        catalog.Find(saved)?.ForgetCover();
                        ImportPaths(new[] { saved });
                    }));
                };
                editor.BeginOutputReadLine();
            }
            catch (Exception ex) { Notify("Не удалось открыть редактор. " + ex.Message); }
        }

        void Import(object sender, RoutedEventArgs e)
        {
            var picker = new OpenFileDialog { Title = "Добавить обои", Multiselect = true, Filter = "Обои|" + Catalog.Extensions };
            if (picker.ShowDialog(this) == true) ImportPaths(picker.FileNames);
        }
        void DragFiles(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
        void DropFiles(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) ImportPaths(paths);
        }
        void ImportPaths(string[] paths)
        {
            int count = catalog.Items.Count;
            Entry first = null;
            foreach (var path in paths.Reverse())
            {
                var entry = catalog.Add(path);
                if (entry != null) first = entry;
            }
            if (first == null) { Notify("Выберите локальный файл обоев."); return; }
            selected = first;
            kind = null;
            drawer = true;
            OpenSection("All");
            cards.First(x => x.Item == first).BringIntoView();
            var added = catalog.Items.Count - count;
            if (Save()) Notify(added == 0 ? "Обои уже в библиотеке" : $"Добавлено файлов — {added}");
        }
        void Remove(object sender, RoutedEventArgs e)
        {
            var entry = selected;
            if (entry == null || entry.Bundled) return;
            if (entry.FullPath == active) { Notify("Сначала верните фон Windows или примените другие обои."); return; }
            int index = catalog.Items.IndexOf(entry);
            var links = catalog.Shelves.Where(x => x.Files.Contains(entry.FileName))
                .ToDictionary(x => x, x => x.Files.IndexOf(entry.FileName));
            foreach (var group in links.Keys) group.Files.Remove(entry.FileName);
            catalog.Items.Remove(entry);
            Rebuild();
            if (Save()) Notify("Обои убраны из библиотеки", () =>
            {
                if (catalog.Find(entry.FullPath) == null) catalog.Items.Insert(Math.Min(index, catalog.Items.Count), entry);
                foreach (var pair in links)
                    if (!pair.Key.Files.Contains(entry.FileName))
                        pair.Key.Files.Insert(Math.Min(pair.Value, pair.Key.Files.Count), entry.FileName);
                Save(); Rebuild();
            });
        }
        void Reveal(object sender, RoutedEventArgs e)
        {
            if (selected == null || !File.Exists(selected.FullPath)) { Notify("Файл недоступен."); return; }
            try { Process.Start("explorer.exe", "/select,\"" + selected.FullPath + "\"")?.Dispose(); }
            catch (Exception ex) { Notify(ex.Message); }
        }
        void Sync()
        {
            if (closed) return;
            status = Core.State();
            bool connected = status.HasFlag(Status.Connected);
            bool video = status.HasFlag(Status.Video);
            bool ready = status.HasFlag(Status.Ready);
            bool paused = status.HasFlag(Status.Manual);
            bool released = status.HasFlag(Status.Released);
            string path = (ready || released) ? Core.Current : null;
            if (!string.Equals(active, path, StringComparison.OrdinalIgnoreCase))
            {
                active = path;
                if (active != null && catalog.Find(active) == null && catalog.Add(active) != null)
                {
                    Save();
                    if (section != "Settings") Rebuild();
                }
            }
            if (section == "History" && history != Recent()) Rebuild();
            RunList.Content = status.HasFlag(Status.Cycling) ? "Остановить" : "Запустить";
            ActiveName.Text = active == null ? (video ? "Загрузка…" : "Фон Windows")
                : catalog.Find(active)?.Title ?? Path.GetFileNameWithoutExtension(active);
            EngineState.Text = !connected ? "Нет связи с ядром" : status.HasFlag(Status.Failed) ? "Ошибка воспроизведения"
                : !video ? "Обои отключены" : released ? "Плеер выгружен" : paused ? "Пауза вручную"
                : status.HasFlag(Status.Battery) ? "Пауза · батарея" : status.HasFlag(Status.Paused) ? "Автопауза" : ready ? (status.HasFlag(Status.Cycling) ? "Плейлист" : "Воспроизведение") : "Подготовка обоев";
            EngineState.Foreground = ready && !status.HasFlag(Status.Paused)
                ? Brushes.MediumAquamarine : (Brush)FindResource("Muted");
            PauseButton.IsEnabled = video && !released;
            StopButton.IsEnabled = video || status.HasFlag(Status.Failed);
            Monitor.IsEnabled = active != null;
            PauseIcon.Data = (Geometry)FindResource(paused ? "Play" : "Pause");
            PauseButton.ToolTip = paused ? "Продолжить" : "Пауза";
            Startup.IsEnabled = Unload.IsEnabled = connected;
            if (connected && !writingPrefs && section == "Settings" && Unload.IsChecked != status.HasFlag(Status.Unload))
                ReadControls();
            MeasureButton.IsEnabled = ready && !status.HasFlag(Status.Measuring);
            MeasureButton.Content = status.HasFlag(Status.Measuring) ? "Замер…" : "Замерить";
            if (section == "Settings")
            {
                var cmd = Core.Startup;
                Startup.IsChecked = !string.IsNullOrEmpty(cmd);
                StartupLabel.Text = Startup.IsChecked == true && cmd.IndexOf(Core.Exe, StringComparison.OrdinalIgnoreCase) < 0
                    ? "Отключить автозапуск другой копии Lunarion" : "Запускать при входе в Windows";
            }
        }

        async Task<bool> SendAction(ActionId id, string path = null)
        {
            if (smoke) return false;
            try
            {
                if (!Core.State().HasFlag(Status.Connected))
                {
                    Core.Start();
                    for (int i = 0; i < 20 && !closed && !Core.State().HasFlag(Status.Connected); i++) await Task.Delay(120);
                }
                if (closed) return false;
                if (!Core.Command(new WindowInteropHelper(this).Handle, id, path))
                {
                    Notify("Команда недоступна. Проверьте файл и завершите старую копию Lunarion в трее.");
                    Sync();
                    return false;
                }
                await Task.Delay(120);
                Sync();
                return true;
            }
            catch (Exception ex) { Notify("Не удалось связаться с ядром. " + ex.Message); return false; }
        }
        async void Apply(object sender, RoutedEventArgs e)
        {
            if (selected == null || !ApplyButton.IsEnabled) return;
            var path = selected.FullPath;
            if (!File.Exists(path)) { Notify("Файл недоступен. Добавьте его из новой папки."); return; }
            StopMovie();
            var previous = active;
            ApplyButton.IsEnabled = false;
            if (await SendAction(ActionId.Apply, path) && previous != path)
                Notify("Выбраны обои «" + catalog.Find(path)?.Title + "»", async () =>
                    await SendAction(previous == null ? ActionId.Stop : ActionId.Apply, previous));
            ApplyButton.IsEnabled = true;
        }
        void ShowActive(object sender, RoutedEventArgs e)
        {
            var entry = catalog.Find(active);
            if (entry == null) return;
            selected = entry; kind = null; drawer = true;
            OpenSection("All");
            cards.First(x => x.Item == entry).BringIntoView();
        }
        async void PauseDesktop(object sender, RoutedEventArgs e) => await SendAction(ActionId.Pause);
        async void StopDesktop(object sender, RoutedEventArgs e) => await SendAction(ActionId.Stop);
        async void ChangeStartup(object sender, RoutedEventArgs e) => await SendAction(ActionId.Startup);
        async void MeasureClick(object sender, RoutedEventArgs e)
        {
            if (await SendAction(ActionId.Report)) Notify("Замер начался. Отчёт откроется отдельным окном.");
        }
        void ChangePreview(object sender, RoutedEventArgs e)
        {
            if (smoke) return;
            try { Registry.SetValue(PreferencesKey, "AutoPreview", AutoPreview.IsChecked == true ? 1 : 0); }
            catch (Exception ex) { Notify(ex.Message); }
        }
        void OpenWeb(bool fullscreen)
        {
            try
            {
                using(var child=Process.Start(new ProcessStartInfo(
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Lunarion.Web.exe")) {
                    Arguments=(fullscreen ? "--preview " : "--settings ")+"\""+selected.FullPath+"\"",
                    UseShellExecute=false
                })) {}
            }
            catch(Exception ex) {Notify("Не удалось запустить Lunarion.Web. "+ex.Message);}
        }
        void CustomizeClick(object sender, RoutedEventArgs e)
        {
            StopMovie();
            if (selected==null || !File.Exists(selected.FullPath)) { Notify("Файл недоступен."); return; }
            if(selected.IsWeb) {OpenWeb(false);return;}
            try
            {
                var dialog = new Personalize(selected) { Owner=this };
                if (dialog.ShowDialog()!=true) return;
                selected.ForgetCover();
                SelectItem(selected,false);
                Notify("Настройки сохранены");
            }
            catch (Exception ex) { Notify("Не удалось настроить обои. "+ex.Message); }
        }
        void StopMovie()
        {
            previewTimer.Stop();
            if (!playing) return;
            playing = false;
            animation?.Dispose();
            animation = null;
            Movie.Close();
            Movie.Source = null;
            Movie.Visibility = Visibility.Collapsed;
            PreviewIcon.Data = (Geometry)FindResource("Play");
            PreviewButton.HorizontalAlignment = HorizontalAlignment.Center;
            PreviewButton.VerticalAlignment = VerticalAlignment.Center;
            PreviewButton.Margin = new Thickness(0);
            PreviewButton.ToolTip = "Предпросмотр";
        }
        void StartMovie()
        {
            if (selected == null || closed || !drawer || section == "Settings" || WindowState == WindowState.Minimized) return;
            if (!File.Exists(selected.FullPath)) { Notify("Файл недоступен."); return; }
            if(selected.IsWeb) {OpenWeb(false);return;}
            playing = true;
            if (selected.IsScene || Variant.Read(selected.FullPath)!=null)
            {
                try { animation = new ScenePreview(GifFrame,selected.FullPath,384); }
                catch { StopMovie(); Notify("Не удалось открыть сцену."); return; }
            }
            else if (selected.IsGif)
            {
                try { animation = new GifPreview(GifFrame, selected.FullPath); }
                catch { StopMovie(); Notify("Не удалось открыть GIF."); return; }
            }
            else
            {
                Movie.Visibility = Visibility.Visible;
                Movie.Source = new Uri(selected.FullPath, UriKind.Absolute);
                Movie.Play();
            }
            PreviewIcon.Data = (Geometry)FindResource("Pause");
            PreviewButton.HorizontalAlignment = HorizontalAlignment.Left;
            PreviewButton.VerticalAlignment = VerticalAlignment.Bottom;
            PreviewButton.Margin = new Thickness(6);
            PreviewButton.ToolTip = "Остановить предпросмотр";
        }
        void PlayPreview(object sender, RoutedEventArgs e) { previewTimer.Stop(); if (playing) StopMovie(); else StartMovie(); }
        void Loop(object sender, RoutedEventArgs e)
        {
            if (!playing) return;
            Movie.Position = TimeSpan.Zero;
            Movie.Play();
        }
        void MovieFailed(object sender, ExceptionRoutedEventArgs e)
        {
            if (playing) { StopMovie(); Notify("Предпросмотр недоступен. Проверьте поддержку видео в Windows."); }
        }
        void FullPreview(object sender, RoutedEventArgs e)
        {
            if (selected == null || !File.Exists(selected.FullPath)) { Notify("Файл недоступен."); return; }
            StopMovie();
            if(selected.IsWeb) {OpenWeb(true);return;}
            var player = new MediaElement { IsMuted = true, LoadedBehavior = MediaState.Manual, Stretch = Stretch.Uniform };
            var view = new Window { Owner = this, Background = Brushes.Black, WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize, WindowState = WindowState.Maximized, Content = player, ShowInTaskbar = false };
            view.KeyDown += (s,k) => { if (k.Key == Key.Escape || k.Key == Key.Space) view.Close(); };
            view.MouseLeftButtonDown += (s,k) => view.Close();
            view.Deactivated += (s,k) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (view.IsVisible && !view.IsActive) view.Close();
            }));
            var entry = selected;
            IDisposable fullGif = null;
            view.Closed += (s,k) => { fullGif?.Dispose(); player.Close(); };
            player.MediaEnded += (s,k) => { player.Position = TimeSpan.Zero; player.Play(); };
            player.MediaFailed += (s,k) => { if (view.IsVisible) view.Close(); Notify("Предпросмотр недоступен."); };
            bool styled = entry.IsScene || Variant.Read(entry.FullPath)!=null;
            if (entry.IsStill || entry.IsGif || styled)
            {
                var image = new Image { Stretch = Stretch.Uniform };
                view.Content = image;
                try
                {
                    if (styled) fullGif = new ScenePreview(image,entry.FullPath,1280);
                    else if (entry.IsGif) fullGif = new GifPreview(image, entry.FullPath);
                    else image.Source = Entry.LoadStill(entry.FullPath, 0, out _, out _);
                }
                catch { Notify("Не удалось открыть изображение."); return; }
            }
            else view.Loaded += (s,k) => { player.Source = new Uri(entry.FullPath); player.Play(); };
            view.ShowDialog();
        }

        void Keys(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) { Import(sender,e); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
            {
                if (section == "Settings") OpenSection("All");
                Search.Focus(); Search.SelectAll(); e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if (section == "Settings") OpenSection("All");
                else if (Search.Text.Length > 0) Search.Clear();
                else if (drawer) TogglePane(sender,e);
                e.Handled = true;
            }
            else if (!Search.IsKeyboardFocused && section != "Settings" && selected != null &&
                     (e.Key == Key.Space || e.Key == Key.Enter) &&
                     (cards.Any(x => x.Pick.IsKeyboardFocused) || !(Keyboard.FocusedElement is Button)))
            {
                var focused = cards.FirstOrDefault(x => x.Pick.IsKeyboardFocused);
                if (focused != null && focused.Item != selected) SelectItem(focused.Item, true);
                if (e.Key == Key.Space) FullPreview(sender,e); else Apply(sender,e);
                e.Handled = true;
            }
        }
        void Minimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
        void Maximize(object sender, RoutedEventArgs e)
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        }
        void StateChange(object sender, EventArgs e)
        {
            idleTimer.Stop();
            Frame.Margin = WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
            if (WindowState == WindowState.Minimized)
            {
                StopMovie();
                statusTimer.Stop();
                if (!smoke && Idle.IsChecked==true) idleTimer.Start();
            }
            else if (IsLoaded && !smoke) { statusTimer.Start(); Sync(); LoadVisible(); }
        }
        void Dismiss(object sender, RoutedEventArgs e) => Close();
    }
}
