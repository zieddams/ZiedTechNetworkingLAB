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

- Intel Wi-Fi 6 AX201 connected on **2.4 GHz, channel 3, 802.11n, ~66% signal (-66 dBm)**.
- A neighbour access point (`TT_1600_EXT2.4G`) is on **channel 4 at 81% signal** — it
  overlaps channel 3 almost completely.
- Gateway (`192.168.1.1`) latency was **2–522 ms, avg 131 ms** with high jitter; `tracert`
  shows the delay already present at hop 1, so the bottleneck is the local Wi-Fi link,
  not the ISP.
- A **5 GHz 802.11ac** network (`TT_1600_EXT5G`, channel 52) is visible but not used.
- Adapter was in power-saving mode (SMPS auto, packet coalescing on, throughput booster off)
  and the machine was on the **Balanced** power plan.

### Highest-impact fixes (in order)

1. Run the gaming profile when the link is idle (radio power-save + roaming + RSC).
2. Move the router to channel **1 or 11** (channel 3 overlaps the neighbour on channel 4).
   This is a router-side change and cannot be done by this software.
3. If `TT_1600_EXT5G` is yours, connect to 5 GHz — far less interference.
4. Use the multi-connection downloader for large files; on a lossy/high-latency link
   one TCP stream cannot fill the pipe.
