using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lunarion
{
    sealed class SceneView : IDisposable
    {
        const string Dll = "Lunarion.Media.dll";
        [DllImport(Dll), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        static extern int NewPreview(out IntPtr view, byte[] pixels, int bytes, int w, int h, int size);
        [DllImport(Dll), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        static extern int SetLayers(IntPtr view, byte[] config, int bytes);
        [DllImport(Dll), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        static extern int RenderPreview(IntPtr view, double seconds, float x, float y, IntPtr pixels, int pitch);
        [DllImport(Dll), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        static extern void ClosePreview(IntPtr view);
        [DllImport(Dll), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        static extern void ListenPreview(IntPtr view,int enabled);
        bool listening;
        public void Listen(bool enabled)
        {
            if(handle==IntPtr.Zero || enabled==listening) return;
            ListenPreview(handle,enabled?1:0);
            listening=enabled;
        }

        [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        static extern int OpenSource(out IntPtr view,string file,int width,out int fps);
        [DllImport(Dll), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        static extern int SetLook(IntPtr view,byte[] bytes,int length);
        public readonly int Fps;
        public SceneView(string path,int width,Variant look)
        {
            Image=new WriteableBitmap(width,width*9/16,96,96,PixelFormats.Bgr32,null);
            try
            {
                Marshal.ThrowExceptionForHR(OpenSource(out handle,path,width,out Fps));
                if(look!=null) Apply(look);
                Draw(0);
            }
            catch { Dispose(); throw; }
        }
        public void Apply(Variant look)
        {
            var bytes=look.Encode();
            Marshal.ThrowExceptionForHR(SetLook(handle,bytes,bytes.Length));
        }
        IntPtr handle;
        public readonly WriteableBitmap Image;
        public SceneView(Project project, int width)
        {
            Image = new WriteableBitmap(width,width*9/16,96,96,PixelFormats.Bgr32,null);
            try
            {
                Marshal.ThrowExceptionForHR(NewPreview(out handle,project.Photo,project.Photo.Length,project.Width,project.Height,width));
                Update(project);
                Draw(0);
            }
            catch { Dispose(); throw; }
        }
        public void Update(Project p)
        {
            var bytes = p.Config();
            Marshal.ThrowExceptionForHR(SetLayers(handle,bytes,bytes.Length));
        }
        public void Draw(double seconds, float x=0, float y=0)
        {
            Image.Lock();
            try
            {
                Marshal.ThrowExceptionForHR(RenderPreview(handle,seconds,x,y,Image.BackBuffer,Image.BackBufferStride));
                Image.AddDirtyRect(new Int32Rect(0,0,Image.PixelWidth,Image.PixelHeight));
            }
            finally { Image.Unlock(); }
        }
        public void Dispose()
        {
            if (handle != IntPtr.Zero) ClosePreview(handle);
            handle = IntPtr.Zero;
        }
    }

    sealed class ScenePreview : IDisposable
    {
        readonly Image target;
        readonly SceneView view;
        readonly Stopwatch clock = new Stopwatch();
        readonly int fps;
        long last;
        public ScenePreview(Image image, string path, int width)
        {
            target = image;
            view=new SceneView(path,width,Variant.Read(path));
            fps=view.Fps;
            target.Source = view.Image;
            clock.Start();
            CompositionTarget.Rendering += Render;
        }
        void Render(object sender, EventArgs e)
        {
            bool visible=target.IsVisible && Window.GetWindow(target)?.WindowState!=WindowState.Minimized;
            view.Listen(visible);
            if (!visible) return;
            double seconds = clock.Elapsed.TotalSeconds;
            long frame = (long)(seconds*fps);
            if (frame == last) return;
            last = frame;
            var point = System.Windows.Input.Mouse.GetPosition(target);
            try { view.Draw(seconds,(float)(2*point.X/Math.Max(1,target.ActualWidth)-1),(float)(2*point.Y/Math.Max(1,target.ActualHeight)-1)); }
            catch { Dispose(); }
        }
        public void Dispose()
        {
            CompositionTarget.Rendering -= Render;
            view.Dispose();
            target.Source = null;
        }
    }
}
