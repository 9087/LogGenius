using System.Diagnostics;
using System.Text;

namespace LogGenius.StressTest;

internal class Program
{
    static void Main(string[] args)
    {
        int intervalMs = 1;
        string? outputDir = null;
        string fileName = "StressTest.log";
        int? totalCount = null;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--interval" or "-i" when i + 1 < args.Length:
                    if (int.TryParse(args[++i], out int parsed) && parsed > 0)
                        intervalMs = parsed;
                    break;
                case "--output" or "-o" when i + 1 < args.Length:
                    outputDir = args[++i];
                    break;
                case "--file" or "-f" when i + 1 < args.Length:
                    fileName = args[++i];
                    break;
                case "--count" or "-n" when i + 1 < args.Length:
                    if (int.TryParse(args[++i], out int c) && c > 0)
                        totalCount = c;
                    break;
                case "--help" or "-h":
                    PrintHelp();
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
        long nextFlushLine = 1000;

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
            e.Cancel = false;
            writer.Flush();
            Console.WriteLine($"\nStopped. Wrote {lineNumber} lines.");
        };

        Console.WriteLine("Writing logs...");

        while (!totalCount.HasValue || lineNumber < totalCount.Value)
        {
            var now = startTime + sw.Elapsed;
            double elapsedSeconds = sw.Elapsed.TotalSeconds;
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
            writer.WriteLine(msgValue);

            lineNumber++;

            if (lineNumber >= nextFlushLine)
            {
                writer.Flush();
                nextFlushLine = lineNumber + 1000;

                if (lineNumber % 10000 == 0)
                    Console.Write($"\r  Lines written: {lineNumber}");
            }

            if (intervalMs > 0)
            {
                if (intervalMs < 16)
                {
                    var target = sw.ElapsedMilliseconds + intervalMs;
                    while (sw.ElapsedMilliseconds < target)
                        Thread.SpinWait(100);
                }
                else
                {
                    Thread.Sleep(intervalMs);
                }
            }
        }

        writer.Flush();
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
            "  -i, --interval <ms>     Log output interval in milliseconds (default: 1)\n" +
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
