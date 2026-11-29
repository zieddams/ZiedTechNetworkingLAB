using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;

public class HostBenchmarkResult
{
    public string Host { get; set; } = string.Empty;
    public int Sent { get; set; }
    public int Received { get; set; }
    public double LossPercent => Sent == 0 ? 0 : (Sent - Received) * 100.0 / Sent;
    public int MinMs { get; set; }
    public double AvgMs { get; set; }
    public int P50Ms { get; set; }
    public int P95Ms { get; set; }
    public int MaxMs { get; set; }
    public double JitterMs { get; set; }
}

public static class LatencyBenchmark
{
    public static List<HostBenchmarkResult> Run(IEnumerable<string> hosts, int samples = 20, int timeoutMs = 1000, int delayMs = 100)
    {
        bool useNative = NativePingWrapper.IsAvailable;
        var results = new List<HostBenchmarkResult>();

        Console.WriteLine($"Running {samples}-sample dual-hop benchmark (Mode: {(useNative ? "Native C" : "Managed .NET")})...");
        Console.WriteLine("--------------------------------------------------------------------------");
        Console.WriteLine($"{"Host",-16} | {"Min",5} | {"Avg",6} | {"p50",5} | {"p95",5} | {"Max",5} | {"Jitter",7} | {"Loss",5}");
        Console.WriteLine("--------------------------------------------------------------------------");

        foreach (var host in hosts)
        {
            var rtts = new List<int>();
            for (int i = 0; i < samples; i++)
            {
                bool ok;
                int rtt;

                if (useNative)
                {
                    ok = NativePingWrapper.TryPing(host, timeoutMs, out rtt);
                }
                else
                {
                    try
                    {
                        using var ping = new Ping();
                        var reply = ping.Send(host, timeoutMs);
                        ok = reply.Status == IPStatus.Success;
                        rtt = ok ? (int)reply.RoundtripTime : -1;
                    }
                    catch
                    {
                        ok = false;
                        rtt = -1;
                    }
                }

                if (ok && rtt >= 0) rtts.Add(rtt);
                if (i + 1 < samples && delayMs > 0) Thread.Sleep(delayMs);
            }

            var res = Summarize(host, samples, rtts);
            results.Add(res);

            if (res.Received > 0)
            {
                Console.WriteLine(
                    $"{res.Host,-16} | {res.MinMs,4}m | {res.AvgMs,5:F1}m | {res.P50Ms,4}m | {res.P95Ms,4}m | {res.MaxMs,4}m | {res.JitterMs,6:F1}m | {res.LossPercent,4:F0}%");
            }
            else
            {
                Console.WriteLine($"{res.Host,-16} |   --  |    --  |   --  |   --  |   --  |     --  | 100%");
            }
        }
        Console.WriteLine("--------------------------------------------------------------------------");
        return results;
    }

    private static HostBenchmarkResult Summarize(string host, int sent, List<int> rtts)
    {
        var result = new HostBenchmarkResult
        {
            Host = host,
            Sent = sent,
            Received = rtts.Count
        };

        if (rtts.Count == 0) return result;

        // Calculate mean absolute consecutive delta as jitter before sorting
        double jitterSum = 0;
        for (int i = 1; i < rtts.Count; i++)
        {
            jitterSum += Math.Abs(rtts[i] - rtts[i - 1]);
        }
        result.JitterMs = rtts.Count > 1 ? jitterSum / (rtts.Count - 1) : 0;

        var sorted = rtts.OrderBy(x => x).ToList();
        result.MinMs = sorted[0];
        result.MaxMs = sorted[^1];
        result.AvgMs = sorted.Average();
        result.P50Ms = Percentile(sorted, 0.50);
        result.P95Ms = Percentile(sorted, 0.95);
        return result;
    }

    private static int Percentile(List<int> sorted, double p)
    {
        int idx = (int)Math.Ceiling(p * sorted.Count) - 1;
        idx = Math.Clamp(idx, 0, sorted.Count - 1);
        return sorted[idx];
    }
}
