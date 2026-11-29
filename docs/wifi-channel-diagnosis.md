# Wi-Fi Channel Diagnosis - TOPNET VN020-F6

Date: 2026-11-29
Status: investigation complete, **no changes applied**

## 1. Summary

The router is broadcasting on **2.4 GHz channel 3**, and a neighbour access point
(`TT_1600_EXT2.4G`) is on **channel 4 at 75-81% signal**. A 20 MHz channel occupies
~16-22 MHz of spectrum (802.11n OFDM ~16.25 MHz + guard; 802.11b DSSS 22 MHz) while
channels are spaced only **5 MHz apart**, so two channels **1 apart** (3 vs 4)
overlap almost completely. The result is visible in the link itself:

| Metric | Value | What it should be at this signal level |
|--------|-------|----------------------------------------|
| Signal | 63-66% (-66 dBm) | -66 dBm is usable |
| Current PHY rate (Rx/Tx) | **58.5 / 43.3 Mbps** | 117-144 Mbps (2x2, 20 MHz, MCS6-7) |
| Negotiated MCS | ~MCS2-3 | MCS6-7 |
| Gateway latency under load | avg 131 ms, peaks 522 ms | < 30 ms |
| Loss to 1.1.1.1 under load | 20% | 0% |

The radio is delivering roughly **half the throughput it should achieve**, which is
the signature of co-channel/adjacent-channel interference rather than weak signal.

## 2. Confirmed hardware and line facts

| Item | Value | Evidence |
|------|-------|----------|
| Router | **TOPNET VDSL Router VN020-F6** (TP-Link, Realtek RTL8671, model 8671x) | UPnP `igdevicedesc.xml` |
| Wi-Fi | **2.4 GHz only, N300 class** (no 5 GHz radio) | VN020 series datasheet + no 5 GHz BSS from the router |
| WAN sync | **20,970,496 bps down / 2,097,152 bps up** (~21 / 2 Mbps) | UPnP `WANCommonInterfaceConfig:GetCommonLinkProperties` |
| Client | Intel Wi-Fi 6 AX201, driver 24.80.0.2 (2026-09-16) | `Get-NetAdapter` |
| Current BSS | `TOPNET_5CA0`, BSSID `c0:06:c3:e9:5c:a0`, channel 3, 802.11n | `netsh wlan show interfaces` |

Consequences:

- No client-side or router setting can exceed **~2.5 MB/s** on this line.
- The **5 GHz network is not the router**. `TT_1600_EXT5G` (channel 52, 802.11ac) is a
  separate dual-band device: its 2.4 GHz and 5 GHz BSSIDs are `80:3f:5d:f7:bc:ba` and
  `80:3f:5d:f7:bc:bb`. The user confirmed it belongs to a **neighbour**.
- The router's web UI is unreachable while the line is saturated by downloads
  (port 80 accepts the TCP connection but never answers). It must be configured
  when the link is idle.

## 3. Airspace survey (5 scans, merged)

Command: `dotnet run -- --survey --scans 5 --delay 4`

| SSID | BSSID | Band | Ch | Signal | Radio | Channel use |
|------|-------|------|----|--------|-------|-------------|
| TT_1600_EXT2.4G | 80:3f:5d:f7:bc:ba | 2.4 | **4** | **75%** | 802.11n | 0% |
| TOPNET_5CA0 (ours) | c0:06:c3:e9:5c:a0 | 2.4 | **3** | 63% | 802.11n | - |
| TOPNET_56D8 | 34:e8:94:9c:56:d8 | 2.4 | 9 | 60% | 802.11n | - |
| TT_1600_EXT5G | 80:3f:5d:f7:bc:bb | 5 | 52 | 50% | 802.11ac | 1% |
| NVR083a2f11bd8c | 08:3a:2f:11:bd:8c | 2.4 | 13 | 46% | 802.11n | - |
| Tunisie_Telecom-2.4G-DBE4 | a0:9f:7a:74:db:e4 | 2.4 | 1 | 33% | 802.11ax | 29% |

Interference score (weighted signal of overlapping APs, lower is better):

| Ch | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 |
|----|---|---|---|---|---|---|---|---|---|----|----|----|----|
| Score | **63.0** | 71.4 | 79.8 | 88.2 | 78.6 | 69.0 | 66.0 | 63.0 | 69.2 | 66.4 | **63.6** | 60.8 | 58.0 |

- Channel 3 is one of the **worst** choices: it sits 5 MHz from the 75% neighbour.
- Channels 1 and 11 are the only viable standard choices. Their raw scores are close
  (63.0 vs 63.6 in the fullest scan), and the ranking flips depending on which
  neighbours are visible.
- Channel 1 also shares its channel with a 33% ax AP that reports **29% channel
  utilization** when it is visible; the score adds that busy time, which pushes
  channel 1 down.
- Channel 13 scores best (58.0) but is an edge channel: co-channel with the NVR,
  not supported by every device, and lower regulatory margin. Not recommended.
- Channel 6 is worse (69.0) because it is squeezed between the channel-4 and
  channel-9 neighbours.

