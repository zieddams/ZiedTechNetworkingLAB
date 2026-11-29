#include <winsock2.h>
#include <iphlpapi.h>
#include <icmpapi.h>
#include <stdio.h>

#pragma comment(lib, "iphlpapi.lib")
#pragma comment(lib, "ws2_32.lib")

// Exported function: returns 0 on success, otherwise a Windows error code.
// On success, *rttMs receives the round‑trip time in milliseconds.
__declspec(dllexport) int PingHost(const char *host, int timeoutMs, int *rttMs)
{
    HANDLE hIcmp = IcmpCreateFile();
    if (hIcmp == INVALID_HANDLE_VALUE)
        return -1; // could not create handle

    unsigned long ip = inet_addr(host);
    if (ip == INADDR_NONE) {
        IcmpCloseHandle(hIcmp);
        return -2; // invalid host string
    }

    const char sendData[32] = "PingTest";
    DWORD replySize = sizeof(ICMP_ECHO_REPLY) + sizeof(sendData) + 8;
    void *replyBuf = malloc(replySize);
    if (!replyBuf) {
        IcmpCloseHandle(hIcmp);
        return -3; // memory allocation failure
    }

    DWORD ret = IcmpSendEcho(
        hIcmp,
        ip,
        sendData,
        sizeof(sendData),
        NULL,
        replyBuf,
        replySize,
        timeoutMs);

    int result = 0;
    if (ret != 0) {
        PICMP_ECHO_REPLY pReply = (PICMP_ECHO_REPLY)replyBuf;
        *rttMs = (int)pReply->RoundTripTime;
        result = 0; // success
    } else {
        result = GetLastError(); // Windows error code on failure
    }

    free(replyBuf);
    IcmpCloseHandle(hIcmp);
    return result;
}
