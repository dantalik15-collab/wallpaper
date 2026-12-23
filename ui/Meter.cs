using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Lunarion
{
    sealed class Meter : IDisposable
    {
        // Windows x64 PROCESS_MEMORY_COUNTERS_EX2. Older systems return only
        // the total working set. Never mix total and private series in a chart.
        [StructLayout(LayoutKind.Explicit, Size = 96)]
        struct Counters
        {
            [FieldOffset(0)] public uint Size;
            [FieldOffset(16)] public ulong WorkingSet;
            [FieldOffset(80)] public ulong PrivateWorkingSet;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool K32GetProcessMemoryInfo(IntPtr process, ref Counters counters, uint size);

        readonly Process process;
        readonly TimeSpan startCpu;
        TimeSpan previousCpu;
        double previousTime;
        public readonly List<double> Cpu = new List<double>();
        public readonly List<double> Memory = new List<double>();
        public readonly List<double> Private = new List<double>();
        public double MeanCpu { get; private set; }

        public Meter(Process target)
        {
            process = target;
            startCpu = previousCpu = target.TotalProcessorTime;
        }
        public void Sample(double elapsed)
        {
            process.Refresh();
            if (process.HasExited) throw new InvalidOperationException();
            var cpu = process.TotalProcessorTime;
            double scale = 100.0 / Environment.ProcessorCount;
            Cpu.Add(Math.Max(0, (cpu - previousCpu).TotalSeconds * scale / (elapsed - previousTime)));
            MeanCpu = (cpu - startCpu).TotalSeconds * scale / elapsed;
            previousCpu = cpu;
            previousTime = elapsed;
            var c = new Counters { Size = 96, PrivateWorkingSet = ulong.MaxValue };
            if (K32GetProcessMemoryInfo(process.Handle, ref c, c.Size) && c.Size == 96 &&
                c.PrivateWorkingSet <= c.WorkingSet && c.PrivateWorkingSet > 0)
                Private.Add(c.PrivateWorkingSet / 1048576.0);
            Memory.Add(process.WorkingSet64 / 1048576.0);
        }
        public void Dispose() => process.Dispose();
    }

    public partial class Library
    {
        readonly DispatcherTimer meterTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly Stopwatch clock = new Stopwatch();
        Meter engine, library;

        void MeasureMinute(object sender, RoutedEventArgs e)
        {
            if (meterTimer.IsEnabled) { EndMeter(); return; }
            try
            {
                var process = Core.ProcessForMeter();
                if (process == null) { Notify("Сначала запустите ядро."); return; }
                engine = new Meter(process);
                library = new Meter(Process.GetCurrentProcess());
                Charts.Visibility = Visibility.Visible;
                CopyReport.IsEnabled = false;
                CpuText.Text = MemText.Text = MemoryTitle.Text = "";
                foreach (var line in new[] { CpuCore, CpuUi, MemCore, MemUi }) line.Points = new PointCollection();
                MeterStatus.Text = "Начинаем замер на 60 секунд…";
                RunMeter.Content = "Остановить";
                meterTimer.Tick += SampleMeter;
                clock.Restart();
                meterTimer.Start();
            }
            catch (Exception) { EndMeter(); Notify("Не удалось получить данные процессов."); }
        }

        void SampleMeter(object sender, EventArgs e)
        {
            try
            {
                double t = clock.Elapsed.TotalSeconds;
                engine.Sample(t);
                library.Sample(t);
                MeterStatus.Text = $"Идёт замер · {t:0} из 60 с";
                CopyReport.IsEnabled = true;
                Plot();
                if (t >= 60) EndMeter();
            }
            catch (Exception)
            {
                EndMeter();
                MeterStatus.Text = "Замер прерван. Проверьте, запущено ли ядро.";
            }
        }

        void EndMeter()
        {
            meterTimer.Stop();
            meterTimer.Tick -= SampleMeter;
            clock.Stop();
            engine?.Dispose(); library?.Dispose();
            RunMeter.Content = "Запустить";
            MeterStatus.Text = $"Замер за {clock.Elapsed.TotalSeconds:0.0} с · среднее и пик по секундным отсчётам";
        }

        void ChartResize(object sender, SizeChangedEventArgs e) => Plot();
        void Plot()
        {
            if (engine == null || library == null || engine.Cpu.Count == 0 || library.Cpu.Count != engine.Cpu.Count) return;
            bool priv = engine.Private.Count == engine.Memory.Count && library.Private.Count == library.Memory.Count;
            var a = priv ? engine.Private : engine.Memory;
            var b = priv ? library.Private : library.Memory;
            MemoryTitle.Text = (priv ? "Частный рабочий набор" : "Весь рабочий набор") + ", МиБ   ·   последние 60 секунд";
            void Series(Polyline line, List<double> values, double max)
            {
                var points = new PointCollection();
                for (int i = 0; i < values.Count; i++)
                    points.Add(new Point(2 + i * Math.Max(0, CpuPlot.ActualWidth - 4) / Math.Max(59,values.Count - 1),
                                         82 - 79 * values[i] / max));
                line.Points = points;
            }
            double peak = Math.Max(1, Math.Max(engine.Cpu.Max(), library.Cpu.Max()));
            double maxRam = Math.Max(1, Math.Max(a.Max(), b.Max()));
            Series(CpuCore, engine.Cpu, peak); Series(CpuUi, library.Cpu, peak);
            Series(MemCore, a, maxRam); Series(MemUi, b, maxRam);
            CpuText.Text = $"Ядро   {engine.MeanCpu:0.00}%   ·   пик {engine.Cpu.Max():0.00}%\n" +
                           $"Библиотека   {library.MeanCpu:0.00}%   ·   пик {library.Cpu.Max():0.00}%";
            MemText.Text = $"Ядро   {a.Average():0.0} МиБ   ·   пик {a.Max():0.0} МиБ\n" +
                           $"Библиотека   {b.Average():0.0} МиБ   ·   пик {b.Max():0.0} МиБ";
        }

        void CopyMeter(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText($"Lunarion 0.7.0 · {MeterStatus.Text}\nЦП\n{CpuText.Text}\n{MemoryTitle.Text}\n{MemText.Text}");
                Notify("Отчёт скопирован");
            }
            catch (ExternalException) { Notify("Буфер обмена занят. Попробуйте ещё раз."); }
        }
    }
}
