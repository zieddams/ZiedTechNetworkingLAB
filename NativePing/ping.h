#pragma once

#ifdef __cplusplus
extern "C" {
#endif

// Returns 0 on success, otherwise a Windows error code.
// On success, *rttMs receives round‑trip time in milliseconds.
int PingHost(const char *host, int timeoutMs, int *rttMs);

#ifdef __cplusplus
}
#endif
