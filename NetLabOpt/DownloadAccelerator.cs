using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;

/// <summary>
/// Multi-connection HTTP/HTTPS downloader and benchmark.
/// Splits a byte range across N parallel TCP streams, which recovers throughput
/// on high-latency / lossy links where a single stream cannot fill the pipe.
/// </summary>
public static class DownloadAccelerator
{
    private const int BufferSize = 81920;

    private sealed record RemoteMeta(long? Length, bool AcceptRanges);

    public static async Task RunAsync(string url, int connections, long maxBytes, string? outPath, bool baselineOnly)
    {
        connections = Math.Clamp(connections, 1, 32);

        using var handler = new SocketsHttpHandler
        {
            MaxConnectionsPerServer = connections,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NetLabOpt/1.0");

        var meta = await ProbeAsync(client, url);
        Console.WriteLine($"URL            : {url}");
        Console.WriteLine($"Remote size    : {(meta.Length.HasValue ? $"{meta.Length.Value / 1048576.0:F1} MB" : "unknown")}");
        Console.WriteLine($"Range support  : {(meta.AcceptRanges ? "yes" : "no")}");

        long total = meta.Length.HasValue ? Math.Min(meta.Length.Value, maxBytes) : maxBytes;
        if (total <= 0)
        {
            Console.WriteLine("Nothing to download.");
            return;
        }
        Console.WriteLine($"Test size      : {total / 1048576.0:F2} MB");

        Console.WriteLine();
        Console.WriteLine("--- Baseline: 1 connection ---");
        double single = await MeasureSingleAsync(client, url, total, meta.AcceptRanges,
            baselineOnly ? outPath : null);

        if (baselineOnly) return;

        if (!meta.AcceptRanges)
        {
            Console.WriteLine();
            Console.WriteLine("Server does not advertise Range support; multi-connection test skipped.");
            return;
        }

        Console.WriteLine();
        Console.WriteLine($"--- Accelerated: {connections} connections ---");
        double multi = await MeasureParallelAsync(client, url, total, connections, outPath);

        Console.WriteLine();
        Console.WriteLine("================ RESULT ================");
        Console.WriteLine($"1 connection   : {single,7:F2} MB/s");
        Console.WriteLine($"{connections} connections  : {multi,7:F2} MB/s");
        Console.WriteLine($"Speed-up       : {(single > 0.01 ? multi / single : 0),7:F2}x");
        Console.WriteLine("========================================");
    }

    private static async Task<RemoteMeta> ProbeAsync(HttpClient client, string url)
    {
        long? length = null;
        bool ranges = false;

        try
        {
            using var head = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead);
            if (resp.IsSuccessStatusCode)
            {
                length = resp.Content.Headers.ContentLength;
                ranges = resp.Headers.AcceptRanges.Contains("bytes");
            }
        }
        catch
        {
            // Some servers reject HEAD; fall through to the range probe.
        }

        if (length == null || !ranges)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Range = new RangeHeaderValue(0, 0);
                using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                if (resp.StatusCode == HttpStatusCode.PartialContent)
                {
                    ranges = true;
                    if (resp.Content.Headers.ContentRange?.Length is long len)
                        length = len;
                }
                else if (resp.IsSuccessStatusCode)
                {
                    length ??= resp.Content.Headers.ContentLength;
                }
            }
            catch
            {
                // Leave whatever we learned from HEAD.
            }
        }

        return new RemoteMeta(length, ranges);
    }

    private static async Task<double> MeasureSingleAsync(
        HttpClient client, string url, long total, bool ranges, string? outPath)
    {
        var sw = Stopwatch.StartNew();
        long bytes;

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (ranges)
            req.Headers.Range = new RangeHeaderValue(0, total - 1);

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync();

        if (outPath != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            await using var fs = File.Create(outPath);
            bytes = await DrainAsync(stream, fs, total);
        }
        else
        {
            bytes = await DrainAsync(stream, Stream.Null, total);
        }

        sw.Stop();
        double mbps = bytes / 1048576.0 / Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        Console.WriteLine($"  single     {bytes / 1048576.0,7:F2} MB in {sw.Elapsed.TotalSeconds,6:F2}s -> {mbps,7:F2} MB/s");
        return mbps;
    }

    private static async Task<double> MeasureParallelAsync(
        HttpClient client, string url, long total, int connections, string? outPath)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "netlabopt_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        long[] sizes = Split(total, connections);
        var tasks = new List<Task>();
        long cursor = 0;

        var sw = Stopwatch.StartNew();

        for (int i = 0; i < connections; i++)
        {
            long start = cursor;
            long size = sizes[i];
            cursor += size;
            if (size <= 0) continue;

            long end = start + size - 1;
            int index = i;
            tasks.Add(Task.Run(async () =>
            {
                string partPath = Path.Combine(tempDir, $"part_{index:D3}.bin");
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Range = new RangeHeaderValue(start, end);
                using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                if (resp.StatusCode != HttpStatusCode.PartialContent)
                    throw new InvalidOperationException(
                        $"Part {index}: expected 206 Partial Content, got {(int)resp.StatusCode}.");
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var fs = File.Create(partPath);
                long got = await DrainAsync(src, fs, size);
                if (got != size)
                    throw new IOException($"Part {index}: expected {size} bytes, received {got}.");
            }));
        }

        await Task.WhenAll(tasks);
        sw.Stop();

        long bytes = 0;
        for (int i = 0; i < connections; i++)
        {
            string partPath = Path.Combine(tempDir, $"part_{i:D3}.bin");
            if (File.Exists(partPath)) bytes += new FileInfo(partPath).Length;
        }

        if (outPath != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            await using var output = File.Create(outPath);
            for (int i = 0; i < connections; i++)
            {
                string partPath = Path.Combine(tempDir, $"part_{i:D3}.bin");
                if (!File.Exists(partPath)) continue;
                await using var part = File.OpenRead(partPath);
                await part.CopyToAsync(output);
            }
            Console.WriteLine($"  saved to {Path.GetFullPath(outPath)}");
        }

        try { Directory.Delete(tempDir, true); } catch { /* best effort */ }

        double mbps = bytes / 1048576.0 / Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        Console.WriteLine($"  parallel   {bytes / 1048576.0,7:F2} MB in {sw.Elapsed.TotalSeconds,6:F2}s -> {mbps,7:F2} MB/s");
        return mbps;
    }

    private static long[] Split(long total, int parts)
    {
        var result = new long[parts];
        long baseSize = total / parts;
        long remainder = total % parts;
        for (int i = 0; i < parts; i++)
            result[i] = baseSize + (i < remainder ? 1 : 0);
        return result;
    }

    private static async Task<long> DrainAsync(Stream source, Stream destination, long maxBytes)
    {
        byte[] buffer = new byte[BufferSize];
        long total = 0;
        while (total < maxBytes)
        {
            int want = (int)Math.Min(buffer.Length, maxBytes - total);
            int read = await source.ReadAsync(buffer.AsMemory(0, want));
            if (read <= 0) break;
            await destination.WriteAsync(buffer.AsMemory(0, read));
            total += read;
        }
        return total;
    }
}
