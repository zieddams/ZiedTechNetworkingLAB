using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Principal;

[SupportedOSPlatform("windows")]
public static class NetworkOptimizer
{
    /// <summary>
    /// Adapter properties changed by the low-latency gaming profile.
    /// Values are the driver's raw RegistryValue strings.
    /// </summary>
    public static readonly (string Keyword, string Value, string Label)[] GamingProfile =
    {
        ("*PacketCoalescing",        "0", "Packet Coalescing (disable batching)"),
        ("MIMOPowerSaveMode",        "3", "MIMO Power Save (SMPS disabled)"),
        ("RoamAggressiveness",       "0", "Roaming Aggressiveness (minimum)"),
        ("ThroughputBoosterEnabled", "1", "Throughput Booster (enable)")
    };

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool ApplyGamingProfile(
        string adapterName,
        string snapshotPath,
        bool disableWlanAutoconfig = false,
        bool highPerformancePowerPlan = false)
    {
        if (!File.Exists(snapshotPath))
        {
            Console.WriteLine($"No snapshot yet - capturing original state to {snapshotPath} ...");
            ProfileSnapshot.Capture(adapterName, snapshotPath);
        }

        if (!IsAdministrator())
        {
            Console.WriteLine("[BLOCKED] Administrator rights are required to change adapter/TCP settings.");
            Console.WriteLine("          Right-click Terminal (or PowerShell) -> Run as administrator, then run:");
            Console.WriteLine("          dotnet run -- --optimize-gaming");
            return false;
        }

        Console.WriteLine($"Applying gaming low-latency profile on '{adapterName}' ...");
        int changed = 0;

        foreach (var (keyword, value, label) in GamingProfile)
        {
            string? before = ProfileSnapshot.GetAdapterProperty(adapterName, keyword);
            if (before == null)
            {
                Console.WriteLine($"  [SKIP] {keyword} is not exposed by this adapter.");
                continue;
            }

            SetAdapterProperty(adapterName, keyword, value);
            string? after = ProfileSnapshot.GetAdapterProperty(adapterName, keyword);
            bool ok = string.Equals(after, value, StringComparison.OrdinalIgnoreCase);
            Console.WriteLine($"  [{(ok ? "OK" : "FAIL")}] {label}: {before} -> {after}");
            if (ok) changed++;
        }

        Console.WriteLine("Disabling global TCP RSC (receive segment coalescing) ...");
        string rscOut = ProfileSnapshot.RunProcess("netsh", "int tcp set global rsc=disabled").Trim();
        Console.WriteLine($"  {rscOut}");

        if (disableWlanAutoconfig)
        {
            Console.WriteLine("Suspending background WLAN scans for this session ...");
            string wlanOut = ProfileSnapshot.RunProcess(
                "netsh", $"wlan set autoconfig enabled=no interface=\"{adapterName}\"").Trim();
            Console.WriteLine($"  {wlanOut}");
            var snap = ProfileSnapshot.Load(snapshotPath);
            if (snap != null)
            {
                snap.WlanAutoconfigDisabled = true;
                ProfileSnapshot.Save(snap, snapshotPath);
            }
        }

        if (highPerformancePowerPlan)
        {
            var snap = ProfileSnapshot.Load(snapshotPath);
            if (snap != null && !string.IsNullOrWhiteSpace(snap.PowerSchemeGuid))
            {
                Console.WriteLine("Switching to the High Performance power plan ...");
                string outText = ProfileSnapshot.RunProcess("powercfg", "/setactive SCHEME_MIN").Trim();
                Console.WriteLine($"  {(string.IsNullOrWhiteSpace(outText) ? "OK" : outText)}");
                snap.PowerPlanChanged = true;
                ProfileSnapshot.Save(snap, snapshotPath);
            }
        }

        Console.WriteLine($"Gaming profile applied ({changed}/{GamingProfile.Length} adapter properties confirmed).");
        Console.WriteLine($"Rollback any time with: dotnet run -- --rollback");
        return true;
    }

    public static bool Rollback(string snapshotPath)
    {
        var snapshot = ProfileSnapshot.Load(snapshotPath);
        if (snapshot == null)
        {
            Console.WriteLine($"No snapshot found at {snapshotPath}. Nothing to roll back.");
            return false;
        }

        if (!IsAdministrator())
        {
            Console.WriteLine("[BLOCKED] Administrator rights are required to restore adapter/TCP settings.");
            Console.WriteLine("          Run from an elevated terminal: dotnet run -- --rollback");
            return false;
        }

        Console.WriteLine($"Restoring snapshot captured {snapshot.CapturedAtUtc:u} for '{snapshot.AdapterName}' ...");

        foreach (var (keyword, _, label) in GamingProfile)
        {
            var original = snapshot.Find(keyword);
            if (original == null)
            {
                Console.WriteLine($"  [SKIP] {keyword} was not present in the snapshot.");
                continue;
            }
            SetAdapterProperty(snapshot.AdapterName, keyword, original.RegistryValue);
            string? after = ProfileSnapshot.GetAdapterProperty(snapshot.AdapterName, keyword);
            bool ok = string.Equals(after, original.RegistryValue, StringComparison.OrdinalIgnoreCase);
            Console.WriteLine($"  [{(ok ? "OK" : "FAIL")}] {label}: restored to {original.RegistryValue} (now {after})");
        }

        string rsc = snapshot.RscEnabled ? "enabled" : "disabled";
        Console.WriteLine($"Restoring TCP RSC={rsc} ...");
        Console.WriteLine($"  {ProfileSnapshot.RunProcess("netsh", $"int tcp set global rsc={rsc}").Trim()}");

        if (snapshot.WlanAutoconfigDisabled)
        {
            Console.WriteLine("Re-enabling WLAN autoconfig ...");
            Console.WriteLine($"  {ProfileSnapshot.RunProcess("netsh", $"wlan set autoconfig enabled=yes interface=\"{snapshot.AdapterName}\"").Trim()}");
        }

        if (snapshot.PowerPlanChanged && !string.IsNullOrWhiteSpace(snapshot.PowerSchemeGuid))
        {
            Console.WriteLine($"Restoring power plan {snapshot.PowerSchemeGuid} ...");
            Console.WriteLine($"  {ProfileSnapshot.RunProcess("powercfg", $"/setactive {snapshot.PowerSchemeGuid}").Trim()}");
        }

        Console.WriteLine("Rollback complete.");
        return true;
    }

    private static void SetAdapterProperty(string adapterName, string keyword, string value)
    {
        string safeName = adapterName.Replace("'", "''");
        string safeKey = keyword.Replace("'", "''");
        string safeValue = value.Replace("'", "''");
        string ps =
            $"Set-NetAdapterAdvancedProperty -Name '{safeName}' " +
            $"-RegistryKeyword '{safeKey}' -RegistryValue '{safeValue}' -NoRestart";
        string output = ProfileSnapshot.RunPowerShell(ps).Trim();
        if (!string.IsNullOrWhiteSpace(output))
            Console.WriteLine($"    {output}");
    }
}
