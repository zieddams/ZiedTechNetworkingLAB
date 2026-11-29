using System;
using System.Runtime.InteropServices;

public static class NativePingWrapper
{
    private const string DllName = "NativePing.dll"; // DLL will be copied to output folder

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi, SetLastError = true)]
    public static extern int PingHost(string host, int timeoutMs, out int rttMs);
}
