using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lunarion
{
    public partial class Library
    {
        readonly Dictionary<string, bool> rules = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool writingPrefs;
        int seconds = 10;
        string profile = "Balance";

        void ReadControls()
        {
            int Value(string key, int value) => Registry.GetValue(PreferencesKey, key, value) as int? ?? value;
            Unload.IsChecked = Value("UnloadFullscreen", 1) != 0;
            MaxPause.IsChecked = Value("PauseMaximized", 0) != 0;
            Battery.IsChecked = Value("PauseBattery", 0) != 0;
            seconds = Value("DelaySeconds", 10);
            if (seconds < 1 || seconds > 300) seconds = 10;
            var mode = Registry.GetValue(PreferencesKey, "Profile", "Balance") as string;
            profile = mode == "Eco" && Unload.IsChecked == true && seconds == 3 && MaxPause.IsChecked == true && Battery.IsChecked == true
                ? "Eco" : mode == "Balance" && seconds == 10 && Unload.IsChecked == true && MaxPause.IsChecked == false && Battery.IsChecked == false
                ? "Balance" : mode == "Quality" && Unload.IsChecked == false && MaxPause.IsChecked == false && Battery.IsChecked == false
                ? "Quality" : "Custom";
            rules.Clear();
            var text = Registry.GetValue(PreferencesKey, "Rules", "") as string ?? "";
            foreach (var line in text.Split('\n'))
                if (line.Length > 1 && line.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    rules[line.Substring(1)] = line[0] == '+';
            ShowProfile();
            RenderRules();
        }

        void ShowProfile()
        {
            foreach (var b in Profiles.Children.OfType<Button>())
                b.Background = (string)b.Tag == profile ? Selection : (Brush)FindResource("Panel");
            Delay.Content = $"{seconds} с    ▾";
            Delay.IsEnabled = Unload.IsChecked == true;
            ProfileHint.Text = profile == "Eco" ? "Пауза под развёрнутыми окнами и на батарее. Выгрузка через 3 с после перекрытия экрана."
                : profile == "Balance" ? "Пауза при полноэкранном окне и выгрузка через 10 с."
                : profile == "Quality" ? "Полноэкранное окно ставит обои на паузу. Плеер остаётся в памяти для быстрого возврата."
                : "Настройте правила ниже. Изменения сохраняются автоматически.";
        }

        async void WriteRules()
        {
            ShowProfile();
            if (smoke) return;
            writingPrefs = true;
            try
            {
                using (var prefs = Registry.CurrentUser.CreateSubKey(@"Software\Lunarion"))
                {
                    prefs.SetValue("UnloadFullscreen", Unload.IsChecked == true ? 1 : 0);
                    prefs.SetValue("PauseMaximized", MaxPause.IsChecked == true ? 1 : 0);
                    prefs.SetValue("PauseBattery", Battery.IsChecked == true ? 1 : 0);
                    prefs.SetValue("DelaySeconds", seconds);
                    prefs.SetValue("Profile", profile);
                    prefs.SetValue("Rules", string.Join("\n", rules.Select(x => (x.Value ? "+" : "-") + x.Key)));
                }
                await SendAction(ActionId.Reload);
            }
            catch (Exception ex) { Notify("Не удалось сохранить правила. " + ex.Message); ReadControls(); }
            finally { writingPrefs = false; }
        }
        void Profile(object sender, RoutedEventArgs e)
        {
            profile = (string)((Button)sender).Tag;
            if (profile != "Custom")
            {
                Battery.IsChecked = MaxPause.IsChecked = profile == "Eco";
                Unload.IsChecked = profile != "Quality";
                seconds = profile == "Eco" ? 3 : 10;
            }
            WriteRules();
        }
        void CustomChanged(object sender, RoutedEventArgs e) { profile = "Custom"; WriteRules(); }
        void DelayClick(object sender, RoutedEventArgs e)
        {
            var menu = new Choices(Delay);
            foreach (int delay in new[] {1,3,5,10,15,30,60,120,300})
                menu.Add((seconds == delay ? "✓   " : "") + delay + " с", () => { seconds = delay; CustomChanged(sender,e); });
            menu.IsOpen = true;
        }
        void AddRule(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Приложение Windows|*.exe", Title = "Выберите EXE игры или программы" };
            if (dialog.ShowDialog(this) != true) return;
            var exe = Path.GetFileName(dialog.FileName);
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
            if (rules.Count >= 100) { Notify("Доступно до 100 правил."); return; }
            rules[exe] = true;
            RenderRules(); WriteRules();
        }
        void RenderRules()
        {
            RuleList.Children.Clear();
            foreach (var key in rules.Keys.OrderBy(s => s))
            {
                var row = new DockPanel { Margin = new Thickness(0,12,0,0) };
                var remove = new Button { Content = "×", ToolTip = "Удалить правило", FontSize = 18 };
                remove.Click += (s,e) => { rules.Remove(key); RenderRules(); WriteRules(); };
                DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
                var mode = new Button { Style = (Style)FindResource("Field"), MinWidth = 145,
                    ToolTip = "Изменить действие", Content = rules[key] ? "Пауза" : "Воспроизводить" };
                mode.Click += (s,e) => { rules[key] = !rules[key]; RenderRules(); WriteRules(); };
                DockPanel.SetDock(mode, Dock.Right); row.Children.Add(mode);
                row.Children.Add(new TextBlock { Text = key, ToolTip = key, TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center });
                RuleList.Children.Add(row);
            }
        }
    }
}
