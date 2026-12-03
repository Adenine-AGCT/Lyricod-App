using System.Runtime.InteropServices;

namespace Lyricod.Platform;

/// <summary>The few Win32 calls WinUI doesn't wrap.</summary>
static partial class Win32
{
    public const uint WM_HOTKEY = 0x0312;
    public const uint WM_ENDSESSION = 0x0016;
    public const uint EVENT_MODIFY_STATE = 0x0002;

    [LibraryImport("kernel32.dll", EntryPoint = "OpenEventW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial nint OpenEvent(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, string name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetEvent(nint handle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    /// <summary>The process's program file; <paramref name="size"/> is the buffer's size in characters, then the path's length.</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool QueryFullProcessImageName(nint process, uint flags, char* path, ref uint size);

    /// <summary>A packaged app's id ("Family!App"); an error code (not 0) for any other process.</summary>
    [LibraryImport("kernel32.dll")]
    public static unsafe partial int GetApplicationUserModelId(nint process, ref uint length, char* id);

    /// <summary>Whether Windows knows something by this name; the item list it hands back is freed with <see cref="Marshal.FreeCoTaskMem"/>.</summary>
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SHParseDisplayName(string name, nint bindContext, out nint item, uint attributesAsked, out uint attributes);

    /// <summary>The name Windows shows for an item; freed with <see cref="Marshal.FreeCoTaskMem"/>.</summary>
    [LibraryImport("shell32.dll")]
    public static partial int SHGetNameFromIDList(nint item, uint kind, out nint name);

    public const uint MOD_NOREPEAT = 0x4000;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint hwnd, int id);

    public const int LWA_ALPHA = 0x2;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint hwnd);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    /// <summary>The pointer, in screen pixels.</summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out POINT point);

    /// <summary>The four-way move cursor (IDC_SIZEALL).</summary>
    public const int MoveCursor = 32646;

    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    public static partial nint LoadCursor(nint instance, nint name);

