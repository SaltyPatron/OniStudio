using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace OniStudio.Live;

// Unity's Mono watcher can batch file notifications. Use a Windows auto-reset
// event as a hint only. The complete requests in the inbox remain authoritative.
internal sealed class RequestPulse : IDisposable
{
    private IntPtr handle;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateEventW(IntPtr attributes, bool manual, bool initial, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    internal RequestPulse(string session)
    {
        handle = CreateEventW(IntPtr.Zero, false, false, @"Local\OniStudio.Live." + session);
        if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    internal bool Take()
    {
        switch (WaitForSingleObject(handle, 0))
        {
            case 0: return true;
            case 258: return false; // WAIT_TIMEOUT
            default: throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public void Dispose()
    {
        if (handle != IntPtr.Zero) CloseHandle(handle);
        handle = IntPtr.Zero;
    }
}
