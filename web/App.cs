using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Lunarion
{
    public partial class App : Application
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr hwnd,string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr hwnd,string name,IntPtr value);
        [DllImport("kernel32.dll")] static extern bool QueryUnbiasedInterruptTime(out long ticks);
        static long Milliseconds() { QueryUnbiasedInterruptTime(out long ticks);return ticks/10000; }
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out RectI rect);
        [StructLayout(LayoutKind.Sequential)] struct RectI {public int L,T,R,B;}
        Session session;
        HwndSource surface;
        bool desktop,done;
        string smoke;
        long last;
        readonly DispatcherTimer health=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(180) };

        void Fail(Exception error)
        {
            if(done) return;
            done=true;
            if(smoke!=null) File.WriteAllText(Path.Combine(smoke,"web-error.txt"),error.ToString());
            else if(!desktop) MessageBox.Show("Не удалось открыть веб-обои. Проверьте Microsoft Edge WebView2 Runtime и файлы сцены.\n\n"+error.Message,"Lunarion");
            Shutdown(1);
        }
        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            DispatcherUnhandledException+=(s,args)=>{args.Handled=true;Fail(args.Exception);};
            try {
                var a=e.Args;
                desktop=a.Length==3 && a[0]=="--desktop";
                if(a.Length==3 && a[0]=="--smoke" && Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")
                    smoke=a[1];
                bool designCheck=smoke!=null && a[2]=="--design";
                bool design=designCheck || (a.Length>=1 && a.Length<=2 && a[0]=="--design");
                if(!desktop && !design && smoke==null && (a.Length!=2 || (a[0]!="--preview" && a[0]!="--settings")))
                    throw new ArgumentException("Откройте HTML через библиотеку Lunarion.");
                IntPtr parent=desktop ? new IntPtr(long.Parse(a[1])) : IntPtr.Zero;
                int pid=Process.GetCurrentProcess().Id;
                bool Attached()=>GetProp(parent,"Lunarion.Web.Pid").ToInt64()==pid;
                var studio=design ? new Studio(a.Length==2 ? a[1] : null) : null;
                var package=studio?.Scene ?? new Package(a[a.Length-1]);
                session=new Session(package,desktop);
                session.Failed+=err=>Dispatcher.BeginInvoke(new Action(()=>Fail(err)));
                last=Milliseconds();
                bool ready=false;
                session.Alive+=()=>{
                    last=Milliseconds();
                    if(desktop && Attached()) SetProp(parent,"Lunarion.Web.Tick",new IntPtr(last));
                };
                health.Tick+=(s,args)=>{
                    if(desktop)
                    {
                        if(!Attached()) {Shutdown();return;}
                        session.PauseRequested=GetProp(parent,"Lunarion.Web.Pause").ToInt64()==1;
                        if(ready && RemoveProp(parent,"Lunarion.Web.Measure")!=IntPtr.Zero) Report();
                        if(ready) SetProp(parent,"Lunarion.Web.State",new IntPtr(session.Paused ? 1 : 2));
                    }
                    if(Milliseconds()-last>(ready ? 15000 : 40000)) Fail(new TimeoutException("Страница не отвечает."));
                };
                health.Start();
                WebWindow window=null;
                if(desktop)
                {
                    if(!Attached() || !GetClientRect(parent,out var bounds)) {Shutdown();return;}
                    var spec=new HwndSourceParameters("Lunarion.Web",bounds.R,bounds.B) {
                        ParentWindow=parent,WindowStyle=0x50000000,ExtendedWindowStyle=0x08000020 };
                    surface=new HwndSource(spec);
                    surface.Disposed+=(s,args)=>{if(!done) Shutdown();};
                    surface.RootVisual=session.Surface;
                }
                else
                {
                    window=new WebWindow(package,session,a[0]=="--preview",studio);
                    MainWindow=window;
                    window.Closed+=(s,args)=>{if(!done) Shutdown();};
                    window.Show();
                }
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await session.Open();
                ready=true;
                window?.Ready();
                if(smoke!=null)
                {
                    if(designCheck)
                    {
                        try {await CheckStudio(studio,window);}
                        finally {window.ClearTestChanges();}
                    }
                    else await Check(package);
                    Shutdown();
                }
            } catch(Exception ex) {Fail(ex);}
        }
        protected override void OnExit(ExitEventArgs e)
        {
            done=true;health.Stop();session?.Dispose();surface?.Dispose();
            base.OnExit(e);
        }
    }
}
