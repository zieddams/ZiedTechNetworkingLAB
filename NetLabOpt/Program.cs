using System;
using System.IO;
using System.Threading;
using Microsoft.Extensions.Configuration;

// Load config from appsettings.json
var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .Build();

int intervalSec = config.GetValue<int>("PingIntervalSec", 30);
string dllPath = Path.Combine(AppContext.BaseDirectory, "NativePing.dll");
bool usingNative = File.Exists(dllPath);

Console.WriteLine("====================================");
Console.WriteLine("  ZiedTech Network Collector");
Console.WriteLine("====================================");
Console.WriteLine($"Native DLL: {(usingNative ? "FOUND (using native ping)" : "NOT FOUND (using .NET fallback)")}");
Console.WriteLine($"Ping interval: {intervalSec}s");
Console.WriteLine($"Database: {config.GetValue<string>("DatabasePath", "metrics.db")}");
Console.WriteLine("Press Ctrl+C to stop.");
Console.WriteLine("------------------------------------");

bool runOnce = Array.Exists(args, a => a.Equals("--once", StringComparison.OrdinalIgnoreCase));

var collector = new NetworkCollector(config);

while (true)
{
    collector.Collect();
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] Collected ping samples.");
    if (runOnce) break;
    Thread.Sleep(intervalSec * 1000);
}
