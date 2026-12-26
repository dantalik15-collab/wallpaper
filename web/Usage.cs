using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;

namespace Lunarion
{
    public partial class App
    {
        [StructLayout(LayoutKind.Explicit,Size=96)]
        struct Counters
        {
            [FieldOffset(0)] public uint Size;
            [FieldOffset(16)] public ulong WorkingSet;
            [FieldOffset(80)] public ulong PrivateWorkingSet;
        }
        [DllImport("kernel32.dll")]
        static extern bool K32GetProcessMemoryInfo(IntPtr process,ref Counters counters,uint size);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr RemoveProp(IntPtr hwnd,string key);
        bool measuring;
        async Task<string> Usage()
        {
            // Include the renderers, GPU and utility processes for this WebView2
            // environment. Never enumerate unrelated Edge sessions.
            var ids=session.Core.Environment.GetProcessInfos().Select(p=>p.ProcessId).ToList();
            using(var self=Process.GetCurrentProcess()) ids.Add(self.Id);
            var group=new Dictionary<Process,TimeSpan>();
            try
            {
                foreach(var id in ids.Distinct())
                {
                    Process proc=null;
                    try {
                        proc=Process.GetProcessById(id);
                        group.Add(proc,proc.TotalProcessorTime);
                    } catch {proc?.Dispose();}
                }
                var clock=Stopwatch.StartNew();
                await Task.Delay(3000);
                double elapsed=clock.Elapsed.TotalSeconds;
                int count=0;
                double cpu=0,total=0,priv=0;
                bool allPrivate=true;
                foreach(var entry in group)
                {
                    try {
                        var proc=entry.Key;
                        proc.Refresh();
                        if(proc.HasExited) continue;
                        var delta=(proc.TotalProcessorTime-entry.Value).TotalSeconds;
                        var c=new Counters {Size=96,PrivateWorkingSet=ulong.MaxValue};
                        if(!K32GetProcessMemoryInfo(proc.Handle,ref c,c.Size)) continue;
                        if(c.Size!=96 || c.PrivateWorkingSet>c.WorkingSet || c.PrivateWorkingSet==0) allPrivate=false;
                        else priv+=c.PrivateWorkingSet/1048576.0;
                        total+=c.WorkingSet/1048576.0;
                        cpu+=delta*100/Environment.ProcessorCount/elapsed;
                        count++;
                    } catch { /* A renderer may have closed while sampling. */ }
                }
                return $"Lunarion.Web + WebView2 · {count} из {ids.Count} процессов за {elapsed:0.00} с\n"+
                    $"Средняя загрузка ЦП — {cpu:0.00}%\n"+
                    (allPrivate ? $"Частный рабочий набор — {priv:0.0} МиБ" :
                    $"Суммарный рабочий набор — {total:0.0} МиБ (включая общие страницы)");
            }
            finally {foreach(var proc in group.Keys) proc.Dispose();}
        }

        async void Report()
        {
            if(measuring) return;
            measuring=true;
            try {
                string result=await Usage();
                if(!done) MessageBox.Show(result+"\n\nДля точного замера закройте другие окна веб-обоев.\nCtrl+C — скопировать отчёт","Lunarion 0.7.1 · HTML");
            }
            catch {if(!done) MessageBox.Show("Не удалось измерить нагрузку WebView2.","Lunarion");}
            finally {measuring=false;}
        }
    }
}
