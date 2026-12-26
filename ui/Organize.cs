using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Lunarion
{
    public partial class Library
    {
        Shelf currentShelf;
        string kind, history;
        bool InShelf => section == "Collections" || section == "Playlists";
        bool Playlists => section == "Playlists";
        string Recent() => Registry.GetValue(PreferencesKey, "History", "") as string ?? "";

        IEnumerable<Entry> Source()
        {
            if (section == "History")
            {
                history = Recent();
                return history.Split('\n').Select(catalog.Find).Where(x => x != null).Distinct();
            }
            if (!InShelf) return catalog.Items;
            return currentShelf?.Entries(catalog) ?? Enumerable.Empty<Entry>();
        }

        sealed class Choices : ContextMenu
        {
            public Choices(UIElement owner, bool mouse = false)
            {
                PlacementTarget = owner;
                Placement = mouse ? PlacementMode.MousePoint : PlacementMode.Bottom;
                MaxHeight = Math.Min(480, SystemParameters.WorkArea.Height * .78);
                MaxWidth = 420;
                MinWidth = 180;
                Style = (Style)Application.Current.FindResource("Choices");
            }
            public void Add(string text, Action action, bool enabled = true)
            {
                var item = new MenuItem { Header = text, IsEnabled = enabled, Style = (Style)Application.Current.FindResource("Choice") };
                item.Click += (s,e) => { IsOpen = false; action(); };
                Items.Add(item);
            }
        }

        string Prompt(string caption, string initial)
        {
            var panel = new StackPanel { Margin = new Thickness(24) };
            var dialog = new Window { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
                Width = 386, SizeToContent = SizeToContent.Height, Background = (Brush)FindResource("Panel"),
                Foreground = Brushes.White, FontSize = 14, Content = new Border { BorderBrush = (Brush)FindResource("Line"),
                    BorderThickness = new Thickness(1), Child = panel } };
            panel.Children.Add(new TextBlock { Text = caption, FontSize = 18, FontWeight = FontWeights.SemiBold });
            var input = new TextBox { Text = initial, Padding = new Thickness(10,8,10,8), MaxLength = 70,
                Background = Background, Foreground = Brushes.White, CaretBrush = Brushes.White,
                Margin = new Thickness(0,16,0,20), BorderBrush = (Brush)FindResource("Lav") };
            panel.Children.Add(input);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(new Button { IsCancel = true, Content = "Отмена", Margin = new Thickness(0,0,10,0) });
            var accept = new Button { Content = "Сохранить", Style = (Style)FindResource("Primary"), IsDefault = true };
            accept.Click += (s,e) => { if (!string.IsNullOrWhiteSpace(input.Text)) dialog.DialogResult = true; };
            actions.Children.Add(accept);
            panel.Children.Add(actions);
            dialog.Loaded += (s,e) => { input.Focus(); input.SelectAll(); };
            return dialog.ShowDialog() == true ? input.Text.Trim() : null;
        }

        void ApplyFilterStyle()
        {
            Filter.ToolTip = kind ?? "Тип обоев";
            Filter.Background = kind == null ? (Brush)FindResource("Panel") : Selection;
        }
        void FilterItems(object sender, RoutedEventArgs e)
        {
            var menu = new Choices(Filter);
            foreach (var type in new[] { null, "Видео", "Изображение", "GIF", "Сцена", "HTML" })
                menu.Add((type == kind ? "✓  " : "") + (type ?? "Все типы"), () =>
                {
                    kind = type; ApplyFilterStyle(); Scroller.ScrollToTop(); Rebuild();
                });
            menu.IsOpen = true;
        }

        void UpdateShelf()
        {
            ShelfTools.Visibility = ShowIf(InShelf);
            if (!InShelf) return;
            if (currentShelf == null || currentShelf.Playlist != Playlists || !catalog.Shelves.Contains(currentShelf))
                currentShelf = catalog.Shelves.FirstOrDefault(x => x.Playlist == Playlists);
            Manage.IsEnabled = currentShelf != null;
            ShelfLabel.Text = currentShelf == null ? (Playlists ? "Создать плейлист…" : "Создать коллекцию…")
                : currentShelf.Name + (Playlists ? $"   ·   {currentShelf.Seconds} с" : "") + "    ▾";
            RunList.Visibility = ShowIf(Playlists);
        }

        void ChooseShelf(object sender, RoutedEventArgs e)
        {
            if (currentShelf == null) { NewShelf(sender,e); return; }
            var menu = new Choices(ShelfName);
            foreach (var group in catalog.Shelves.Where(x => x.Playlist == Playlists))
                menu.Add((group == currentShelf ? "✓  " : "") + group.Name, () =>
                {
                    currentShelf = group; OpenSection(section);
                });
            menu.IsOpen = true;
        }

        void CreateShelf(bool playlist, Entry entry)
        {
            string name = Prompt(playlist ? "Новый плейлист" : "Новая коллекция", "");
            if (name == null) return;
            var shelf = new Shelf { Name = name, Playlist = playlist };
            if (catalog.Shelves.Any(x => x.Playlist == playlist && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            { Notify("Такое название уже занято."); return; }
            if (entry != null) shelf.Files.Add(entry.FileName);
            catalog.Shelves.Add(shelf);
            if (!Save()) return;
            if (entry == null || InShelf)
            {
                currentShelf = shelf;
                OpenSection(playlist ? "Playlists" : "Collections");
            }
            else Notify($"Добавлено в «{name}»");
        }

        void NewShelf(object sender, RoutedEventArgs e) => CreateShelf(Playlists, null);
        void ManageShelf(object sender, RoutedEventArgs e)
        {
            var shelf = currentShelf;
            if (shelf == null) return;
            var menu = new Choices(Manage);
            menu.Add("Переименовать…", () =>
            {
                var name = Prompt("Название", shelf.Name);
                if (name == null) return;
                if (catalog.Shelves.Any(x => x != shelf && x.Playlist == shelf.Playlist &&
                    x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { Notify("Такое название уже занято."); return; }
                shelf.Name = name; Save(); UpdateShelf();
            });
            if (shelf.Playlist)
                menu.Add("Интервал смены…", () =>
                {
                    var value = Prompt("Интервал в секундах", shelf.Seconds.ToString());
                    if (value == null) return;
                    if (!int.TryParse(value, out int seconds) || seconds < 10 || seconds > 86400)
                    { Notify("Задайте от 10 до 86 400 секунд."); return; }
                    shelf.Seconds = seconds; Save(); UpdateShelf(); Edited(shelf);
                });
            menu.Add("Добавить обои из библиотеки", () => MembershipMenu(shelf));
            menu.Add(Playlists ? "Удалить плейлист" : "Удалить коллекцию", () =>
            {
                catalog.Shelves.Remove(shelf); Save(); OpenSection(section);
                Notify($"Список «{shelf.Name}» удалён", () =>
                {
                    catalog.Shelves.Add(shelf); currentShelf = shelf; Save(); OpenSection(section);
                });
            });
            menu.IsOpen = true;
        }

        void Edited(Shelf shelf)
        {
            if (shelf.Playlist && status.HasFlag(Status.Cycling))
                Notify("Чтобы применить изменения, перезапустите плейлист.");
        }

        void MembershipMenu(Shelf shelf)
        {
            var menu = new Choices(Manage);
            foreach (var entry in catalog.Items)
                menu.Add((shelf.Files.Contains(entry.FileName) ? "✓  " : "") + entry.Title, () => Link(shelf,entry));
            menu.IsOpen = true;
        }
        void Link(Shelf shelf, Entry entry)
        {
            bool removed = shelf.Files.Remove(entry.FileName);
            if (!removed) shelf.Files.Add(entry.FileName);
            if (Save()) Notify((removed ? "Убрано из «" : "Добавлено в «") + shelf.Name + "»");
            if (currentShelf == shelf && InShelf) Rebuild();
            Edited(shelf);
        }
        void GroupMenu(UIElement target, Entry entry)
        {
            var menu = new Choices(target);
            menu.Add("+   Новая коллекция", () => CreateShelf(false,entry));
            menu.Add("+   Новый плейлист", () => CreateShelf(true,entry));
            foreach (var shelf in catalog.Shelves.OrderBy(x => x.Playlist))
                menu.Add((shelf.Files.Contains(entry.FileName) ? "✓  " : "") +
                         (shelf.Playlist ? "Плейлист  ·  " : "Коллекция  ·  ") + shelf.Name, () => Link(shelf,entry));
            menu.IsOpen = true;
        }
        void AddToList(object sender, RoutedEventArgs e)
        {
            if (selected != null) GroupMenu((UIElement)sender,selected);
        }
        void MoveEntry(Entry item, int offset)
        {
            var list = currentShelf.Files;
            int index = list.IndexOf(item.FileName);
            if (index < 0 || index + offset < 0 || index + offset >= list.Count) return;
            list.RemoveAt(index); list.Insert(index + offset,item.FileName);
            Save(); Rebuild(); Edited(currentShelf);
        }
        void TileMenu(Tile tile)
        {
            var item = tile.Item;
            var menu = new Choices(tile, true);
            menu.Add("Применить", () => { SelectItem(item, false); Apply(this,null); });
            menu.Add("Настроить обои", () => { SelectItem(item,false); CustomizeClick(this,null); });
            if (item.IsStill || item.IsScene)
                menu.Add(item.IsStill ? "Оживить изображение" : "Редактировать сцену", () => { SelectItem(item,false); Editor(this,null); });
            menu.Add("На весь экран", () => { SelectItem(item, false); FullPreview(this,null); });
            menu.Add(item.Favorite ? "Убрать из избранного" : "В избранное", () => Favorite(item));
            menu.Add("В коллекцию или плейлист…", () => GroupMenu(tile,item));
            if (InShelf && currentShelf != null)
            {
                menu.Add("Убрать из этого списка", () => Link(currentShelf,item));
                if (Playlists && !alphabetical)
                {
                    int i = currentShelf.Files.IndexOf(item.FileName);
                    menu.Add("Переместить выше", () => MoveEntry(item,-1), i > 0);
                    menu.Add("Переместить ниже", () => MoveEntry(item,1), i < currentShelf.Files.Count-1);
                }
            }
            menu.Add("Переименовать…", () =>
            {
                var name = Prompt("Название в библиотеке", item.Title);
                if (name == null) return;
                item.Alias = name; item.Changed(); Save(); Rebuild();
            });
            menu.Add("Открыть папку", () => { SelectItem(item,false); Reveal(this,null); });
            if (!item.Bundled) menu.Add("Убрать из библиотеки", () => { SelectItem(item,false); Remove(this,null); });
            menu.IsOpen = true;
        }
        async void Cycle(object sender, RoutedEventArgs e)
        {
            if (status.HasFlag(Status.Cycling))
            {
                await SendAction(ActionId.StopPlaylist);
                return;
            }
            if (currentShelf == null) { CreateShelf(true,null); return; }
            var files = currentShelf.Entries(catalog).Select(x => x.FullPath).Where(System.IO.File.Exists).ToArray();
            if (files.Length < 2) { Notify("Для запуска нужны хотя бы два доступных файла."); return; }
            StopMovie();
            if (await SendAction(ActionId.Playlist, currentShelf.Seconds + "\n" + string.Join("\n", files)))
                Notify($"Запущен плейлист «{currentShelf.Name}»");
        }
    }
}
