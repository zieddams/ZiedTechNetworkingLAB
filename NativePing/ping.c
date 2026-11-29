#include <winsock2.h>
#include <ws2tcpip.h>
#include <iphlpapi.h>
#include <icmpapi.h>
#include <stdlib.h>
#include <string.h>

#pragma comment(lib, "iphlpapi.lib")
#pragma comment(lib, "ws2_32.lib")

/*
 * Resolve a host string (IPv4 literal or DNS name) to a single IPv4 address.
 * Returns 0 on success.
 */
static int ResolveIPv4(const char *host, struct in_addr *out)
{
    if (InetPtonA(AF_INET, host, out) == 1)
        return 0;

    struct addrinfo hints;
    struct addrinfo *res = NULL;
    memset(&hints, 0, sizeof(hints));
    hints.ai_family = AF_INET;
    hints.ai_socktype = SOCK_STREAM;

    if (getaddrinfo(host, NULL, &hints, &res) != 0 || res == NULL)
        return -1;

    *out = ((struct sockaddr_in *)res->ai_addr)->sin_addr;
    freeaddrinfo(res);
    return 0;
}

/*
 * Exported function.
 * Returns 0 on success and writes the round-trip time (ms) to *rttMs.
 * Any non-zero return value means the probe failed; *rttMs is set to -1.
 */
__declspec(dllexport) int PingHost(const char *host, int timeoutMs, int *rttMs)
{
    if (host == NULL || rttMs == NULL)
        return -4;

    *rttMs = -1;

    struct in_addr addr;
    if (ResolveIPv4(host, &addr) != 0)
        return -2; /* could not resolve */

    HANDLE hIcmp = IcmpCreateFile();
    if (hIcmp == INVALID_HANDLE_VALUE)
        return -1;

    unsigned char sendData[32];
    memset(sendData, 0x2A, sizeof(sendData));

    DWORD replySize = (DWORD)(sizeof(ICMP_ECHO_REPLY) + sizeof(sendData) + 8);
    unsigned char *replyBuf = (unsigned char *)malloc(replySize);
    if (replyBuf == NULL) {
        IcmpCloseHandle(hIcmp);
        return -3;
    }

    DWORD ret = IcmpSendEcho(
        hIcmp,
        addr.S_un.S_addr,
        sendData,
        (WORD)sizeof(sendData),
        NULL,
        replyBuf,
        replySize,
        (DWORD)timeoutMs);

    int result;
    if (ret != 0) {
        PICMP_ECHO_REPLY pReply = (PICMP_ECHO_REPLY)replyBuf;
        if (pReply->Status == IP_SUCCESS) {
            *rttMs = (int)pReply->RoundTripTime;
            result = 0;
        } else {
            result = (int)pReply->Status; /* IP_STATUS_* value */
        }
    } else {
        DWORD err = GetLastError();
        /* IP_REQ_TIMED_OUT == 11010 */
        result = (err == IP_REQ_TIMED_OUT) ? 11010 : (int)err;
    }

    free(replyBuf);
    IcmpCloseHandle(hIcmp);
    return result;
}
