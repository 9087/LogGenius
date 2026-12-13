using System.Diagnostics;
using System.Text;

namespace LogGenius.StressTest;

internal class Program
{
    static void Main(string[] args)
    {
        bool uniformTime = false;
        int intervalMs = 1;
        int burst = 1, padding = 0, splitMs = 0, flushEvery = 1000;
        string? outputDir = null;
        string fileName = "StressTest.log";
        int? totalCount = null;

        int preset = Array.IndexOf(args, "--scenario");
        string scenario = preset < 0 ? "custom" : args.ElementAtOrDefault(preset + 1) ?? "";
        if (preset >= 0)
        {
            switch (scenario)
            {
                case "steady": totalCount = 60000; break;
                case "burst": burst = 10000; intervalMs = 1000; totalCount = 600000; break;
                case "large-file": intervalMs = 0; totalCount = 1000000; break;
                case "long-line": padding = 100000; totalCount = 1000; break;
                case "endurance": totalCount = 3600000; break;
                case "timeline": burst = 100; intervalMs = 10; totalCount = 100000; break;
                case "filtering": burst = 500; intervalMs = 50; totalCount = 200000; break;
                case "background": burst = 5000; intervalMs = 500; totalCount = 600000; break;
                default:
                    Console.Error.WriteLine("Unknown scenario. See --help.");
                    Environment.ExitCode = 2;
                    return;
            }
        }

        for (int i = 0; i < args.Length; i++)
        {
            if (i == preset) { i++; continue; }
            switch (args[i])
            {
                case "--uniform-time": uniformTime = true; break;
                case "--interval" or "-i" or "--burst" or "--padding" or "--split-ms" or "--flush" or "--count" or "-n":
                    string option = args[i];
                    int min = option is "--burst" or "--flush" or "--count" or "-n" ? 1 : 0;
                    if (++i >= args.Length || !int.TryParse(args[i], out int value) || value < min)
                    {
                        Console.Error.WriteLine($"Expected integer >= {min} for {option}");
                        Environment.ExitCode = 2;
                        return;
                    }
                    switch (option)
                    {
                        case "--burst": burst = value; break;
                        case "--padding": padding = value; break;
                        case "--split-ms": splitMs = value; break;
                        case "--flush": flushEvery = value; break;
                        case "--count" or "-n": totalCount = value; break;
                        default: intervalMs = value; break;
                    }
                    break;
                case "--output" or "-o" when i + 1 < args.Length:
                    outputDir = args[++i];
                    break;
                case "--file" or "-f" when i + 1 < args.Length:
                    fileName = args[++i];
                    break;
                case "--help" or "-h":
                    PrintHelp();
                    return;
                default:
                    Console.Error.WriteLine($"Unknown or incomplete option: {args[i]}");
                    Environment.ExitCode = 2;
                    return;
            }
        }

        string baseDir = outputDir ?? AppContext.BaseDirectory;
        string filePath = Path.Combine(baseDir, fileName);

        Console.WriteLine($"LogGenius StressTest");
        Console.WriteLine($"  Output:   {filePath}");
        Console.WriteLine($"  Interval: {intervalMs}ms");
        Console.WriteLine($"  Count:    {(totalCount.HasValue ? totalCount.Value.ToString() : "unlimited (Ctrl+C to stop)")}");
        Console.WriteLine();

        Directory.CreateDirectory(baseDir);

        using var writer = new StreamWriter(filePath, append: false, Encoding.UTF8)
        {
            AutoFlush = false
        };

        var startTime = DateTime.Now;
        var sw = Stopwatch.StartNew();
        var random = new Random(42);
        long lineNumber = 0;
        string suffix = new string('x', padding);
        using var stop = new CancellationTokenSource();

        string[] categories = { "Engine", "Renderer", "Physics", "Audio", "Network", "AI", "Animation", "Input", "Scripting", "AssetManager" };
        string[] severities = { "Log", "Warning", "Error", "Verbose", "VeryVerbose" };

        string[][] messages =
        {
            new[] { "Tick time: {0:F3}ms", "Processing {0} actors in world", "GC collected {0} objects", "Memory usage: {0}MB" },
            new[] { "Frame budget exceeded by {0:F1}ms", "Asset '{0}' not found, using fallback", "Pool running low: {0} remaining", "Shader compilation took {0}ms" },
            new[] { "Failed to load texture: '{0}'", "Null reference in component update", "Connection lost to server {0}", "Stack overflow in recursive call" },
            new[] { "Cache hit ratio: {0:F2}%", "Resolved {0} dependencies", "Object pool size: {0}", "Batch count: {0}" },
            new[] { "Detailed transform update for actor {0}", "Skeletal mesh bone count: {0}", "Navigation path nodes: {0}", "Particle system emitter count: {0}" },
        };

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };

        Console.WriteLine("Writing logs...");

