using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ToolboxWeb.Web.Infrastructure.Hosting;

/// <summary>
/// The windows AppWindow opened that are still on screen. Edge and Chrome keep a hidden window
/// named after the profile folder (that is how a second start finds the first), which gives the
/// browser process of Toolkit's own profile; its app windows carry the address they were opened on
/// in their taskbar id ("MSEdge.localhost_/…"). Ordinary browser windows of that profile, such as a
/// link opened from Toolkit, are left alone.
///
/// Windows shows a window under a pinned icon only when both have the same id, so the windows of an
/// installed copy get the id of Toolkit's shortcuts instead of the browser's.
/// </summary>
[SupportedOSPlatform("windows")]
public static class OpenAppWindows
{
    /// <summary>The open Toolkit windows of this data folder, the front one first; empty when there is none or Toolkit runs in a browser tab.</summary>
    public static IReadOnlyList<IntPtr> Find(string dataRoot)
    {
        var browser = FindWindowEx(MessageOnlyWindows, IntPtr.Zero, "Chrome_MessageWindow", AppWindow.ProfileFolder(dataRoot));
        if (browser == IntPtr.Zero)
        {
            return [];
        }

        GetWindowThreadProcessId(browser, out var browserProcess);
        var shortcut = ShortcutId();
        var windows = new List<IntPtr>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var process);
            if (process == browserProcess && IsWindowVisible(window) && IsToolkitWindow(TaskbarId(window), shortcut))
            {
                windows.Add(window);
            }

            return true;
        }, IntPtr.Zero);
        return windows;
    }

    /// <summary>By the id the browser gave it, or by the one of the shortcuts it has since got.</summary>
    public static bool IsToolkitWindow(string? taskbarId, string? shortcutId) =>
        taskbarId is not null
        && (taskbarId.Contains(".localhost_", StringComparison.OrdinalIgnoreCase) || string.Equals(taskbarId, shortcutId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The taskbar id of Toolkit's shortcuts: Velopack gives it to this process at the start. Null for a copy that was not installed.</summary>
    public static string? ShortcutId() => GetCurrentProcessExplicitAppUserModelID(out var id) == 0 ? id : null;

    /// <summary>
    /// Puts the windows under the icon of Toolkit's shortcuts. A new window takes a moment to appear,
    /// so this looks for a while, and a little longer once it found one, in case the browser sets its
    /// own id again.
    /// </summary>
    public static async Task JoinShortcutAsync(string dataRoot)
    {
        if (ShortcutId() is not { } shortcut)
        {
            return;
        }

        var until = Environment.TickCount64 + 15_000;
        while (Environment.TickCount64 < until)
        {
            foreach (var window in Find(dataRoot))
            {
                if (!string.Equals(TaskbarId(window), shortcut, StringComparison.OrdinalIgnoreCase) && SetTaskbarId(window, shortcut))
                {
                    until = Math.Min(until, Environment.TickCount64 + 3_000);
                }
            }

            await Task.Delay(100);
        }
    }

    public static void BringToFront(IntPtr window)
    {
        if (IsIconic(window))
        {
            ShowWindowAsync(window, Restore);
        }

        SetForegroundWindow(window);
    }

    /// <summary>As its X button: a page with unsaved changes still asks first.</summary>
    public static void Close(IntPtr window) => PostMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero);

    private static string? TaskbarId(IntPtr window)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref iid, out var store) != 0)
        {
            return null;
        }

        try
        {
            var key = TaskbarIdKey;
            if (store.GetValue(ref key, out var value) != 0)
            {
                return null;
            }

            var text = value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) : null;
            PropVariantClear(ref value);
            return text;
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static bool SetTaskbarId(IntPtr window, string id)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref iid, out var store) != 0)
        {
            return false;
        }

        var value = new PropertyValue { Type = VtLpwstr, Pointer = Marshal.StringToCoTaskMemUni(id) };
        try
        {
            var key = TaskbarIdKey;
            return store.SetValue(ref key, ref value) == 0 && store.Commit() == 0;
        }
        finally
        {
            PropVariantClear(ref value);
            Marshal.ReleaseComObject(store);
        }
    }

    /// <summary>System.AppUserModel.ID.</summary>
    private static PropertyKey TaskbarIdKey => new() { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };

    private const uint WmClose = 0x0010;
    private const int Restore = 9;
    private const ushort VtLpwstr = 31;
    private static readonly IntPtr MessageOnlyWindows = -3;

    private delegate bool WindowVisitor(IntPtr window, IntPtr parameter);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyValue
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public IntPtr Pointer;
        public IntPtr Extra;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropertyValue value);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid, out IPropertyStore store);

    [DllImport("shell32.dll")]
    private static extern int GetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] out string? id);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropertyValue value);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowVisitor visitor, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
