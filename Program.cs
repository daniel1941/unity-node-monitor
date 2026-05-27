using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using UnityNodeMonitor;

if (args.Contains("--init"))
{
    var adbPath = args.SkipWhile(a => a != "--adb").Skip(1).FirstOrDefault() ?? "adb";
    Environment.Exit(await ConfigGenerator.RunAsync(adbPath));
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "UnityNodeMonitor");

builder.Services.Configure<MonitorOptions>(builder.Configuration.GetSection("Monitor"));
builder.Services.Configure<TelegramOptions>(builder.Configuration.GetSection("Telegram"));

builder.Services.AddSingleton<AdbRunner>();
builder.Services.AddSingleton<HealthChecker>();
builder.Services.AddSingleton<DeviceStateTracker>();
builder.Services.AddSingleton<TelegramNotifier>();
builder.Services.AddHostedService<Worker>();

builder.Build().Run();
