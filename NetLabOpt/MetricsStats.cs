using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

public static class MetricsStats
{
    public static void Print(string dbPath, int minutes)
    {
        if (!File.Exists(dbPath))
        {
            Console.WriteLine($"No database at {dbPath} yet. Run a collection pass first (dotnet run -- --once).");
            return;
        }

        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();

        var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT Host, RttMs, Success FROM PingResults " +
            "WHERE TimestampUtc >= @since ORDER BY Host;";
        cmd.Parameters.AddWithValue("@since", DateTime.UtcNow.AddMinutes(-minutes).ToString("o"));

        var data = new Dictionary<string, (List<int> rtts, int total)>(StringComparer.OrdinalIgnoreCase);
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                string host = reader.GetString(0);
                int rtt = reader.GetInt32(1);
                bool ok = reader.GetInt32(2) != 0;

                if (!data.TryGetValue(host, out var entry))
                    entry = (new List<int>(), 0);

                entry.total++;
                if (ok && rtt >= 0) entry.rtts.Add(rtt);
                data[host] = entry;
            }
        }

        if (data.Count == 0)
        {
            Console.WriteLine($"No samples in the last {minutes} minute(s).");
            return;
        }

        Console.WriteLine($"Latency summary - last {minutes} minute(s) - {dbPath}");
        Console.WriteLine("--------------------------------------------------------------------------");
        Console.WriteLine($"{"Host",-16} | {"Samples",7} | {"Loss",5} | {"Min",5} | {"Avg",7} | {"p95",5} | {"Max",5}");
        Console.WriteLine("--------------------------------------------------------------------------");

        foreach (var (host, entry) in data.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var rtts = entry.rtts;
            if (rtts.Count == 0)
            {
                Console.WriteLine($"{host,-16} | {entry.total,7} | {100.0,4:F0}% |   --  |     --  |   --  |   --");
                continue;
            }

            var sorted = rtts.OrderBy(x => x).ToList();
            double loss = (entry.total - rtts.Count) * 100.0 / entry.total;
            int p95 = sorted[Math.Clamp((int)Math.Ceiling(0.95 * sorted.Count) - 1, 0, sorted.Count - 1)];

            Console.WriteLine(
                $"{host,-16} | {entry.total,7} | {loss,4:F0}% | {sorted[0],4}ms | {sorted.Average(),5:F1}ms | {p95,4}ms | {sorted[^1],4}ms");
        }

        Console.WriteLine("--------------------------------------------------------------------------");
    }
}
