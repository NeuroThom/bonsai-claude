using System.Runtime.InteropServices;

namespace BonsaiMcp.Editors;

/// <summary>
/// Brings an editor window to the front. Windows refuses <c>SetForegroundWindow</c> from a process
/// the user is not interacting with, so a refusal falls back to flashing the taskbar button.
/// </summary>
public static class WindowActivator
{
    const int SwRestore = 9;
    const uint FlashAll = 3;       // FLASHW_ALL: caption and taskbar button
    const uint FlashTimerNoFg = 12; // FLASHW_TIMERNOFG: until the window comes to the foreground

    /// <summary>Restores and focuses the window; true when it became the foreground window.</summary>
    public static bool Focus(long handle)
    {
        var hwnd = (IntPtr)handle;
        if (IsIconic(hwnd))
        {
            ShowWindow(hwnd, SwRestore);
        }

        if (SetForegroundWindow(hwnd))
        {
            return true;
        }

        var info = new FlashInfo
        {
            Size = (uint)Marshal.SizeOf<FlashInfo>(),
            Hwnd = hwnd,
            Flags = FlashAll | FlashTimerNoFg,
        };
        FlashWindowEx(ref info);
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FlashInfo
    {
        public uint Size;
        public IntPtr Hwnd;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool FlashWindowEx(ref FlashInfo info);
}
