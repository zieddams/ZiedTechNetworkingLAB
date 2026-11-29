# Wi-Fi Channel Survey - 2026-11-29 21:36

- Adapter: Wi-Fi
- Connected: TOPNET_5CA0 / c0:06:c3:e9:5c:a0
- Current channel: 3 (2,4 GHz), signal 62%, radio 802.11n

## Visible access points

| SSID | BSSID | Band | Channel | Signal | Radio | Channel use |
|------|-------|------|---------|--------|-------|-------------|
| TT_1600_EXT2.4G | 80:3f:5d:f7:bc:ba | 2.4 GHz | 4 | 72% | 802.11n | 0% |
| TOPNET_5CA0 | c0:06:c3:e9:5c:a0 | 2.4 GHz | 3 | 62% | 802.11n | - |
| TT_1600_EXT5G | 80:3f:5d:f7:bc:bb | 5 GHz | 52 | 46% | 802.11ac | 1% |

## 2.4 GHz interference score

| Channel | Score |
|---------|-------|
| 1 | 28,8 |
| 2 | 43,2 |
| 3 | 57,6 |
| 4 | 72,0 |
| 5 | 57,6 |
| 6 | 43,2 |
| 7 | 28,8 |
| 8 | 14,4 |
| 9 | 0,0 |
| 10 | 0,0 |
| 11 | 0,0 |
| 12 | 0,0 |
| 13 | 0,0 |

## Recommendation

```
Recommended 2.4 GHz channel: 11  (score 0,0)
Set the TOPNET VN020-F6 to this static channel, 20 MHz width, WMM on.
Alternative: channel 1 (score 28,8) - test it if 11 is not better.
The scan can be partial while the link is busy; re-run it when idle before deciding.

Strong overlapping neighbours to avoid:
  TT_1600_EXT2.4G on channel 4 (72%)
```

## Router steps (TOPNET VN020-F6)

1. Open http://192.168.1.1 and log in with your super-admin account.
2. Go to **Configuration > WLAN > Basic**.
3. Set **Channel** to the recommended static value (not Auto).
4. Set **Mode** to `2.4 GHz (B/G/N)` (or `N only` if every device supports N).
5. Set **Channel Width** to `20 MHz` if the page exposes it.
6. Enable **WMM** under the advanced wireless settings.
7. Apply, then reboot the router if it asks.
