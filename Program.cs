using ECWatchdog;
using Microsoft.Extensions.Logging.EventLog;

// "ECWatchdog.exe --check" runs a single probe in the console and exits (for testing the patterns).
bool checkOnce = args.Any(a => a.Equals("--check", StringComparison.OrdinalIgnoreCase));

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args.Where(a => !a.Equals("--check", StringComparison.OrdinalIgnoreCase)).ToArray(),
    ContentRootPath = AppContext.BaseDirectory,
});

builder.Services.AddWindowsService(o => o.ServiceName = "ECWatchdog");
builder.Services.Configure<WatchdogOptions>(builder.Configuration.GetSection("Watchdog"));
builder.Services.Configure<EventLogSettings>(s => { s.SourceName = "ECWatchdog"; s.LogName = "Application"; });

var logDir = Environment.ExpandEnvironmentVariables(
    builder.Configuration["Watchdog:LogDirectory"] ?? @"%ProgramData%\ECWatchdog");
builder.Logging.AddProvider(new FileLoggerProvider(Path.Combine(logDir, "watchdog.log")));

builder.Services.AddSingleton<PageProbe>();
builder.Services.AddSingleton<ServiceRestarter>();

if (checkOnce)
{
    using var host = builder.Build();
    var probe = host.Services.GetRequiredService<PageProbe>();
    var result = await probe.CheckAsync(CancellationToken.None);
    Console.WriteLine($"Result : {result.Status}");
    Console.WriteLine($"Detail : {result.Detail}");
    return result.Status == ProbeStatus.Healthy ? 0 : 1;
}

builder.Services.AddHostedService<Worker>();
await builder.Build().RunAsync();
return 0;
