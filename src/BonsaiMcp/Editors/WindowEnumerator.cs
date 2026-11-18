using System.Runtime.InteropServices;
using System.Text;

namespace BonsaiMcp.Editors;

/// <summary>A visible top-level window of a process.</summary>
/// <param name="Handle">The window handle.</param>
/// <param name="Title">The window text.</param>
/// <param name="IsOwned">True for dialogs and tool windows owned by another window.</param>
public sealed record WindowInfo(long Handle, string Title, bool IsOwned);

/// <summary>
/// Finds the editor main window of a Bonsai process by enumerating its visible top-level windows and
/// matching their titles against the editor's title grammar. <c>Process.MainWindowTitle</c> is never
/// used: it picks an arbitrary window and is stale when a dialog or visualizer is open.
/// </summary>
public static class WindowEnumerator
{
    const uint GwOwner = 4;

    /// <summary>Visible top-level windows belonging to a process, in Z order (topmost first).</summary>
    public static IReadOnlyList<WindowInfo> GetWindows(int pid)
    {
        var windows = new List<WindowInfo>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
            {
                return true;
            }

            GetWindowThreadProcessId(hwnd, out var windowPid);
            if (windowPid != pid)
            {
                return true;
            }

            windows.Add(new WindowInfo(hwnd, GetTitle(hwnd), GetWindow(hwnd, GwOwner) != IntPtr.Zero));
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    /// <summary>The editor main window of a process and its parsed title, or null when it has none (yet).</summary>
    public static (WindowInfo Window, EditorTitle Title)? FindEditorWindow(int pid)
    {
        (WindowInfo, EditorTitle)? owned = null;
        foreach (var window in GetWindows(pid))
        {
            var title = TitleParser.TryParse(window.Title);
            if (title == null)
            {
                continue;
            }

            if (!window.IsOwned)
            {
                return (window, title);
            }

            owned ??= (window, title);
        }

        return owned;
    }

    /// <summary>Process id of the foreground window, or 0 when there is none.</summary>
    public static int GetForegroundProcessId()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return 0;
        }

        GetWindowThreadProcessId(hwnd, out var pid);
        return (int)pid;
    }

    static string GetTitle(IntPtr hwnd)
    {
        var length = GetWindowTextLength(hwnd);
        if (length == 0)
        {
            return "";
        }

        var buffer = new StringBuilder(length + 1);
        GetWindowText(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll")]
    static extern int GetWindowTextLength(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
}