> **Scan caveat:** the table above is from the fullest 5-scan run. Later runs while
> the link was busy returned only 3-4 APs because Windows/driver scan throttling
> gives a partial list; the channel-9 and channel-1 neighbours were not always
> visible. Re-run `--survey --scans 5` when the link is idle before treating the
> scores as final.

| Channel | Avoids | Still close to |
|---------|--------|----------------|
| **1** | channel 9 (8 channels away, ~50 dB) | channel 4 (3 channels away, ~7 dB only); shares channel 1 with the 33% ax AP when it is visible |
| **11** | channel 4 (7 channels away, ~50 dB) | channel 9 (2 channels away, ~2 dB) and channel 13 (2 channels away, ~2 dB) |

**Decision: test channel 11 first, then channel 1.** The one *confirmed* always-on
interferer is the ~80% neighbour on channel 4. Channel 11 puts ~50 dB between you
and it; channel 1 puts only ~7 dB. The caveat is a possible channel-9 neighbour
(`TOPNET_56D8`, seen in some scans): channel 9 is 2 channels from channel 11 (~2 dB)
but 8 channels from channel 1. Only a scan taken **when the link is idle**, and the
A/B measurement, can confirm which neighbours are really there. If channel 11 is not
better, switch to channel 1; if a scan confirms a strong channel-9 AP, weigh
channel 1 first.

### Why adjacent channels hurt: attenuation by channel separation

For 20 MHz OFDM transmitters, a neighbour is attenuated by its channel-number
distance (IEEE 802.11; "attenuation by channel spacing for 20 MHz (OFDM)"):

| Channel separation | 0 | 1 | 2 | 3 | 4 | 5 or more |
|--------------------|---|---|---|---|---|-----------|
| Attenuation (dB) | 0 | 0.3-0.6 | 1.8-2.5 | 6.6-8.2 | 23.5-35 | 49.9-53.2 |

- The "non-overlapping" set **1/6/11** has separation 5 (and 10), but it only works
  if the *other* APs also use 1/6/11. **A neighbour on channel 4 breaks channels 1
  and 6.**
- **Your router is on channel 3, separation 1 from the ~80% neighbour on channel 4:
  only ~0.5 dB attenuation.** The neighbour's signal stays above the carrier-sense
  threshold and your radio defers to it constantly. This is the current fault.
- Channel 11 has separation 7 from channel 4 (~50 dB); channel 1 has separation 3
  (~7 dB); channel 8 has separation 4 (~24-35 dB) but separation 1 from channel 9.
- Interference that does not cross the carrier-sense threshold (**~-78 dBm**) mostly
  causes deferral, not bit errors; a receiver needs roughly **20 dB more signal than
  the interference** to hold its modulation.

## 4. Recommended fix (router-side)

> This is the only change that can remove the interference. It cannot be done from
> Windows, and it will drop Wi-Fi for ~30-60 seconds. Do it **after** the League
> install and the Ollama download have finished.

### 4.1 Router settings - TOPNET VN020-F6

