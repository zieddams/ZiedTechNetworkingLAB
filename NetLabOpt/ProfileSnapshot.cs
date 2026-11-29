using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class AdapterPropertySnapshot
{
    [JsonPropertyName("keyword")] public string RegistryKeyword { get; set; } = string.Empty;
    [JsonPropertyName("value")] public string RegistryValue { get; set; } = string.Empty;
    [JsonPropertyName("display")] public string DisplayValue { get; set; } = string.Empty;
}

public sealed class NetworkSnapshot
{
    [JsonPropertyName("capturedAtUtc")] public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("adapterName")] public string AdapterName { get; set; } = string.Empty;
    [JsonPropertyName("adapterDescription")] public string AdapterDescription { get; set; } = string.Empty;
    [JsonPropertyName("interfaceGuid")] public string InterfaceGuid { get; set; } = string.Empty;
    [JsonPropertyName("linkSpeedText")] public string LinkSpeedText { get; set; } = string.Empty;
    [JsonPropertyName("mtu")] public int Mtu { get; set; }
    [JsonPropertyName("dnsServers")] public List<string> DnsServers { get; set; } = new();
    [JsonPropertyName("tcpGlobalRaw")] public string TcpGlobalRaw { get; set; } = string.Empty;
    [JsonPropertyName("rscEnabled")] public bool RscEnabled { get; set; } = true;
    [JsonPropertyName("powerSchemeGuid")] public string PowerSchemeGuid { get; set; } = string.Empty;
    [JsonPropertyName("powerPlanChanged")] public bool PowerPlanChanged { get; set; }
    [JsonPropertyName("wlanAutoconfigDisabled")] public bool WlanAutoconfigDisabled { get; set; }
    [JsonPropertyName("adapterProperties")] public List<AdapterPropertySnapshot> AdapterProperties { get; set; } = new();

    public AdapterPropertySnapshot? Find(string keyword) =>
        AdapterProperties.Find(p => string.Equals(p.RegistryKeyword, keyword, StringComparison.OrdinalIgnoreCase));
}

public static class ProfileSnapshot
{
    private const string AdapterTemplate = """
$ErrorActionPreference='Stop'
$name='__NAME__'
$ad=Get-NetAdapter -Name $name
$props=@(Get-NetAdapterAdvancedProperty -Name $name | ForEach-Object { [pscustomobject]@{ k=$_.RegistryKeyword; v=($_.RegistryValue -join ','); d=$_.DisplayValue } })
$ipc=Get-NetIPConfiguration -InterfaceAlias $name
$dns=@($ipc.DNSServer | Where-Object { $_.AddressFamily -eq 2 } | ForEach-Object { $_.ServerAddresses } | Select-Object -Unique)
[pscustomobject]@{ name=$ad.Name; desc=$ad.InterfaceDescription; guid=$ad.InterfaceGuid; link=$ad.LinkSpeed; mtu=$ad.MtuSize; dns=($dns -join ';'); props=$props } | ConvertTo-Json -Depth 6 -Compress
""";

    private sealed class PsAdapterDto
    {
        public string? name { get; set; }
        public string? desc { get; set; }
        public string? guid { get; set; }
        public string? link { get; set; }
        public int mtu { get; set; }
        public string? dns { get; set; }
        public List<PsPropDto>? props { get; set; }
    }

    private sealed class PsPropDto
    {
        public string? k { get; set; }
        public string? v { get; set; }
        public string? d { get; set; }
    }

