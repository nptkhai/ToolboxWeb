using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ToolboxWeb.Web.Infrastructure.Hosting;

/// <summary>One line of the menu; the first one is the default (bold). Without a text it is a dividing line.</summary>
public sealed record TrayMenuItem(string? Text, Action? Run);

/// <summary>
/// An icon in the notification area of the Windows taskbar, next to the clock: Shell_NotifyIcon
/// with a hidden window on its own thread, so the app needs neither WinForms nor a Windows-only
/// build (as WindowsShell). A click or Enter calls <c>open</c>; the other button shows the menu,
/// which is asked for each time, so its texts can change. What it does for Toolkit is in DesktopTray.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TrayIcon : IDisposable
{
    private const uint IconId = 1;

    private readonly string _iconFile;
    private readonly string _tooltip;
    private readonly Action _open;
    private readonly Func<IReadOnlyList<TrayMenuItem>> _menu;
    private readonly ILogger _logger;
    // Kept in a field: Windows calls it for as long as the window lives.
    private readonly WindowProcedure _procedure;
    private readonly string _className = "ToolkitTray-" + Guid.NewGuid().ToString("N");
    private uint _taskbarCreated;
    private IntPtr _icon;
    private volatile IntPtr _window;
    private volatile bool _disposed;
    private volatile Action? _clicked;

    public TrayIcon(string iconFile, string tooltip, Action open, Func<IReadOnlyList<TrayMenuItem>> menu, ILogger logger)
    {
        _iconFile = iconFile;
        _tooltip = tooltip;
        _open = open;
        _menu = menu;
        _logger = logger;
        _procedure = OnMessage;

        var thread = new Thread(Run) { IsBackground = true, Name = "Toolkit tray icon" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Takes the icon away at once; Windows would otherwise keep showing it until the mouse passes over it.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var window = _window;
        if (window != IntPtr.Zero)
        {
            Remove(window);
            PostMessage(window, WmEndTray, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>A message beside the icon; Windows 10 and later show it like any other notification.</summary>
    public void Notify(string title, string text, Action clicked)
    {
        var window = _window;
        if (window == IntPtr.Zero || _disposed)
        {
            return;
        }

        _clicked = clicked;
        var data = Data(window);
        data.Flags = NifInfo;
        data.InfoTitle = title.Length < 64 ? title : title[..63];
        data.Info = text.Length < 256 ? text : text[..255];
        // Toolkit's own icon; quiet while the person shows something to others or plays full screen.
        data.InfoFlags = NiifUser | NiifRespectQuietTime;
        data.BalloonIcon = _icon;
        if (!ShellNotifyIcon(NimModify, ref data))
        {
            _logger.LogInformation("Windows did not take the message of the icon next to the clock.");
        }
    }

    private void Run()
    {
        try
        {
            UseSharpPixels();
            var instance = GetModuleHandle(null);
            var windowClass = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(),
                Procedure = Marshal.GetFunctionPointerForDelegate(_procedure),
                Instance = instance,
                ClassName = _className
            };
            if (RegisterClassEx(ref windowClass) == 0)
            {
                throw new System.ComponentModel.Win32Exception();
            }

            // Sent to every top-level window when Explorer starts again: the icon is gone by then.
            // A message-only window would not get it.
            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            var window = CreateWindowEx(0, _className, _tooltip, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (window == IntPtr.Zero)
            {
                throw new System.ComponentModel.Win32Exception();
            }

            _icon = LoadImage(IntPtr.Zero, _iconFile, ImageIcon, GetSystemMetrics(SmallIconWidth), GetSystemMetrics(SmallIconHeight), LoadFromFile);
            _window = window;
            if (_disposed)
            {
                DestroyWindow(window);
            }
            else
            {
                Add(window);
            }

            while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
        }
        catch (Exception ex)
        {
            // Toolkit works without the icon; "Quit Toolkit" is also in the account menu.
            _logger.LogWarning(ex, "The icon next to the clock could not be shown.");
        }
        finally
        {
            _window = IntPtr.Zero;
            if (_icon != IntPtr.Zero)
            {
                DestroyIcon(_icon);
            }

            UnregisterClass(_className, GetModuleHandle(null));
        }
    }

    private IntPtr OnMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (message)
            {
                case WmTray:
                    switch ((uint)(lParam.ToInt64() & 0xFFFF))
                    {
                        case NinSelect:
                        case NinKeySelect:
                            _open();
                            break;
                        case NinBalloonUserClick:
                            _clicked?.Invoke();
                            break;
                        case WmContextMenu:
                            var at = wParam.ToInt64();
                            ShowMenu(window, (short)(at & 0xFFFF), (short)((at >> 16) & 0xFFFF));
                            break;
                    }

                    return IntPtr.Zero;
                case WmClose:
                    // Not ours to answer: the icon stays for as long as Toolkit runs.
                    return IntPtr.Zero;
                case WmEndTray:
                    DestroyWindow(window);
                    return IntPtr.Zero;
                case WmDestroy:
                    PostQuitMessage(0);
                    return IntPtr.Zero;
            }

            if (message == _taskbarCreated && message != 0 && !_disposed)
            {
                Add(window);
                return IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            // An exception must not leave through Windows' own code: that would end the process.
            _logger.LogWarning(ex, "The icon next to the clock could not do what was asked.");
            return IntPtr.Zero;
        }

        return DefWindowProc(window, message, wParam, lParam);
    }

    private void Add(IntPtr window)
    {
        var data = Data(window);
        data.Flags = NifMessage | NifIcon | NifTip | NifShowTip;
        data.CallbackMessage = WmTray;
        data.Icon = _icon != IntPtr.Zero ? _icon : LoadIcon(IntPtr.Zero, DefaultApplicationIcon);
        data.Tip = _tooltip;
        if (!ShellNotifyIcon(NimAdd, ref data))
        {
            // No taskbar (yet): TaskbarCreated adds it when there is one.
            _logger.LogInformation("Windows did not take the icon next to the clock.");
            return;
        }

        data.Version = NotifyIconVersion4;
        ShellNotifyIcon(NimSetVersion, ref data);
    }

    private static void Remove(IntPtr window)
    {
        var data = Data(window);
        ShellNotifyIcon(NimDelete, ref data);
    }

    private static NotifyIconData Data(IntPtr window) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = window,
        Id = IconId,
        Tip = string.Empty,
        Info = string.Empty,
        InfoTitle = string.Empty
    };

    private void ShowMenu(IntPtr window, int x, int y)
    {
        var items = _menu();
        var menu = CreatePopupMenu();
        try
        {
            for (var i = 0; i < items.Count; i++)
            {
                AppendMenu(menu, items[i].Text is null ? MfSeparator : MfString, (UIntPtr)(uint)(i + 1), items[i].Text);
            }

            SetMenuDefaultItem(menu, 1, 0);
            // Without these two the menu stays open when the person clicks somewhere else (documented for TrackPopupMenu).
            SetForegroundWindow(window);
            var chosen = TrackPopupMenuEx(menu, TpmReturnCommand | TpmRightButton | TpmBottomAlign, x, y, window, IntPtr.Zero);
            PostMessage(window, WmNull, IntPtr.Zero, IntPtr.Zero);
            if (chosen > 0 && chosen <= items.Count)
            {
                items[chosen - 1].Run?.Invoke();
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    /// <summary>The icon and menu in the screen's real pixels rather than stretched on a scaled screen; this thread only.</summary>
    private static void UseSharpPixels()
    {
        try
        {
            SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        }
        catch (EntryPointNotFoundException)
        {
            // Before Windows 10 1607.
        }
    }

    private const uint WmNull = 0x0000;
    private const uint WmDestroy = 0x0002;
    private const uint WmClose = 0x0010;
    private const uint WmContextMenu = 0x007B;
    private const uint WmTray = 0x8000 + 1;
    private const uint WmEndTray = 0x8000 + 2;
    private const uint NinSelect = 0x0400;
    private const uint NinKeySelect = 0x0401;
    private const uint NinBalloonUserClick = 0x0405;
    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NimSetVersion = 4;
    private const uint NifMessage = 0x01;
    private const uint NifIcon = 0x02;
    private const uint NifTip = 0x04;
    private const uint NifInfo = 0x10;
    private const uint NifShowTip = 0x80;
    private const uint NiifUser = 0x04;
    private const uint NiifRespectQuietTime = 0x80;
    private const uint NotifyIconVersion4 = 4;
    private const uint MfString = 0x0000;
    private const uint MfSeparator = 0x0800;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmBottomAlign = 0x0020;
    private const uint TpmReturnCommand = 0x0100;
    private const uint ImageIcon = 1;
    private const uint LoadFromFile = 0x0010;
    private const int SmallIconWidth = 49;
    private const int SmallIconHeight = 50;
    private static readonly IntPtr DefaultApplicationIcon = 32512;
    private static readonly IntPtr PerMonitorAwareV2 = -4;

    private delegate IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size;
        public uint Style;
        public IntPtr Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public IntPtr BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
    private static extern IntPtr GetModuleHandle(string? name);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RegisterClassExW")]
    private static extern ushort RegisterClassEx(ref WindowClass windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "UnregisterClassW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClass(string className, IntPtr instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateWindowExW")]
    private static extern IntPtr CreateWindowEx(uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    private static extern int GetMessage(out Message message, IntPtr window, uint first, uint last);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern IntPtr DispatchMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadImageW")]
    private static extern IntPtr LoadImage(IntPtr instance, string file, uint type, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);
}
