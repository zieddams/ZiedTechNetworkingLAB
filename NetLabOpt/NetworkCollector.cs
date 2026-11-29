using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Data.Sqlite;

public class NetworkCollector
{
    private readonly IList<string> _hosts;
    private readonly int _timeoutMs;
    private readonly string _dbPath;
    private readonly string _connectionString;

    public NetworkCollector(IConfiguration config)
    {
        _hosts = config.GetSection("Hosts").Get<IList<string>>() ?? new List<string>();
        _timeoutMs = config.GetValue<int>("PingTimeoutMs", 1000);
        string configuredDb = config.GetValue<string>("DatabasePath") ?? "metrics.db";
        _dbPath = Path.IsPathRooted(configuredDb)
            ? configuredDb
            : Path.Combine(AppContext.BaseDirectory, configuredDb);
        _connectionString = $"Data Source={_dbPath}";
        EnsureDatabase();
    }

    private void EnsureDatabase()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        var cmd = conn.CreateCommand();
        cmd.CommandText = @"CREATE TABLE IF NOT EXISTS PingResults(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            TimestampUtc TEXT,
            Host TEXT,
            RttMs INTEGER,
            Success INTEGER
        );";
        cmd.ExecuteNonQuery();
    }

    public void Collect()
    {
        // Use the native DLL when it actually loads; otherwise fall back to .NET Ping.
        bool useNative = NativePingWrapper.IsAvailable;

        foreach (var host in _hosts)
        {
            int rtt = -1;
            bool success = false;

            if (useNative)
            {
                success = NativePingWrapper.TryPing(host, _timeoutMs, out rtt);
            }
            else
            {
                try
                {
                    using var ping = new System.Net.NetworkInformation.Ping();
                    var reply = ping.Send(host, _timeoutMs);
                    success = reply.Status == System.Net.NetworkInformation.IPStatus.Success;
                    rtt = success ? (int)reply.RoundtripTime : -1;
                }
                catch
                {
                    success = false;
                    rtt = -1;
                }
            }

            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            var cmd = conn.CreateCommand();
            cmd.CommandText = @"INSERT INTO PingResults (TimestampUtc, Host, RttMs, Success)
                               VALUES (@ts, @host, @rtt, @succ);";
            cmd.Parameters.AddWithValue("@ts", DateTime.UtcNow.ToString("o"));
            cmd.Parameters.AddWithValue("@host", host);
            cmd.Parameters.AddWithValue("@rtt", rtt);
            cmd.Parameters.AddWithValue("@succ", success ? 1 : 0);
            cmd.ExecuteNonQuery();
            Console.WriteLine($"  {host,-15} | RTT: {(success ? $"{rtt} ms" : "FAIL")} | Mode: {(useNative ? "Native" : "Managed")}");
        }
    }}