    public static NetworkSnapshot Capture(string adapterName, string snapshotPath)
    {
        var snapshot = Read(adapterName);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(snapshotPath))!);
        File.WriteAllText(snapshotPath,
            JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
        return snapshot;
    }

    /// <summary>Read the live adapter/TCP state without writing a snapshot file.</summary>
    public static NetworkSnapshot Read(string adapterName)
    {
        string safe = adapterName.Replace("'", "''");
        string json = RunPowerShell(AdapterTemplate.Replace("__NAME__", safe)).Trim();

        var dto = JsonSerializer.Deserialize<PsAdapterDto>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidOperationException("Could not read adapter information from PowerShell.");

        var snapshot = new NetworkSnapshot
        {
            CapturedAtUtc = DateTime.UtcNow,
            AdapterName = dto.name ?? adapterName,
            AdapterDescription = dto.desc ?? string.Empty,
            InterfaceGuid = dto.guid ?? string.Empty,
            LinkSpeedText = dto.link ?? string.Empty,
            Mtu = dto.mtu,
            DnsServers = string.IsNullOrWhiteSpace(dto.dns)
                ? new List<string>()
                : new List<string>(dto.dns.Split(';', StringSplitOptions.RemoveEmptyEntries)),
            PowerSchemeGuid = GetPowerSchemeGuid()
        };

        foreach (var p in dto.props ?? new List<PsPropDto>())
        {
            if (string.IsNullOrWhiteSpace(p.k)) continue;
            snapshot.AdapterProperties.Add(new AdapterPropertySnapshot
            {
                RegistryKeyword = p.k,
                RegistryValue = p.v ?? string.Empty,
                DisplayValue = p.d ?? string.Empty
            });
        }

        snapshot.TcpGlobalRaw = RunProcess("netsh", "int tcp show global");
        snapshot.RscEnabled = DetectRscEnabled(snapshot.TcpGlobalRaw);
        return snapshot;
    }

    public static NetworkSnapshot? Load(string snapshotPath)
    {
        if (!File.Exists(snapshotPath)) return null;
        return JsonSerializer.Deserialize<NetworkSnapshot>(File.ReadAllText(snapshotPath));
    }

    public static void Save(NetworkSnapshot snapshot, string snapshotPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(snapshotPath))!);
        File.WriteAllText(snapshotPath,
            JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Read the current raw registry value of one adapter property.</summary>
    public static string? GetAdapterProperty(string adapterName, string keyword)
    {
        string safeName = adapterName.Replace("'", "''");
        string safeKey = keyword.Replace("'", "''");
        string ps =
            $"$p=Get-NetAdapterAdvancedProperty -Name '{safeName}' -RegistryKeyword '{safeKey}' " +
            "| Select-Object -First 1; if ($p) { ($p.RegistryValue -join ',') }";
        string output = RunPowerShell(ps).Trim();
        return string.IsNullOrWhiteSpace(output) ? null : output;
    }

    public static string GetPowerSchemeGuid()
    {
        string output = RunProcess("powercfg", "/getactivescheme");
        int idx = output.IndexOf("GUID", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return string.Empty;
        string rest = output[(idx + 4)..];
        int colon = rest.IndexOf(':');
        if (colon < 0) colon = rest.IndexOf(' ');
        if (colon < 0) return string.Empty;
        string tail = rest[(colon + 1)..].Trim();
        int space = tail.IndexOf(' ');
        return (space > 0 ? tail[..space] : tail).Trim();
    }

    public static bool DetectRscEnabled(string rawTcpGlobal)
    {
        foreach (var line in rawTcpGlobal.Split('\n'))
        {
            string l = line.Trim();
            if (l.Length == 0) continue;
            if (l.Contains("RSC", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("réception de segment", StringComparison.OrdinalIgnoreCase))
            {
                string lower = l.ToLowerInvariant();
                if (lower.Contains("disabled") || lower.Contains("désactiv") || lower.Contains("desactiv"))
                    return false;
                return true;
            }
        }
        return true; // Windows default
    }

    public static string RunPowerShell(string script)
    {
        const string prologue = "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8\n";
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(prologue + script));
        return RunProcess("powershell", $"-NoProfile -NonInteractive -EncodedCommand {encoded}");
    }

    public static string RunProcess(string fileName, string arguments)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            }
        };
        proc.Start();
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
    }
}
