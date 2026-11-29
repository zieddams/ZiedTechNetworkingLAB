using System;
using System.Runtime.InteropServices;

public static class NativePingWrapper
{
    private const string DllName = "NativePing.dll";

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl,
               CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int PingHost(string host, int timeoutMs, out int rttMs);

    /// <summary>True when the native DLL can actually be loaded on this machine.</summary>
    public static bool IsAvailable { get; } =
        NativeLibrary.TryLoad(DllName, typeof(NativePingWrapper).Assembly, null, out _);

    /// <summary>
    /// Native ICMP probe with a safe fallback contract: never throws.
    /// Returns true only when a reply was received.
    /// </summary>
    public static bool TryPing(string host, int timeoutMs, out int rttMs)
    {
        rttMs = -1;
        if (!IsAvailable) return false;

        try
        {
            return PingHost(host, timeoutMs, out rttMs) == 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
