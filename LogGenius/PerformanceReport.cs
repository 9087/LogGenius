using LogGenius.Core;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace LogGenius;

internal sealed class PerformanceReport : IDisposable
{
    private readonly Session session;
    private readonly Dispatcher dispatcher;
    private readonly StreamWriter csv;
    private readonly string path;
    private readonly Process process = Process.GetCurrentProcess();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Timer timer;
    private readonly object gate = new();
    private readonly List<double> delays = new();
    private long displayed, previousDisplayed, previousAllocated;
    private double previousSeconds, previousCpu, maxFlush, maxDelay;
    private int outstanding, ticks, total;
    private long previousRead;
    private bool stopped;

    public PerformanceReport(Session session, Dispatcher dispatcher, string path)
    {
        this.session = session;
        this.dispatcher = dispatcher;
        this.path = path;
        csv = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        csv.WriteLine("seconds,cpu_percent,working_bytes,private_bytes,heap_bytes,allocated_bytes_s,gen0,gen1,gen2,read_lines_s,ui_lines_s,pending,rows,max_dispatch_ms,max_flush_ms");
        previousCpu = process.TotalProcessorTime.TotalSeconds;
        previousAllocated = GC.GetTotalAllocatedBytes();
        previousRead = session.ParsedLines;
        total = session.Entries.Count;
        session.BatchMeasured += OnBatch;
        session.EntriesCleared += OnClear;
        timer = new Timer(Tick, null, 100, 100);
    }

    private void OnClear() => Volatile.Write(ref total, 0);

    private void OnBatch(int count, double ms)
    {
        Interlocked.Add(ref displayed, count);
        Volatile.Write(ref total, session.Entries.Count);
        if (ms > Volatile.Read(ref maxFlush))
            Interlocked.Exchange(ref maxFlush, ms);
    }

    private void Tick(object? sender)
    {
        lock (gate)
        {
            if (stopped) return;
            if (Interlocked.Exchange(ref outstanding, 1) == 0)
            {
                double sent = clock.Elapsed.TotalMilliseconds;
                dispatcher.InvokeAsync(() =>
                {
                    double delay = clock.Elapsed.TotalMilliseconds - sent;
                    delays.Add(delay);
                    if (delay > Volatile.Read(ref maxDelay))
                        Interlocked.Exchange(ref maxDelay, delay);
                    Volatile.Write(ref outstanding, 0);
                }, DispatcherPriority.Background);
            }
            if (++ticks % 10 == 0)
                Sample();
        }
    }

    private void Sample()
    {
        try
        {
            process.Refresh();
            double seconds = clock.Elapsed.TotalSeconds;
            double dt = Math.Max(0.001, seconds - previousSeconds);
            double cpu = process.TotalProcessorTime.TotalSeconds;
            double percent = (cpu - previousCpu) * 100 / (dt * Environment.ProcessorCount);
            long allocated = GC.GetTotalAllocatedBytes();
            long rows = Interlocked.Read(ref displayed);
            int pending = session.PendingCount;
            double ui = (rows - previousDisplayed) / dt;
            long parsed = session.ParsedLines;
            double read = (parsed - previousRead) / dt;
            csv.WriteLine(FormattableString.Invariant($"{seconds:F3},{percent:F2},{process.WorkingSet64},{process.PrivateMemorySize64},{GC.GetTotalMemory(false)},{(allocated-previousAllocated)/dt:F0},{GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)},{read:F1},{ui:F1},{pending},{Volatile.Read(ref total)},{Interlocked.Exchange(ref maxDelay,0):F3},{Interlocked.Exchange(ref maxFlush,0):F3}"));
            csv.Flush();
            previousSeconds = seconds;
            previousDisplayed = rows;
            previousRead = parsed;
            previousAllocated = allocated;
            previousCpu = cpu;
        }
        catch (IOException ex)
        {
            timer.Change(Timeout.Infinite, Timeout.Infinite);
            Serilog.Log.Error(ex, "Performance sampling stopped");
        }
    }

    public void Dispose()
    {
        session.BatchMeasured -= OnBatch;
        session.EntriesCleared -= OnClear;
        lock (gate)
        {
            stopped = true;
            try
            {
                Sample();
                delays.Sort();
                double? Percentile(double p) => delays.Count == 0 ? null : delays[(int)Math.Ceiling(delays.Count * p) - 1];
                using var output = File.Open(path + ".json", FileMode.CreateNew, FileAccess.Write);
                JsonSerializer.Serialize(output, new
                {
                    displayed, probes = delays.Count, dispatchP50Ms = Percentile(.5),
                    dispatchP95Ms = Percentile(.95), dispatchP99Ms = Percentile(.99), dispatchMaxMs = Percentile(1)
                });
            }
            catch (Exception ex) { Serilog.Log.Error(ex, "Cannot finish performance report"); }
            finally
            {
                timer.Dispose();
                process.Dispose();
                try { csv.Dispose(); } catch (IOException ex) { Serilog.Log.Error(ex, "Cannot flush report"); }
            }
        }
    }
}
