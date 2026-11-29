using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.Extensions.Configuration;

try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* redirected output */ }

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .Build();

string adapterName = config.GetValue<string>("AdapterName") ?? "Wi-Fi";
string snapshotPath = Path.Combine(AppContext.BaseDirectory, config.GetValue<string>("SnapshotPath") ?? "snapshot.json");
var hosts = config.GetSection("Hosts").Get<List<string>>() ?? new List<string> { "192.168.1.1", "1.1.1.1", "8.8.8.8" };
int timeoutMs = config.GetValue<int>("PingTimeoutMs", 1000);
int intervalSec = config.GetValue<int>("PingIntervalSec", 10);

bool hasArg(string flag) => Array.Exists(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

string? getOpt(string name)
{
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            return args[i + 1];
        if (args[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
            return args[i][(name.Length + 1)..];
    }
    return null;
}

if (hasArg("--report"))
{
    NetworkReport.Print(adapterName);
    return;
}

if (hasArg("--snapshot"))
{
    var snap = ProfileSnapshot.Capture(adapterName, snapshotPath);
    Console.WriteLine($"Snapshot saved to {snapshotPath}");
    Console.WriteLine($"  adapter properties : {snap.AdapterProperties.Count}");
    Console.WriteLine($"  TCP RSC            : {(snap.RscEnabled ? "enabled" : "disabled")}");
    Console.WriteLine($"  power plan         : {snap.PowerSchemeGuid}");
    return;
}

if (hasArg("--survey"))
{
    int scans = int.TryParse(getOpt("--scans"), out int sc) ? sc : 3;
    int delay = int.TryParse(getOpt("--delay"), out int dl) ? dl : 5;
    string report = getOpt("--out") ??
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "docs", "channel-survey.md"));
    ChannelSurvey.Run(adapterName, scans, delay, report);
    return;
}

if (hasArg("--benchmark"))
{
    LatencyBenchmark.Run(hosts, samples: 20, timeoutMs: timeoutMs, delayMs: 100);
    return;
}

if (hasArg("--optimize-gaming"))
{
    bool runBench = !hasArg("--no-bench");
    if (runBench)
    {
        Console.WriteLine("=== BEFORE OPTIMIZATION ===");
        LatencyBenchmark.Run(hosts, samples: 15, timeoutMs: timeoutMs, delayMs: 100);
    }

    bool disableScan = hasArg("--no-scan");
    bool highPerformance = hasArg("--power-plan");

    if (NetworkOptimizer.ApplyGamingProfile(adapterName, snapshotPath, disableScan, highPerformance))
    {
        if (runBench)
        {
            Thread.Sleep(3000);
            Console.WriteLine();
            Console.WriteLine("=== AFTER OPTIMIZATION ===");
            LatencyBenchmark.Run(hosts, samples: 15, timeoutMs: timeoutMs, delayMs: 100);
        }
    }
    return;
}

if (hasArg("--rollback"))
{
    NetworkOptimizer.Rollback(snapshotPath);
    return;
}

if (hasArg("--stats"))
{
    int minutes = int.TryParse(getOpt("--minutes"), out int m) ? m : 60;
    string db = config.GetValue<string>("DatabasePath") ?? "metrics.db";
    string dbFull = Path.IsPathRooted(db) ? db : Path.Combine(AppContext.BaseDirectory, db);
    MetricsStats.Print(dbFull, minutes);
    return;
}

string? downloadUrl = getOpt("--download");
if (downloadUrl != null)
{
    int connections = int.TryParse(getOpt("--connections"), out int c) ? c : 8;
    long bytes = long.TryParse(getOpt("--bytes"), out long b) ? b : 20L * 1024 * 1024;
    string? outPath = getOpt("--out");
    await DownloadAccelerator.RunAsync(downloadUrl, connections, bytes, outPath, hasArg("--baseline-only"));
    return;
}

bool runOnce = hasArg("--once");
string dllPath = Path.Combine(AppContext.BaseDirectory, "NativePing.dll");
bool usingNative = File.Exists(dllPath);

Console.WriteLine("====================================");
Console.WriteLine("  ZiedTech Network Collector");
Console.WriteLine("====================================");
Console.WriteLine($"Native DLL : {(usingNative ? "FOUND (native ICMP)" : "NOT FOUND (.NET fallback)")}");
Console.WriteLine($"Interval   : {intervalSec}s | Adapter: {adapterName}");
Console.WriteLine($"Database   : {config.GetValue<string>("DatabasePath") ?? "metrics.db"}");
Console.WriteLine("Commands   : --report | --survey [--scans N] [--delay S] | --benchmark | --snapshot | --stats [--minutes N]");
Console.WriteLine("             --optimize-gaming [--no-scan] [--power-plan] [--no-bench]");
Console.WriteLine("             --rollback");
Console.WriteLine("             --download <url> [--connections N] [--bytes N] [--out file]");
Console.WriteLine("             --once");
Console.WriteLine("------------------------------------");

var collector = new NetworkCollector(config);

while (true)
{
    collector.Collect();
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] Collected ping samples.");
    if (runOnce) break;
    Thread.Sleep(intervalSec * 1000);
}
