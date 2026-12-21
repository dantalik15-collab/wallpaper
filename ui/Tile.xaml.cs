using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lunarion
{
    public partial class Tile : UserControl
    {
        static readonly Brush Normal = new SolidColorBrush(Color.FromRgb(27,27,38));
        static readonly Brush Chosen = new SolidColorBrush(Color.FromRgb(44,35,64));
        internal Entry Item => (Entry)DataContext;

        internal Tile(Entry entry)
        {
            InitializeComponent();
            DataContext = entry;
        }

        internal void Highlight(bool active)
        {
            Outline.BorderBrush = active ? (Brush)FindResource("Lav") : Brushes.Transparent;
            Outline.Background = active ? Chosen : Normal;
            Mark.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }

        void ArtSize(object sender, SizeChangedEventArgs args)
        {
            var w = args.NewSize.Width;
            var h = args.NewSize.Height;
            if (w < 24 || h < 12) return;
            var clip = new StreamGeometry();
            using (var c = clip.Open())
            {
                c.BeginFigure(new Point(0,h), true, true);
                c.LineTo(new Point(0,11), false, false);
                c.QuadraticBezierTo(new Point(), new Point(11,0), false, false);
                c.LineTo(new Point(w-11,0), false, false);
                c.QuadraticBezierTo(new Point(w,0), new Point(w,11), false, false);
                c.LineTo(new Point(w,h), false, false);
            }
            clip.Freeze();
            Art.Clip = clip;
        }
    }
}
