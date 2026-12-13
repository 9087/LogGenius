# Reproducing LogGenius workloads

Build both projects from the repository root in PowerShell. The generator runs independently of the viewer.

```powershell
dotnet build LogGenius.sln -c Release
dotnet build LogGenius.StressTest -c Release
$generator = Resolve-Path LogGenius.StressTest/bin/Release/net6.0/LogGenius.StressTest.exe
$viewer = Resolve-Path LogGenius/bin/Release/net6.0-windows/LogGenius.exe
$run = New-Item -ItemType Directory -Path ("LogGenius.StressTest/bin/" + [guid]::NewGuid())
& $generator --scenario large-file -o $run
& $viewer "$run/StressTest.log" --perf-output "$run/load.csv"
```

Use a fresh directory for each run. The generator truncates its log on startup. The viewer creates new reports only. Close the viewer normally to finish the JSON summary. For live tests start the generator in a separate terminal and open the file while it is growing. Use the same window size, scale, filters, and build configuration when comparing runs.

| Scenario | Default workload | Viewer action |
| --- | --- | --- |
| steady | 60,000 lines at 1 ms intervals | Follow the tail |
| burst | 60 bursts of 10,000 lines | Scroll up, then return to the bottom |
| large-file | 1 million lines at full speed | Open after generation |
| long-line | 1,000 lines with 100,000 extra characters each | Inspect long rows |
| endurance | 3.6 million lines at 1 ms intervals | Monitor memory over time |
| timeline | 100,000 lines with Load and Queue records | Open Timeline and zoom |
| filtering | 500 lines every 50 ms for 200,000 lines | Switch between Renderer and Physics, then try a regex |
| background | 5,000 lines every 500 ms for 600,000 lines | Deactivate the window and return after 30 seconds |

Pass `--scenario NAME` and override any preset with `-n`, `-i`, `--burst` or `--padding`. Use `--split-ms 100` to flush a partial line and pause before completing it. Use `--flush 1` for per-line flushing. Timings are targets and short intervals can coalesce. Start small for long runs because the viewer retains all history.

## Reports

Use `--perf` for a timestamped CSV in the current directory or `--perf-output PATH` for a unique filename. Sampling is off by default. CSV rows cover about one second each. CPU is normalized to logical processor count. GC counts are cumulative. Read and UI rates count completed lines. Pending excludes any batch currently being applied. Flush time covers synchronous batch processing. Dispatcher delay measures a background-priority callback with at most one outstanding probe, sampled every 100 ms. A zero maximum can also mean no callback completed during that interval. The adjacent `.csv.json` file summarizes completed probes in milliseconds. These measurements exclude actual frame presentation.

Use `--scenario timeline --burst 10 -i 20 --uniform-time` for simulated 2 ms sampling with ten lines written per burst. Without `--uniform-time`, timestamps reflect actual write times. With `-i 0 --uniform-time`, simulated time advances 1 ms per line. Sub-millisecond intervals share timestamps at millisecond resolution.
