using System;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Lunarion
{
    // Decode only the current frame and reuse one WPF surface for the whole GIF.
    sealed class GifPreview : IDisposable
    {
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly Image target;
        readonly System.Drawing.Bitmap bitmap;
        readonly WriteableBitmap buffer;
        readonly int count;
        readonly byte[] delays;
        int frame;

        public GifPreview(Image output, string path)
        {
            target = output;
            bitmap = new System.Drawing.Bitmap(path);
            try
            {
                if ((long)bitmap.Width * bitmap.Height > 64000000) throw new ArgumentException();
                count = bitmap.GetFrameCount(FrameDimension.Time);
                if (Array.IndexOf(bitmap.PropertyIdList, 0x5100) >= 0)
                    delays = bitmap.GetPropertyItem(0x5100).Value;
                buffer = new WriteableBitmap(bitmap.Width, bitmap.Height, 96, 96, PixelFormats.Pbgra32, null);
                target.Source = buffer;
                timer.Tick += Advance;
                Show();
            }
            catch { Dispose(); throw; }
        }
        void Advance(object sender, EventArgs args)
        {
            try { frame = (frame + 1) % count; Show(); }
            catch { Dispose(); }
        }
        void Show()
        {
            bitmap.SelectActiveFrame(FrameDimension.Time, frame);
            var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height),
                ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                buffer.WritePixels(new Int32Rect(0,0,buffer.PixelWidth,buffer.PixelHeight), data.Scan0,
                    checked(data.Stride * buffer.PixelHeight), data.Stride);
            }
            finally { bitmap.UnlockBits(data); }
            if (count <= 1) return;
            var ticks = delays != null && delays.Length >= (frame + 1) * 4 ? BitConverter.ToInt32(delays, frame * 4) : 10;
            timer.Interval = TimeSpan.FromMilliseconds(Math.Min(60000, Math.Max(2, ticks)) * 10);
            timer.Start();
        }
        public void Dispose()
        {
            timer.Stop();
            timer.Tick -= Advance;
            target.Source = null;
            bitmap.Dispose();
        }
    }
}
