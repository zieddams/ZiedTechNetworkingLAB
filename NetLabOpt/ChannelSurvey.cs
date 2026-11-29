using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public sealed class WifiAp
{
    public string Ssid { get; set; } = string.Empty;
    public string Bssid { get; set; } = string.Empty;
    public string Band { get; set; } = string.Empty;
    public int Channel { get; set; }
    public int Signal { get; set; }
    public string Radio { get; set; } = string.Empty;
    public int Utilization { get; set; } = -1;
    public int Stations { get; set; } = -1;

    public bool Is5Ghz => Band.Contains('5');
    public bool Is24Ghz => !Is5Ghz && Channel >= 1 && Channel <= 14;
}

public static class ChannelSurvey
{
    private static readonly int[] Candidate24 = { 1, 6, 11, 13 };
    private static readonly int[] NonDfs5 = { 36, 40, 44, 48 };

    public static void Run(string adapterName, int scans, int delaySeconds, string reportPath)
    {
        scans = Math.Clamp(scans, 1, 10);
        // A forced WLAN scan needs a few seconds to complete; anything shorter
        // just reads the previous cache and produces a partial list.
        delaySeconds = Math.Clamp(delaySeconds, 4, 30);

        Console.WriteLine($"Scanning the airspace {scans} time(s), {delaySeconds}s apart ...");
        var merged = new Dictionary<string, WifiAp>(StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i <= scans; i++)
        {
            // netsh only reports the cached BSS list. Force a real scan first,
            // otherwise a connected adapter can return just one or two APs.
            ForceScan();
            Thread.Sleep(delaySeconds * 1000);

            string output = ProfileSnapshot.RunProcess("netsh", "wlan show networks mode=bssid");
            foreach (var ap in ParseScan(output))
            {
                if (string.IsNullOrWhiteSpace(ap.Bssid)) continue;
                if (!merged.TryGetValue(ap.Bssid, out var existing))
                {
                    merged[ap.Bssid] = ap;
                }
                else
                {
                    if (ap.Signal > existing.Signal) existing.Signal = ap.Signal;
                    if (ap.Channel > 0) existing.Channel = ap.Channel;
                    if (!string.IsNullOrWhiteSpace(ap.Band)) existing.Band = ap.Band;
                    if (!string.IsNullOrWhiteSpace(ap.Radio)) existing.Radio = ap.Radio;
                    if (ap.Utilization >= 0) existing.Utilization = ap.Utilization;
                    if (ap.Stations >= 0) existing.Stations = ap.Stations;
                    if (!string.IsNullOrWhiteSpace(ap.Ssid)) existing.Ssid = ap.Ssid;
                }
            }
            Console.WriteLine($"  scan {i}/{scans}: {merged.Count} access point(s) seen");
            if (i < scans) Thread.Sleep(delaySeconds * 1000);
        }

        var aps = merged.Values
            .OrderByDescending(a => a.Signal)
            .ThenBy(a => a.Channel)
            .ToList();

        var (ourSsid, ourBssid) = ParseConnected(ProfileSnapshot.RunProcess("netsh", "wlan show interfaces"));
        var ourAp = aps.FirstOrDefault(a => a.Bssid.Equals(ourBssid, StringComparison.OrdinalIgnoreCase));

        Console.WriteLine();
        Console.WriteLine("================ CHANNEL SURVEY ================");
        Console.WriteLine($"Adapter : {adapterName}");
        Console.WriteLine($"Connected: {ourSsid}  {ourBssid}  " +
                          (ourAp != null ? $"ch {ourAp.Channel}  {ourAp.Signal}%  {ourAp.Radio}" : "(not seen in scan)"));
        Console.WriteLine();
        Console.WriteLine($"{"SSID",-28} | {"BSSID",-18} | {"Band",5} | {"Ch",3} | {"Signal",6} | {"Radio",-9} | Use");
        Console.WriteLine(new string('-', 96));

        foreach (var ap in aps)
        {
            string tag = ap.Bssid.Equals(ourBssid, StringComparison.OrdinalIgnoreCase) ? " <== ours" : "";
            string use = ap.Utilization >= 0 ? $"{ap.Utilization}%" : "-";
            Console.WriteLine($"{Truncate(ap.Ssid, 28),-28} | {ap.Bssid,-18} | {(ap.Is5Ghz ? "5" : "2.4"),5} | " +
                              $"{ap.Channel,3} | {ap.Signal,5}% | {Truncate(ap.Radio, 9),-9} | {use}{tag}");
        }

        var neighbours24 = aps
            .Where(a => a.Is24Ghz && !a.Bssid.Equals(ourBssid, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var scores = new List<(int Channel, double Score)>();
        int best = 0;
        string recommendation;

        if (neighbours24.Count == 0)
        {
            Console.WriteLine();
            Console.WriteLine("No 2.4 GHz neighbours visible in this scan.");
            Console.WriteLine("Windows can return a partial cached list, so no channel is recommended.");
            Console.WriteLine("Re-run with --scans 5 after the link is idle to get a full survey.");
            recommendation =
                "No 2.4 GHz neighbours were visible, so this scan is incomplete.\n" +
                "No channel recommendation is made. Re-run the survey with more scans.";
        }
        else
        {
            Console.WriteLine();
            Console.WriteLine("2.4 GHz interference score (lower is better, excludes our own AP):");
            foreach (int ch in Enumerable.Range(1, 13))
                scores.Add((ch, Score24(ch, aps, ourBssid)));

            // Rank the three non-overlapping standard channels.
            var ranked = new[] { 1, 6, 11 }
                .OrderBy(ch => scores.First(s => s.Channel == ch).Score)
                .ToList();
            int bestByScore = ranked[0];
            double bestByScoreValue = scores.First(s => s.Channel == bestByScore).Score;

            double edgeScore = scores.First(s => s.Channel == 13).Score;
            var strongest = neighbours24.OrderByDescending(a => a.Signal).First();
            int recommended = bestByScore;

            // The scan cannot see whether the strongest neighbour uses 40 MHz, which
            // would cover the closer channel completely. When the top two standard
            // channels are close, prefer the one farther from that neighbour.
            if (scores.First(s => s.Channel == ranked[1]).Score - bestByScoreValue <= 10.0 &&
                Math.Abs(ranked[1] - strongest.Channel) > Math.Abs(bestByScore - strongest.Channel))
            {
                recommended = ranked[1];
            }
            best = recommended;

            foreach (var (channel, score) in scores)
            {
                string mark = "";
                if (channel == 13) mark = "  (edge, not recommended)";
                else if (!Candidate24.Contains(channel)) mark = "  (not 1/6/11/13)";
                Console.WriteLine($"  ch {channel,2} : {score,7:F1}{mark}");
            }
            if (edgeScore < bestByScoreValue - 5)
                Console.WriteLine($"  note: ch 13 scores better ({edgeScore:F1}) but is an edge channel " +
                                  "(compatibility, band edge, possible NVR); not recommended.");
            Console.WriteLine($"  best by score: ch {bestByScore} ({bestByScoreValue:F1})");
            Console.WriteLine(recommended == bestByScore
                ? $"  first test   : ch {recommended}"
                : $"  first test   : ch {recommended} - farther from the {strongest.Signal}% neighbour on ch {strongest.Channel}");

            recommendation = BuildRecommendation(best, scores, aps, ourBssid);
        }

        var five = aps.Where(a => a.Is5Ghz).ToList();
        if (five.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("5 GHz access points:");
            foreach (var ap in five)
                Console.WriteLine($"  {Truncate(ap.Ssid, 28),-28} ch {ap.Channel,3}  {ap.Signal,3}%  {ap.Radio}");
            int best5 = NonDfs5.OrderBy(ch => Score5(ch, five)).First();
            Console.WriteLine($"  Recommended non-DFS 5 GHz channel: {best5}");
        }

        Console.WriteLine();
        Console.WriteLine(recommendation);
        Console.WriteLine("================================================");

        WriteReport(reportPath, adapterName, ourSsid, ourBssid, ourAp, aps, scores, best, recommendation);
        Console.WriteLine($"Report written to {Path.GetFullPath(reportPath)}");
    }

    private static string BuildRecommendation(
        int best, List<(int Channel, double Score)> scores, List<WifiAp> aps, string ourBssid)
    {
        var sb = new StringBuilder();
        double bestScore = scores.First(s => s.Channel == best).Score;
        sb.AppendLine($"Recommended 2.4 GHz channel: {best}  (score {bestScore:F1})");
        sb.AppendLine("Set the TOPNET VN020-F6 to this static channel, 20 MHz width, WMM on.");

        int runnerUp = new[] { 1, 6, 11 }
            .Where(ch => ch != best)
            .OrderBy(ch => scores.First(s => s.Channel == ch).Score)
            .First();
        double runnerUpScore = scores.First(s => s.Channel == runnerUp).Score;
        sb.AppendLine($"Alternative: channel {runnerUp} (score {runnerUpScore:F1}) - test it if {best} is not better.");
        sb.AppendLine("The scan can be partial while the link is busy; re-run it when idle before deciding.");

        var strong = aps.Where(a => a.Is24Ghz && a.Signal >= 60 &&
                                    !a.Bssid.Equals(ourBssid, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(a => a.Signal)
                        .ToList();
        if (strong.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Strong overlapping neighbours to avoid:");
            foreach (var ap in strong)
                sb.AppendLine($"  {ap.Ssid} on channel {ap.Channel} ({ap.Signal}%)");
        }

        return sb.ToString().TrimEnd();
    }

    private static double Score24(int candidate, List<WifiAp> aps, string ourBssid)
    {
        double score = 0;
        foreach (var ap in aps)
        {
            if (!ap.Is24Ghz) continue;
            if (ap.Bssid.Equals(ourBssid, StringComparison.OrdinalIgnoreCase)) continue;

            int diff = Math.Abs(candidate - ap.Channel);
            if (diff > 4) continue;

            double weight = 1.0 - diff / 5.0; // 1.0 same channel, 0.2 at +/-4
            score += ap.Signal * weight;

            // A co-channel AP that reports high channel utilization steals airtime
            // even at moderate signal; count that busy time as extra interference.
            if (diff == 0 && ap.Utilization > 0)
                score += ap.Utilization;
        }
        return score;
    }

    private static double Score5(int candidate, List<WifiAp> aps)
    {
        double score = 0;
        foreach (var ap in aps)
        {
            int diff = Math.Abs(candidate - ap.Channel);
            if (diff > 4) continue;
            score += ap.Signal * (1.0 - diff / 5.0);
        }
        return score;
    }

    private static List<WifiAp> ParseScan(string output)
    {
        var list = new List<WifiAp>();
        string ssid = string.Empty;
        WifiAp? ap = null;

        foreach (var raw in output.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;

            var mSsid = Regex.Match(line, @"^SSID\s+\d+\s*:\s*(.*)$", RegexOptions.IgnoreCase);
            if (mSsid.Success)
            {
                ssid = Clean(mSsid.Groups[1].Value);
                continue;
            }

            var mBssid = Regex.Match(line, @"^BSSID\s+\d+\s*:\s*([0-9a-fA-F:]{17})", RegexOptions.IgnoreCase);
            if (mBssid.Success)
            {
                ap = new WifiAp { Ssid = ssid, Bssid = mBssid.Groups[1].Value.ToLowerInvariant() };
                list.Add(ap);
                continue;
            }

            if (ap == null) continue;

            var mSignal = Regex.Match(line, @"^Signal\s*:\s*(\d+)\s*%", RegexOptions.IgnoreCase);
            if (mSignal.Success) { ap.Signal = int.Parse(mSignal.Groups[1].Value, CultureInfo.InvariantCulture); continue; }

            var mChannel = Regex.Match(line, @"^(?:Canal|Channel)\s*:\s*(\d+)", RegexOptions.IgnoreCase);
            if (mChannel.Success) { ap.Channel = int.Parse(mChannel.Groups[1].Value, CultureInfo.InvariantCulture); continue; }

            var mBand = Regex.Match(line, @"^(?:Bande|Band)\s*:\s*(.+)$", RegexOptions.IgnoreCase);
            if (mBand.Success) { ap.Band = Clean(mBand.Groups[1].Value); continue; }

            var mRadio = Regex.Match(line, @"^(?:Type de radio|Radio type)\s*:\s*(.+)$", RegexOptions.IgnoreCase);
            if (mRadio.Success) { ap.Radio = Clean(mRadio.Groups[1].Value); continue; }

            var mUtil = Regex.Match(line, @"^(?:Utilisation du canal|Channel utilization)\s*:\s*(\d+)", RegexOptions.IgnoreCase);
            if (mUtil.Success) { ap.Utilization = int.Parse(mUtil.Groups[1].Value, CultureInfo.InvariantCulture); continue; }

            var mStations = Regex.Match(line, @"^(?:Stations connectées|Connected stations)\s*:\s*(\d+)", RegexOptions.IgnoreCase);
            if (mStations.Success) { ap.Stations = int.Parse(mStations.Groups[1].Value, CultureInfo.InvariantCulture); continue; }
        }

        return list;
    }

    private static (string Ssid, string Bssid) ParseConnected(string output)
    {
        string ssid = string.Empty;
        string bssid = string.Empty;

        foreach (var raw in output.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;

            var mSsid = Regex.Match(line, @"^SSID\s*:\s*(.+)$", RegexOptions.IgnoreCase);
            if (mSsid.Success && string.IsNullOrEmpty(ssid))
            {
                ssid = Clean(mSsid.Groups[1].Value);
                continue;
            }

            // The BSSID label is localized ("Point d'accès d'identificateur SSID ..."),
            // so instead of matching the wording, take the first MAC that follows the SSID.
            if (string.IsNullOrEmpty(ssid) || !string.IsNullOrEmpty(bssid)) continue;
            if (line.Contains("physique", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("physical", StringComparison.OrdinalIgnoreCase)) continue;

            var mBssid = Regex.Match(line, @":\s*((?:[0-9a-fA-F]{2}:){5}[0-9a-fA-F]{2})\s*$");
            if (mBssid.Success)
                bssid = mBssid.Groups[1].Value.ToLowerInvariant();
        }

        return (ssid, bssid);
    }

    private static void WriteReport(
        string path, string adapterName, string ourSsid, string ourBssid, WifiAp? ourAp,
        List<WifiAp> aps, List<(int Channel, double Score)> scores, int best, string recommendation)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Wi-Fi Channel Survey - {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();
        sb.AppendLine($"- Adapter: {adapterName}");
        sb.AppendLine($"- Connected: {ourSsid} / {ourBssid}");
        if (ourAp != null)
            sb.AppendLine($"- Current channel: {ourAp.Channel} ({ourAp.Band}), signal {ourAp.Signal}%, radio {ourAp.Radio}");
        sb.AppendLine();
        sb.AppendLine("## Visible access points");
        sb.AppendLine();
        sb.AppendLine("| SSID | BSSID | Band | Channel | Signal | Radio | Channel use |");
        sb.AppendLine("|------|-------|------|---------|--------|-------|-------------|");
        foreach (var ap in aps)
        {
            string use = ap.Utilization >= 0 ? $"{ap.Utilization}%" : "-";
            sb.AppendLine($"| {ap.Ssid} | {ap.Bssid} | {(ap.Is5Ghz ? "5 GHz" : "2.4 GHz")} | {ap.Channel} | {ap.Signal}% | {ap.Radio} | {use} |");
        }

        if (scores.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## 2.4 GHz interference score");
            sb.AppendLine();
            sb.AppendLine("| Channel | Score |");
            sb.AppendLine("|---------|-------|");
            foreach (var (channel, score) in scores)
                sb.AppendLine($"| {channel} | {score:F1} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Recommendation");
        sb.AppendLine();
        sb.AppendLine("```");
        sb.AppendLine(recommendation);
        sb.AppendLine("```");

        if (best > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Router steps (TOPNET VN020-F6)");
            sb.AppendLine();
            sb.AppendLine("1. Open http://192.168.1.1 and log in with your super-admin account.");
            sb.AppendLine("2. Go to **Configuration > WLAN > Basic**.");
            sb.AppendLine("3. Set **Channel** to the recommended static value (not Auto).");
            sb.AppendLine("4. Set **Mode** to `2.4 GHz (B/G/N)` (or `N only` if every device supports N).");
            sb.AppendLine("5. Set **Channel Width** to `20 MHz` if the page exposes it.");
            sb.AppendLine("6. Enable **WMM** under the advanced wireless settings.");
            sb.AppendLine("7. Apply, then reboot the router if it asks.");
        }

        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        File.WriteAllText(path, sb.ToString());
    }

    private static string Clean(string value) =>
        value.Replace('\u00A0', ' ').Trim();

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "~";

    // --- Forced WLAN scan -------------------------------------------------
    // netsh only reads the cached BSS list. WlanScan asks the driver for a
    // fresh scan, otherwise a connected adapter can silently return 1-2 APs.

    private static void ForceScan()
    {
        IntPtr handle = IntPtr.Zero;
        IntPtr interfaceList = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0) return;
            if (WlanEnumInterfaces(handle, IntPtr.Zero, out interfaceList) != 0) return;

            int count = Marshal.ReadInt32(interfaceList);
            if (count <= 0) return;

            IntPtr first = IntPtr.Add(interfaceList, 8);
            var info = Marshal.PtrToStructure<WlanInterfaceInfo>(first);
            WlanScan(handle, ref info.InterfaceGuid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
            // Scanning is best-effort; the caller still reads the cached list.
        }
        finally
        {
            if (interfaceList != IntPtr.Zero) WlanFreeMemory(interfaceList);
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanInterfaceInfo
    {
        public Guid InterfaceGuid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Description;

        public int State;
    }

    [DllImport("wlanapi.dll")]
    private static extern int WlanOpenHandle(
        uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr handle);

    [DllImport("wlanapi.dll")]
    private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern int WlanEnumInterfaces(
        IntPtr handle, IntPtr reserved, out IntPtr interfaceList);

    [DllImport("wlanapi.dll")]
    private static extern int WlanScan(
        IntPtr handle, ref Guid interfaceGuid, IntPtr ssid, IntPtr ieData, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
