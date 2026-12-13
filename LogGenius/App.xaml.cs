using LogGenius.Core;
using Serilog;
using System.Windows;

namespace LogGenius
{
    public partial class App : Application
    {
        private PerformanceReport? report;

        protected override void OnStartup(StartupEventArgs e)
        {
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .WriteTo.File("LogGenius.log", Serilog.Events.LogEventLevel.Debug)
                .WriteTo.Console()
                .CreateLogger();
            DispatcherUnhandledException += (Sender, EventArgs) =>
            {
                Log.Fatal(EventArgs.Exception.ToString());
                EventArgs.Handled = true;
                Application.Current.Shutdown();
            };
            AppDomain.CurrentDomain.UnhandledException += (Sender, EventArgs) =>
            {
                if (EventArgs.ExceptionObject is Exception Exception)
                {
                    Log.Fatal(Exception.ToString());
                }
                Application.Current.Shutdown();
            };
            try
            {
                Log.Information("Starting LogGenius application...");
                base.OnStartup(e);
                Manager.Instance.RegisterFromAssemblies(new Uri(AppDomain.CurrentDomain.BaseDirectory));
                Manager.Instance.StartUp();
                string? file = null, output = null;
                for (int i = 0; i < e.Args.Length; i++)
                {
                    if (e.Args[i] == "--perf")
                        output ??= $"perf-{DateTime.Now:yyyyMMdd-HHmmss}.csv";
                    else if (e.Args[i] == "--perf-output" && i + 1 < e.Args.Length)
                        output = e.Args[++i];
                    else
                        file ??= e.Args[i];
                }
                if (output != null)
                {
                    try { report = new PerformanceReport(Manager.Instance.Session, Dispatcher, output); }
                    catch (Exception ex) { Log.Error(ex, "Cannot start performance reporting"); }
                }
                if (file != null)
                    Manager.Instance.Session.OpenFile(file);
            }
            catch (Exception Exception)
            {
                Log.Fatal(Exception.ToString());
                Environment.Exit(0);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            report?.Dispose();
            Manager.Instance.SaveSettings();
            base.OnExit(e);
        }
    }
}