        while (!stop.IsCancellationRequested && (!totalCount.HasValue || lineNumber < totalCount.Value))
        {
            // Simulate evenly spaced samples independently of OS timer jitter and batched writes.
            long elapsedMs = uniformTime ? lineNumber * Math.Max(1, intervalMs) / (intervalMs == 0 ? 1 : burst)
                                         : sw.ElapsedMilliseconds;
            var now = startTime.AddMilliseconds(elapsedMs);
            double elapsedSeconds = elapsedMs / 1000d;
            int frameNumber = (int)(elapsedSeconds / 0.016) % 1000;

            string timestamp = now.ToString("yyyy.MM.dd-HH.mm.ss:") + now.Millisecond.ToString("D3");
            string prefix = $"[{timestamp}][{frameNumber,3}]";

            int sevIdx = GetWeightedSeverityIndex(random);
            string category = categories[random.Next(categories.Length)];
            string severity = severities[sevIdx];
            string msgTemplate = messages[sevIdx][random.Next(messages[sevIdx].Length)];
            string msgValue = FormatMessage(msgTemplate, random);

            writer.Write(prefix);
            writer.Write(category);
            writer.Write(": ");
            writer.Write(severity);
            writer.Write(": ");
            if (splitMs > 0)
            {
                writer.Flush();
                stop.Token.WaitHandle.WaitOne(splitMs);
            }
            writer.Write(msgValue);
            if (scenario == "timeline")
                writer.Write($" {{Load={lineNumber % 101}}} {{Queue={random.Next(500)}}}");
            writer.WriteLine(suffix);
            lineNumber++;

            if (lineNumber % flushEvery == 0 || (burst > 1 && lineNumber % burst == 0))
                writer.Flush();

            // Absolute deadlines avoid accumulating timer drift. Catch up after coarse OS sleeps.
            if (intervalMs > 0 && lineNumber % burst == 0 && lineNumber != totalCount)
            {
                long remaining = lineNumber / burst * intervalMs - sw.ElapsedMilliseconds;
                if (remaining > 0)
                    stop.Token.WaitHandle.WaitOne((int)Math.Min(remaining, int.MaxValue));
            }
        }

        writer.Flush();
        Console.WriteLine($"{lineNumber / sw.Elapsed.TotalSeconds:F0} lines/s, {writer.BaseStream.Length} bytes");
        Console.WriteLine($"\nDone. Wrote {lineNumber} lines to {filePath}");
    }

    static int GetWeightedSeverityIndex(Random random)
    {
        int r = random.Next(100);
        if (r < 60) return 0;  // Log
        if (r < 75) return 1;  // Warning
        if (r < 80) return 2;  // Error
        if (r < 92) return 3;  // Verbose
        return 4;               // VeryVerbose
    }

    static string FormatMessage(string template, Random random)
    {
        if (template.Contains("{0:F3}"))
            return string.Format(template, random.NextDouble() * 16.0);
        if (template.Contains("{0:F2}"))
            return string.Format(template, random.NextDouble() * 100.0);
        if (template.Contains("{0:F1}"))
            return string.Format(template, random.NextDouble() * 10.0);
        if (template.Contains("{0}"))
        {
            if (template.Contains("'"))
                return string.Format(template, $"Asset_{random.Next(10000):D5}");
            return string.Format(template, random.Next(1, 10000));
        }
        return template;
    }

    static void PrintHelp()
    {
        Console.WriteLine(
            "LogGenius StressTest - Log file generator for stress testing\n" +
            "\n" +
            "Usage: LogGenius.StressTest [options]\n" +
            "\n" +
            "Options:\n" +
            "  --scenario <name>       steady, burst, large-file, long-line, endurance, timeline, filtering, background\n" +
            "  -i, --interval <ms>     Milliseconds per burst (default: 1, 0 = unlimited)\n" +
            "  --uniform-time          Space timestamps evenly within bursts (1 ms per line with -i 0)\n" +
            "  --burst <lines>         Lines per burst (default: 1)\n" +
            "  --padding <chars>       Extra characters per line (default: 0)\n" +
            "  --split-ms <ms>         Flush each prefix and pause before its message\n" +
            "  --flush <lines>         Flush every N lines (default: 1000, also after multi-line bursts)\n" +
            "  -o, --output <dir>      Output directory (default: executable directory)\n" +
            "  -f, --file <name>       Output file name (default: StressTest.log)\n" +
            "  -n, --count <number>    Total number of lines to write (default: unlimited)\n" +
            "  -h, --help              Show this help message\n" +
            "\n" +
            "Examples:\n" +
            "  LogGenius.StressTest                       # 1ms interval, unlimited\n" +
            "  LogGenius.StressTest -i 5 -n 100000        # 5ms interval, 100k lines\n" +
            "  LogGenius.StressTest -o C:\\Logs -f test.log # Custom output path");
    }
}
