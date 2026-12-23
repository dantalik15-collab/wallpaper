using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lunarion
{
    sealed class Session : IDisposable
    {
        const string Policy="sandbox allow-scripts; default-src 'none'; script-src 'unsafe-inline' https://scene.lunarion.invalid; "+
            "style-src 'unsafe-inline' https://scene.lunarion.invalid; img-src data: https://scene.lunarion.invalid; "+
            "font-src https://scene.lunarion.invalid; connect-src 'none'; frame-src 'none'; worker-src 'none'; "+
            "object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        [DllImport("Lunarion.Media.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory|DllImportSearchPath.System32)]
        static extern IntPtr WebBands(IntPtr handle,[Out] float[] bars);
        [StructLayout(LayoutKind.Sequential)] struct XY {public int X,Y;}
        [DllImport("user32.dll")] static extern bool GetCursorPos(out XY point);
        readonly WebView2 browser;
        readonly Image still=new Image {Stretch=Stretch.Fill};
        public readonly Grid Surface=new Grid {Background=Brushes.Black,ClipToBounds=true};
        readonly float[] levels=new float[26];
        readonly Package package;
        readonly bool desktop;
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly DispatcherTimer timer=new DispatcherTimer();
        readonly TaskCompletionSource<bool> loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        IntPtr audio;
        bool disposed,busy,paused,dirty=true;
        long lastPing=-2000,lastCheck;
        DateTime revision;
        XY lastPoint=new XY {X=int.MinValue};
        public bool PauseRequested;
        public event Action Alive;
        public event Action<Exception> Failed;
        public CoreWebView2 Core=>browser.CoreWebView2;
        public bool Paused=>paused;
        public int Denied {get;private set;}
        public Session(Package source,bool onDesktop)
        {
            package=source; desktop=onDesktop;
            revision=File.GetLastWriteTimeUtc(package.SettingsPath);
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Lunarion","WebView2");
            browser=new WebView2 {
                Focusable=false, IsHitTestVisible=false, DefaultBackgroundColor=System.Drawing.Color.Black,
                CreationProperties=new CoreWebView2CreationProperties {
                    UserDataFolder=folder, IsInPrivateModeEnabled=true, AreBrowserExtensionsEnabled=false,
                    AdditionalBrowserArguments="--disable-background-networking --disable-sync --disable-quic "+
                        "--proxy-server=127.0.0.1:1 --proxy-bypass-list=<-loopback> --force-webrtc-ip-handling-policy=disable_non_proxied_udp"
                }
            };
            Surface.Children.Add(still);
            Surface.Children.Add(browser);
            timer.Tick+=Tick;
        }
        public async Task Open()
        {
            await browser.EnsureCoreWebView2Async();
            if(disposed) return;
            var core=Core;
            browser.AllowExternalDrop=false;
            core.IsMuted=true;
            var prefs=core.Settings;
            prefs.AreDefaultContextMenusEnabled=false;
            prefs.AreBrowserAcceleratorKeysEnabled=false;
            prefs.AreDevToolsEnabled=false;
            prefs.IsZoomControlEnabled=false;
            prefs.IsStatusBarEnabled=false;
            prefs.AreDefaultScriptDialogsEnabled=false;
            prefs.IsWebMessageEnabled=false;
            prefs.AreHostObjectsAllowed=false;
            prefs.IsPasswordAutosaveEnabled=false;
            prefs.IsGeneralAutofillEnabled=false;
            core.PermissionRequested+=(s,e)=>{ e.State=CoreWebView2PermissionState.Deny; e.Handled=true; };
            core.ScreenCaptureStarting+=(s,e)=>{e.Cancel=true;e.Handled=true;};
            core.NewWindowRequested+=(s,e)=>e.Handled=true;
            core.DownloadStarting+=(s,e)=>{e.Cancel=true;e.Handled=true;};
            core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
            core.FrameNavigationStarting+=(s,e)=>e.Cancel=true;
            bool first=true;
            core.NavigationStarting+=(s,e)=>{
                if(!first || e.Uri!=Package.Page) {e.Cancel=true;Denied++;}
                else first=false;
            };
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested+=(s,e)=>{
                string url=e.Request.Uri;
                if(e.Request.Method=="GET" && package.Resources.TryGetValue(url,out var bytes))
                {
                    var headers="Content-Type: "+Package.Mime(url)+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n"+
                        "Access-Control-Allow-Origin: *\r\nReferrer-Policy: no-referrer\r\nX-DNS-Prefetch-Control: off\r\n"+
                        "Content-Security-Policy: "+Policy;
                    e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(bytes,false),200,"OK",headers);
                }
                else
                {
                    Denied++;
                    e.Response=core.Environment.CreateWebResourceResponse(null,403,"Forbidden","Cache-Control: no-store");
                }
            };
            core.ProcessFailed+=(s,e)=>{if(!disposed) Failed?.Invoke(new Exception("WebView2 прекратил работу."));};
            core.NavigationCompleted+=(s,e)=>{
                if(e.IsSuccess) loaded.TrySetResult(true);
                else loaded.TrySetException(new IOException("Не удалось загрузить страницу. "+e.WebErrorStatus));
            };
            core.Navigate(Package.Page);
            await loaded.Task;
            if(disposed) return;
            await Send(new {settings=package.Values,paused=false});
            if(disposed) return;
            Alive?.Invoke();
            timer.Interval=TimeSpan.FromMilliseconds(package.Mouse || package.Audio ? 33 : 200);
            timer.Start();
        }
        public void Refresh() {dirty=true;}
        public async Task<byte[]> StudioCover()
        {
            // Wait for the last edit and any asynchronous image decode to be painted.
            await Send(new {settings=package.Values});
            for(int i=0;i<80;i++)
            {
                await Task.Delay(60);
                if(await Core.ExecuteScriptAsync("window.rendered===true")=="true")
                {
                    await Task.Delay(70);
                    return await Capture();
                }
            }
            throw new IOException("Не удалось создать обложку. Проверьте изображение и предпросмотр.");
        }
        public async Task<byte[]> Capture()
        {
            using(var buffer=new MemoryStream()) {
                await Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,buffer);
                return buffer.ToArray();
            }
        }
        async Task Send(object data)
        {
            var script="window.dispatchEvent(new CustomEvent('lunarion-frame',{detail:"+package.Json.Serialize(data)+"}));true";
            if(await Core.ExecuteScriptAsync(script)!="true") throw new IOException("Страница не отвечает.");
        }
        void StopAudio() {if(audio!=IntPtr.Zero) audio=WebBands(audio,null);}
        async Task Pause(bool hold)
        {
            if(hold)
            {
                StopAudio();
                await Send(new {paused=true});
                var bytes=await Capture();
                if(disposed) return;
                using(var stream=new MemoryStream(bytes))
                {
                    var image=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                    image.Freeze(); still.Source=image;
                }
                browser.Visibility=Visibility.Hidden;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if(disposed) return;
                await Core.TrySuspendAsync();
                timer.Interval=TimeSpan.FromMilliseconds(250);
            }
            else
            {
                Core.Resume();
                browser.Visibility=Visibility.Visible;
                still.Source=null;
                await Send(new {paused=false});
                timer.Interval=TimeSpan.FromMilliseconds(package.Mouse || package.Audio ? 33 : 200);
                dirty=true;
            }
            paused=hold;
        }
        async void Tick(object sender,EventArgs e)
        {
            if(disposed || busy) return;
            busy=true;
            try {
                if(PauseRequested!=paused) await Pause(PauseRequested);
                if(disposed) return;
                long now=clock.ElapsedMilliseconds;
                if(paused) {Alive?.Invoke();return;}
                if(desktop && now-lastCheck>=400)
                {
                    lastCheck=now;
                    var next=File.GetLastWriteTimeUtc(package.SettingsPath);
                    if(next!=revision) {package.Load();dirty=true;revision=next;}
                }
                var frame=new Dictionary<string,object>();
                if(dirty) {frame["settings"]=package.Values;dirty=false;}
                if(package.Mouse && GetCursorPos(out var pt) && (pt.X!=lastPoint.X || pt.Y!=lastPoint.Y))
                {
                    lastPoint=pt;
                    var point=Surface.PointFromScreen(new Point(pt.X,pt.Y));
                    double x=Math.Max(0,Math.Min(1,point.X/Math.Max(1,Surface.ActualWidth)));
                    double y=Math.Max(0,Math.Min(1,point.Y/Math.Max(1,Surface.ActualHeight)));
                    frame["mouse"]=new {x,y};
                }
                if(package.Audio && (!package.Values.TryGetValue("enableMusic",out var music) || Equals(music,true)))
                {
                    audio=WebBands(audio,levels);
                    frame["audio"]=levels;
                }
                else if(audio!=IntPtr.Zero) { StopAudio();frame["audio"]=new float[26]; }
                if(frame.Count>0 || now-lastPing>=2000)
                {
                    await Send(frame);
                    lastPing=now;
                    if(!disposed) Alive?.Invoke();
                }
            } catch(Exception ex) {if(!disposed) Failed?.Invoke(ex);}
            finally {busy=false;}
        }
        public void Dispose()
        {
            if(disposed) return;
            disposed=true;
            timer.Stop(); StopAudio(); browser.Dispose();
        }
    }
}
