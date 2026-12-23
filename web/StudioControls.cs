using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lunarion
{
    public partial class WebWindow
    {
        Studio studio;
        string section;
        bool changed,saving,custom;
        internal void InitStudio(Studio builder)
        {
            studio=builder;
            if(studio!=null)
            {
                Title="Lunarion · Конструктор HTML-обоев";
                ModeLabel.Text="Конструктор HTML-обоев";
                PropertiesTitle.Text="Слои сцены";
                Presets.Visibility=Visibility.Visible;
                Heading.Text=studio.Title;
                Credit.Text="Предпросмотр";
                SaveButton.Content=studio.Editing ? "Сохранить копию…" : "Сохранить как…";
                Note.Text="Сохранённые обои появятся в библиотеке. Выберите для них новое имя.";
                Closing+=(s,e)=>{
                    if(saving || (changed && !Confirm("Закрыть конструктор без сохранения?"))) e.Cancel=true;
                };
            }
            if(!package.Designed || package.Options.Count==0) return;
            var groups=package.Options.Values.Select(x=>x.Group).Distinct().ToList();
            if(groups.Count>4 || groups.Any(x=>x.Length==0 || x.Length>8)) return;
            Sidebar.Width=365;
            TabBar.Visibility=Visibility.Visible;
            section=groups[0];
            foreach(string group in groups)
            {
                var tab=new Button { Content=group, Padding=new Thickness(1,7,1,7),FontSize=13 };
                tab.Click+=(s,e)=>{section=group;Build();FieldScroll.ScrollToTop();};
                Tabs.Children.Add(tab);
            }
        }
        bool Confirm(string message)=>MessageBox.Show(this,message,"Lunarion",MessageBoxButton.YesNo,
            MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        void BuildSection()
        {
            foreach(Button tab in Tabs.Children)
                tab.Background=(string)tab.Content==section ? (Brush)FindResource("Violet") : Brushes.Transparent;
            if(studio==null || section!="Фон") return;
            bool hasImage=studio.Picture.Length!=0;
            var picker=new Button { Content=hasImage ? "Заменить изображение…" : "+   Добавить изображение…",
                Style=(Style)FindResource("Field") };
            picker.Click+=(s,e)=>{
                var dialog=new OpenFileDialog { Filter="Изображение|*.jpg;*.jpeg;*.png",Title="Фон сцены" };
                if(dialog.ShowDialog(this)!=true)return;
                try {studio.Import(dialog.FileName);RefreshDesign();}
                catch(Exception ex){Note.Text=ex.Message;}
            };
            Fields.Children.Add(picker);
            if(hasImage)
            {
                var clear=new Button {Content="Вернуть градиент",Foreground=(Brush)FindResource("Lav")};
                clear.Click+=(s,e)=>{studio.RemovePicture();RefreshDesign();};
                Fields.Children.Add(clear);
            }
            else Fields.Children.Add(new TextBlock {Text="PNG или JPG до 8 МиБ",Style=(Style)FindResource("Small"),Margin=new Thickness(0,7,0,3)});
        }
        internal void RefreshDesign()
        {
            custom=changed=true;
            Heading.Text=studio.Title;
            Build();player.Refresh();
        }
        void ChoosePreset(object sender,RoutedEventArgs e)=>SetPreset(int.Parse((string)((Button)sender).Tag));
        void SetPreset(int index)
        {
            if(custom && !Confirm("Заменить текущие настройки и фон выбранным шаблоном?"))return;
            studio.Preset(index);
            section=index==0 ? "Фон" : "Музыка";
            FieldScroll.ScrollToTop();RefreshDesign();custom=false;
        }
        async Task SaveDesign()
        {
            if(saving)return;
            if(player.Paused || player.PauseRequested)
            {
                Note.Text="Возобновите предпросмотр, чтобы сохранить обложку.";
                return;
            }
            var picker=new SaveFileDialog {Title="Сохранить HTML-обои под новым именем",
                Filter="HTML-обои|*.html",FileName=studio.Title+(studio.Editing ? " — копия" : ""),
                DefaultExt=".html",AddExtension=true,OverwritePrompt=false};
            if(picker.ShowDialog(this)!=true)return;
            saving=true;Frame.IsEnabled=false;
            try
            {
                Note.Text="Сохраняем обложку…";
                string saved=studio.Export(picker.FileName,await player.StudioCover());
                changed=false;
                try
                {
                    using(var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))
                        output.WriteLine(saved);
                }catch(IOException) { /* Library has already closed. */ }
            }
            catch(Exception ex){Note.Text=ex.Message;return;}
            finally {saving=false;Frame.IsEnabled=true;}
            Close();
        }
    }
}
