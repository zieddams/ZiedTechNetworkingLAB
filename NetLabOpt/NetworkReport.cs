using System;
using System.Collections.Generic;
using System.Linq;

public static class NetworkReport
{
    private static readonly string[] LowLatencyKeys =
    {
        "*PacketCoalescing",
        "MIMOPowerSaveMode",
        "RoamAggressiveness",
        "ThroughputBoosterEnabled",
        "RoamingPreferredBandType",
        "ChannelWidth24",
        "ChannelWidth52",
        "IEEE11nMode",
        "uAPSDSupport"
    };

    public static void Print(string adapterName)
    {
        NetworkSnapshot snap;
        try
        {
            snap = ProfileSnapshot.Read(adapterName);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ERROR] Could not read adapter '{adapterName}': {ex.Message}");
            return;
        }

        Console.WriteLine("================ NETWORK SPEC REPORT ================");
        Console.WriteLine($"Adapter      : {snap.AdapterDescription}  ({snap.AdapterName})");
        Console.WriteLine($"Link speed   : {snap.LinkSpeedText}");
        Console.WriteLine($"MTU          : {snap.Mtu}");
        Console.WriteLine($"DNS          : {(snap.DnsServers.Count == 0 ? "(none)" : string.Join(", ", snap.DnsServers))}");
        Console.WriteLine($"Gateway      : {GetDefaultGateway()}");
        Console.WriteLine($"Power plan   : {DescribePowerPlan(snap.PowerSchemeGuid)}");

        var wlan = ParseWlan(ProfileSnapshot.RunProcess("netsh", "wlan show interfaces"));
        if (wlan.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("--- Wi-Fi link ---");
            Console.WriteLine($"SSID         : {Pick(wlan, "SSID")}");
            Console.WriteLine($"Band         : {Pick(wlan, "Bande", "Band")}");
            Console.WriteLine($"Channel      : {Pick(wlan, "Canal", "Channel")}");
            Console.WriteLine($"Radio type   : {Pick(wlan, "Type de radio", "Radio type")}");
            Console.WriteLine($"Signal       : {Pick(wlan, "Signal")}   RSSI {Pick(wlan, "Rssi")}");
            Console.WriteLine($"Rx / Tx      : {Pick(wlan, "Réception (Mbits/s)", "Receive rate (Mbps)")} / " +
                              $"{Pick(wlan, "Transmission (Mbits/s)", "Transmit rate (Mbps)")} Mbps");
        }

        Console.WriteLine();
        Console.WriteLine("--- TCP global ---");
        foreach (var line in snap.TcpGlobalRaw.Split('\n'))
        {
            string l = line.Trim();
            if (l.Length == 0) continue;
            if (l.StartsWith("Recherche", StringComparison.OrdinalIgnoreCase) ||
                l.StartsWith("Paramètres", StringComparison.OrdinalIgnoreCase) ||
                l.StartsWith("-----", StringComparison.Ordinal))
                continue;
            Console.WriteLine($"  {l}");
        }

        Console.WriteLine();
        Console.WriteLine("--- Low-latency adapter properties ---");
        foreach (var key in LowLatencyKeys)
        {
            var p = snap.Find(key);
            if (p == null) continue;
            Console.WriteLine($"  {p.RegistryKeyword,-26} = {p.RegistryValue,-6} ({p.DisplayValue})");
        }

        Console.WriteLine("=====================================================");
    }

    public static string GetDefaultGateway()
    {
        string output = ProfileSnapshot.RunPowerShell(
            "(Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | " +
            "Select-Object -First 1 -ExpandProperty NextHop)");
        return output.Trim();
    }

    private static string DescribePowerPlan(string guid)
    {
        if (string.IsNullOrWhiteSpace(guid)) return "(unknown)";
        string name = guid.ToLowerInvariant() switch
        {
            "381b4222-f694-41f0-9685-ff5bb260df2e" => "Balanced",
            "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" => "High performance",
            "a1841308-3541-4fab-bc81-f71556f20b4a" => "Power saver",
            "e9a42b02-d5df-448d-aa00-03f14749eb61" => "Ultimate performance",
            _ => "Custom"
        };
        return $"{name} ({guid})";
    }

    private static Dictionary<string, string> ParseWlan(string raw)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in raw.Split('\n'))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string key = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();
            if (key.Length == 0 || value.Length == 0) continue;
            result[key] = value;
        }
        return result;
    }

    private static string Pick(Dictionary<string, string> map, params string[] keys)
    {
        foreach (var key in keys)
            if (map.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                return value;
        return "(n/a)";
    }
}
