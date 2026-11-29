# ZiedTechNetworkingLAB

A Windows home-lab network toolkit for measuring and improving **latency stability**
and **download throughput** without changing hardware.

The goal is to make gaming (League of Legends) and large downloads feel better by
fixing the local link and the TCP stack — every change is reversible.

## Components

| Component | Path | Purpose |
|-----------|------|---------|
| Native ICMP library | `NativePing/ping.c` | Low-overhead ping via `IcmpSendEcho`, resolves IPv4 literals **and** DNS names |
| .NET collector | `NetLabOpt/` | Continuous monitoring into SQLite, benchmarks, snapshots, optimizer, downloader |
| Build script | `build_native.cmd` | Compiles `NativePing.dll` with the VS 2022 Build Tools (`cl.exe`) |

The .NET app automatically uses the native DLL when it loads and falls back to
`System.Net.NetworkInformation.Ping` otherwise. It never throws because of a
missing/incompatible DLL.

## Build

```cmd
build_native.cmd          :: produces NativePing\Release\NativePing.dll
cd NetLabOpt
dotnet build
```

## Commands

```cmd
cd NetLabOpt

:: Live spec report: adapter, band/channel, signal, DNS, MTU, TCP settings
dotnet run -- --report

:: Wi-Fi channel survey with interference score and best-channel recommendation
dotnet run -- --survey [--scans 5] [--delay 4] [--out docs\channel-survey.md]

:: 20-sample dual-hop latency benchmark (gateway + internet)
dotnet run -- --benchmark

:: Save the current adapter/TCP state so every change can be undone
dotnet run -- --snapshot

:: Apply the low-latency gaming profile (needs Administrator)
dotnet run -- --optimize-gaming [--no-scan] [--power-plan] [--no-bench]

:: Undo everything captured in the snapshot (needs Administrator)
dotnet run -- --rollback

:: Multi-connection download benchmark / downloader
dotnet run -- --download <url> [--connections 8] [--bytes 20971520] [--out file]

:: One collection pass (writes to metrics.db)
dotnet run -- --once

:: History summary from the local SQLite database
dotnet run -- --stats [--minutes 60]

:: Continuous collection every PingIntervalSec
dotnet run
```

## One-click scripts

- `apply_gaming_profile.cmd` - self-elevates, applies the profile, shows before/after.
- `rollback_network.cmd` - self-elevates, restores the snapshot.

## What the gaming profile changes

All values are captured first, then restored by `--rollback`.

| Setting | From | To | Why |
|---------|------|----|-----|
| `*PacketCoalescing` | enabled | disabled | Stops batching packets, removes micro-jitter |
| `MIMOPowerSaveMode` | SMPS auto | SMPS disabled | Stops the radio sleeping between packets |
| `RoamAggressiveness` | 3. Moyenne | 1. Min. | Fewer background roaming scans |
| `ThroughputBoosterEnabled` | disabled | enabled | Better throughput on the link |
| TCP `rsc` | enabled | disabled | Less receive-side coalescing latency |
| WLAN autoconfig (`--no-scan`) | enabled | disabled | No background scans while gaming |
| Power plan (`--power-plan`) | Balanced | High performance | Stops CPU/Wi-Fi power throttling |

## Safety model

- `--snapshot` stores **all** adapter advanced properties, the raw `netsh int tcp show global`
  output, DNS, MTU and the active power-plan GUID in `snapshot.json`.
- `--optimize-gaming` refuses to run without Administrator rights.
- `--rollback` restores every value that was changed, re-enables WLAN autoconfig and
  restores the previous power plan.

## Findings on this machine (2026-11-29)

Measured while an Ollama model download and a League of Legends install were running,
so the absolute numbers are pessimistic, but the shape of the problem is clear:

- Router is a **TOPNET VN020-F6** (TP-Link/Realtek RTL8671), a **2.4 GHz-only N300**
  VDSL modem. The WAN sync rate reported over UPnP is **~21 Mbps down / 2 Mbps up**,
  so the line ceiling is about **2.5 MB/s**.
- Intel Wi-Fi 6 AX201 connected on **2.4 GHz, channel 3, 802.11n, ~63% signal (-66 dBm)**.
- A neighbour access point (`TT_1600_EXT2.4G`, confirmed not the user's) is on
  **channel 4 at 75-81% signal** — it overlaps channel 3 almost completely.
- The link has collapsed to **58.5 / 43.3 Mbps PHY (MCS2-3)** where -66 dBm should
  support 117-144 Mbps (2x2, 20 MHz, MCS6-7).
- Gateway (`192.168.1.1`) latency was **2-522 ms, avg 131 ms** with high jitter; `tracert`
  shows the delay already present at hop 1, so the bottleneck is the local Wi-Fi link,
  not the ISP.
- A **5 GHz 802.11ac** network (`TT_1600_EXT5G`, channel 52) is visible but it is the
  neighbour's extender, not the router.
- Adapter is in power-saving mode (SMPS auto, packet coalescing on, throughput booster
  off) and the machine is on the **Balanced** power plan.

### Highest-impact fixes (in order)

1. **Router: move from channel 3 to channel 11** (or 1), **20 MHz width**, WMM on.
   Channel 3 is 5 MHz from the 75% neighbour; channel 11 is 35 MHz away and does not
   overlap it, while channel 1 is only 15 MHz away. This is a router-side change and
   cannot be done by this software. See `docs/wifi-channel-diagnosis.md` for the exact
   steps and A/B protocol.
2. Run the gaming profile when the link is idle (radio power-save + roaming + RSC).
3. If loaded latency stays high after the channel fix, cap the router's bandwidth
   control at ~90% of the line rate to stop the queue building during downloads.
4. Use the multi-connection downloader for large files; on a lossy/high-latency link
   one TCP stream cannot fill the pipe.