1. Connect by Ethernet if possible (otherwise the Wi-Fi drop is expected).
2. Open `http://192.168.1.1` and log in with the super-admin account
   (TOPNET's default for this model is `topadmin` / `topadmin`).
3. Go to **Configuration > WLAN > Basic** (French UI: *Configuration > WLAN > De base*).
4. Set:

   | Setting | Value |
   |---------|-------|
   | Wireless interface | Enabled |
   | Mode | `2.4 GHz (B/G/N)` (keep mixed; `N only` only if every device supports N) |
   | Channel | **11** (static, not Auto) |
   | Channel Width | **20 MHz** |
   | SSID | unchanged (`TOPNET_5CA0`) |
   | Security | unchanged (WPA2-PSK AES) |

5. Open the advanced wireless page and confirm:

   | Setting | Value |
   |---------|-------|
   | WMM | **Enabled** (required for 802.11n rates above 54 Mbps) |
   | Short GI | **Enabled** |
   | Transmit power | **High / 100%** |
   | Beacon interval | 100 ms (default) |
   | DTIM | 1-3 (default) |

6. Apply. The router may reboot; reconnect when `TOPNET_5CA0` reappears.
7. Verify: `netsh wlan show interfaces` must show **channel 11**.

### 4.2 If channel 11 is not better, try channel 1

The scan cannot see the neighbours' channel width (20 vs 40 MHz), so the ranking
has some uncertainty. Channel 11 and 1 are close. The correct choice is the one that
measures better:

0. Run `dotnet run -- --survey --scans 5` when the link is idle and confirm whether
   the channel-9 neighbour (`TOPNET_56D8`) is actually present.
1. Benchmark on channel 11 (section 5).
2. Change the router to channel 1, reconnect, benchmark again.
3. Keep the better channel; the other is the rollback.

### 4.3 Do not change

- SSID or password (would force every device to reconnect).
- Security mode.
- `N only` unless all devices are 802.11n or newer.
- 40 MHz: on 2.4 GHz it doubles the overlap with neighbours and is a net loss here.

## 5. Verification protocol (after installs finish)

Run the same tests at the same time of day, with nothing else using the link.

```cmd
cd C:\Users\ziedd\Desktop\ZiedTechNetworkingLAB\NetLabOpt

:: 1. Link state
netsh wlan show interfaces

:: 2. Idle latency (gateway + internet), 3 runs
dotnet run -- --benchmark

:: 3. Single-stream download to a known host (line cap ~2.5 MB/s)
dotnet run -- --download <url> --connections 1 --bytes 20971520

:: 4. Loaded latency: ping the gateway while a download runs
ping -n 60 192.168.1.1
```

Success criteria (idle, same position):

| Metric | Target |
|--------|--------|
| PHY rate Rx/Tx | >= 117 Mbps |
| Gateway p95 | < 10 ms |
| Internet p95 (1.1.1.1) | < 40 ms |
| Loss | 0% |
| Single-stream download | 2.0-2.4 MB/s |

If the channel change fixes the PHY rate but loaded latency is still high, the next
step is the router's **Bandwidth Control / QoS** page: cap the line at ~90% of the
sync rate (about 19 Mbps down / 1.9 Mbps up) so the router's queue does not build
up during downloads. That trades a little download speed for stable gaming latency.

## 6. Rollback

Router-side only:

1. `http://192.168.1.1` > **Configuration > WLAN > Basic**.
2. Set **Channel** back to **Auto** (or to **3** if that is what it was).
3. Apply.

No Windows setting is changed by this plan. The gaming profile is separate and is
rolled back by `rollback_network.cmd`.

## 7. Open items

- `NVR083a2f11bd8c` (channel 13, 46%): ownership not confirmed. If it is the user's
  NVR, disable its setup Wi-Fi AP - it removes an interferer for free. If it is a
  neighbour's, it is only 10 MHz from channel 11, which is another reason to keep
  channel 1 as the fallback.
- `TT_1600_EXT2.4G` is a neighbour's device: it cannot be reconfigured. Channel 11
  keeps 35 MHz of separation; channel 1 keeps 15 MHz.
- Router placement: -66 dBm at the PC is mediocre. Moving the router higher and
  away from walls/metal can add several dB, but it is a physical change and is not
  part of this plan.
- The scan is taken from the PC's location, not the router's. A neighbour that is
  strong at the PC may be weaker at the router, so the A/B test remains the judge.

## 8. Why not just use 5 GHz?

The VN020-F6 has no 5 GHz radio. The only 5 GHz BSS visible is the neighbour's
extender at 50-62% signal, on DFS channel 52. Connecting to a neighbour's network is
not an option, and adding a 5 GHz access point would be a hardware change, which is
out of scope.

## 9. Sources (web research, no paid API)

- TP-Link, *Brief introduction of Wireless Channel, Channel Width and DFS*, FAQ 4309,
  https://www.tp-link.com/us/support/faq/4309 - 5 MHz spacing, 22 MHz width, 1/6/11,
  HT20 preferred over HT40 on 2.4 GHz, WMM, Short GI, only one non-overlapping 40 MHz.
- TP-Link, *Steps to Change Wireless Settings on a TP-Link Router*, FAQ 3085,
  https://www.tp-link.com/us/support/faq/3085 - Channel / Channel Width / Mode; WMM.
- TP-Link Service Provider, FAQ 788, https://service-provider.tp-link.com/faq/788 - same.
- TP-Link (service provider), *TP-Link Wireless Settings Guide*, FAQ 4481 -
  https://www.tp-link.com/us/support/faq/4481.
- TOPNET, *Configuration wifi sur le modem TPLINK* - https://www.topnet.tn/ -
  login `topadmin`, menu *Configuration > WLAN > De base*, channel, mode `2.4 GHz (B/G/N)`.
- Wikipedia, *List of WLAN channels*, https://en.wikipedia.org/wiki/List_of_WLAN_channels -
  14 channels, 5 MHz spacing, DSSS 22 MHz vs OFDM 16.25 MHz + guard, 1/6/11, 40 MHz
  bonding on 2.4 GHz, attenuation-by-separation table, carrier-sense ~-76 to -80 dBm,
  ~20 dB signal-to-interference, channels 12/13 regulatory notes.
- Wikipedia, *2.4 GHz radio use* (redirect from *Electromagnetic interference at 2.4
  GHz*), https://en.wikipedia.org/wiki/Electromagnetic_interference_at_2.4_GHz -
  interference is usually deferral not bit errors; microwave/Bluetooth/Zigbee/USB3
  sources; EIRP limits.

Local, open-source, no paid services:

- `dotnet run -- --survey` in this repo (forces `WlanScan`; read-only).
- `netsh wlan show networks mode=bssid` and `netsh wlan show interfaces`.
- Windows `netsh wlan`, `ping`, `tracert`, `Test-NetConnection`.
- Wireshark (free) if packet-level capture is ever needed.
- On other platforms: WiFi Analyzer (open-source Android), LinSSID, Kismet.

Note: the `websearch` tool returned HTTP 402 in this session, so sources above were
fetched directly with `webfetch`. No external paid API was used.