    [LibraryImport("user32.dll")]
    public static partial nint SetCursor(nint cursor);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreen(nint hwnd, ref POINT point);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hwnd, out RECT rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint hwnd, out RECT rect);

    /// <summary>How far a window's inside is from each edge of the whole window, in pixels.</summary>
    public static (int Left, int Top, int Right, int Bottom) FrameEdges(nint hwnd)
    {
        GetWindowRect(hwnd, out var outer);
        GetClientRect(hwnd, out var inner);
        var origin = new POINT();
        ClientToScreen(hwnd, ref origin);
        int left = origin.X - outer.Left, top = origin.Y - outer.Top;
        return (left, top, outer.Right - outer.Left - inner.Right - left, outer.Bottom - outer.Top - inner.Bottom - top);
    }

    /// <summary>The size of a window's inside, in pixels.</summary>
    public static (int Width, int Height) ClientSize(nint hwnd)
    {
        GetClientRect(hwnd, out var inner);
        return (inner.Right, inner.Bottom);
    }

    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWCP_DONOTROUND = 1;
    const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref uint value, int size);

    /// <summary>No border or rounded corners: Windows 11 outlines every top-level window, even a borderless transparent one.</summary>
    public static void RemoveFrame(nint hwnd)
    {
        uint none = DWMWA_COLOR_NONE, square = DWMWCP_DONOTROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref none, sizeof(uint));
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref square, sizeof(uint));
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

    /// <summary>Makes Windows redraw the frame after its style changed.</summary>
    public static void RefreshFrame(nint hwnd) =>
        SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0004 | 0x0010 | 0x0020); // NOMOVE NOSIZE NOZORDER NOACTIVATE FRAMECHANGED

    /// <summary>
    /// Puts an always-on-top window above the others (one brought forward later covers it), or just
    /// above <paramref name="cover"/>, without moving, sizing or activating it.
    /// </summary>
    public static void RaiseTopmost(nint hwnd, nint cover = 0)
    {
        // It goes under the window it's placed after: the one above the cover, if any.
        nint after = cover == 0 ? 0 : GetWindow(cover, 3); // GW_HWNDPREV
        SetWindowPos(hwnd, after == 0 ? -1 : after, 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0010); // HWND_TOPMOST; NOMOVE NOSIZE NOACTIVATE
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(nint hwnd);

    public const int SW_SHOWNOACTIVATE = 4;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(nint hwnd, int command);

    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MINIMIZESTART = 0x0016, WINEVENT_OUTOFCONTEXT = 0;

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint hwnd, uint command);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(nint hwnd, char* name, int max);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

    /// <summary>
    /// The highest window shown above <paramref name="hwnd"/> that overlaps it, or 0, leaving out
    /// <paramref name="leftAbove"/>, <paramref name="ignoredProcesses"/>' windows, menus, tooltips and
    /// the taskbar with its pop-ups (but not the desktop, which Show Desktop can put on top).
    /// <paramref name="counted"/>, if not 0, counts whatever its process.
    /// </summary>
    public static unsafe nint CoveredBy(nint hwnd, ICollection<nint> leftAbove, nint counted, params uint[] ignoredProcesses)
    {
        if (!GetWindowRect(hwnd, out var me)) return 0;
        nint highest = 0;
        char* name = stackalloc char[64];
        for (nint above = GetWindow(hwnd, 3); above != 0; above = GetWindow(above, 3)) // GW_HWNDPREV: up the z-order
        {
            if (!IsWindowVisible(above) || IsIconic(above)) continue;
            if (DwmGetWindowAttribute(above, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue; // DWMWA_CLOAKED
            if (!GetWindowRect(above, out var r) || r.Right <= me.Left || r.Left >= me.Right || r.Bottom <= me.Top || r.Top >= me.Bottom) continue;
            if (leftAbove.Contains(above)) continue;
            GetWindowThreadProcessId(above, out uint process);
            if (above != counted && Array.IndexOf(ignoredProcesses, process) >= 0) continue;
            var kind = new string(name, 0, GetClassName(above, name, 64));
            if (kind is "#32768" or "tooltips_class32" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow"
                or "TopLevelWindowForOverflowXamlIsland" or "TaskListThumbnailWnd" or "XamlExplorerHostIslandWindow"
                or "Windows.UI.Core.CoreWindow" or "MultitaskingViewFrame" or "ForegroundStaging") continue;
            highest = above;
        }
        return highest;
    }

    /// <summary>Calls <paramref name="callback"/> on this thread (it must pump messages) when the events happen.</summary>
    [LibraryImport("user32.dll")]
    public static unsafe partial nint SetWinEventHook(uint eventMin, uint eventMax, nint module,
        delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> callback, uint processId, uint threadId, uint flags);

    const int GWL_EXSTYLE = -20;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint hwnd, int index);

    public static bool IsTopmost(nint hwnd) => ((long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) & 0x8) != 0;

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint hwnd, int index, nint value);

    /// <summary>Sets the extended style and nothing else: a frame refresh can activate the window and take focus from what the user is in.</summary>
    public static void SetExtendedStyle(nint hwnd, long style) => SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)style);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

    /// <summary>Clips the window to <paramref name="region"/> (window pixels; Windows then owns it), or 0 to stop.</summary>
    [LibraryImport("user32.dll")]
    public static partial int SetWindowRgn(nint hwnd, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    public const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;

    /// <summary>Hides the window from screen capture (screenshots, recording, sharing), or shows it again.</summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(nint hwnd);

    /// <summary>Window pixels per view pixel (1.0 at 100 % scaling).</summary>
    public static double Scale(nint hwnd) => Math.Max(GetDpiForWindow(hwnd), 96) / 96.0;

    public static int Dpi(nint hwnd) => (int)Math.Max(GetDpiForWindow(hwnd), 96);

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPLACEMENT { public uint Length, Flags, ShowCmd; public POINT Min, Max; public RECT Normal; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPlacement(nint hwnd, in WINDOWPLACEMENT placement);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromRect(in RECT rect, uint flags);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

    /// <summary>Where a window is when it's neither maximised nor minimised, as Windows keeps it (also while it is
    /// one of those, or snapped to a side), in pixels, and the scaling of the screen that place is on: a window
    /// maximised on another screen has that one's. Null for a window that's gone.</summary>
    public static (int X, int Y, int Width, int Height, int Dpi)? NormalPlace(nint hwnd)
    {
        var p = new WINDOWPLACEMENT { Length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref p)) return null;
        int dpi = GetDpiForMonitor(MonitorFromRect(in p.Normal, 2), 0, out uint across, out _) == 0 ? (int)across : Dpi(hwnd); // nearest; effective
        return (p.Normal.Left, p.Normal.Top, p.Normal.Right - p.Normal.Left, p.Normal.Bottom - p.Normal.Top, dpi);
    }

    /// <summary>Puts a window that isn't showing yet where <see cref="NormalPlace"/> had one. Windows brings a
    /// place that's no longer on any screen back onto one.</summary>
    public static bool SetNormalPlace(nint hwnd, int x, int y, int width, int height)
    {
        var p = new WINDOWPLACEMENT
        {
            Length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>(), ShowCmd = 0, // SW_HIDE
            Min = new POINT { X = -1, Y = -1 }, Max = new POINT { X = -1, Y = -1 },
            Normal = new RECT { Left = x, Top = y, Right = x + width, Bottom = y + height },
        };
        return SetWindowPlacement(hwnd, in p);
    }
}
