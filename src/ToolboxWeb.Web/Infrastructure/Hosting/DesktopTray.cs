using System.Globalization;
using System.Runtime.Versioning;
using ToolboxWeb.Web.Localization;

namespace ToolboxWeb.Web.Infrastructure.Hosting;

/// <summary>
/// Toolkit's icon next to the clock (desktop copy on Windows; Desktop:TrayIcon = false turns it
/// off): it shows that Toolkit still runs after its window was closed. A click brings the open
/// window to the front or opens one; the menu also quits Toolkit, as the account menu does
/// (DesktopController.Exit).
/// </summary>
public sealed class DesktopTray(
    AppModeInfo mode,
    IConfiguration configuration,
    IWebHostEnvironment environment,
    IHostApplicationLifetime lifetime,
    JsonLocalizationStore texts,
    ILogger<DesktopTray> logger) : IDisposable
{
    /// <summary>How long a new window may take to appear; a double click must not open two.</summary>
    private static readonly TimeSpan WindowOpens = TimeSpan.FromSeconds(3);

    /// <summary>How long "Quit" waits for the windows to close: a page with unsaved changes asks the person first.</summary>
    private static readonly TimeSpan WindowsClose = TimeSpan.FromSeconds(30);

    private volatile string _language = LanguageFor(CultureInfo.CurrentUICulture.Name);
    private IDisposable? _icon;
    private string _url = string.Empty;
    private long _openedAt;
    private int _quitting;
    private long _quitAskedAt;

    /// <summary>
    /// The language of the last page shown: the choice lives in a cookie of the window, so the menu
    /// follows what the person sees there. Until the first page it is the one of Windows.
    /// </summary>
    public string Language => _language;

    public void Show(string url)
    {
        if (!OperatingSystem.IsWindows() || !configuration.GetValue("Desktop:TrayIcon", true))
        {
            return;
        }

        _url = url;
        _icon = new TrayIcon(Path.Combine(environment.WebRootPath, "favicon.ico"), Text("App.Name"), Open, Menu, logger);
        // An update ends the process without stopping the host first (Velopack).
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Dispose();
    }

    /// <summary>Called for every request, once its language is known; only pages count, not scripts, data or AI apps.</summary>
    public void Follow(HttpRequest request)
    {
        if (request.Headers["Sec-Fetch-Dest"].ToString() is "document" or "iframe")
        {
            _language = LanguageFor(CultureInfo.CurrentUICulture.Name);
        }
    }

    /// <summary>A message of Windows from this icon; a click on it brings the window to the front, or opens one on <paramref name="path"/>.</summary>
    /// <param name="key">Text key of the message, with ".Title" for its first line.</param>
    public void Notify(string key, string argument, string path)
    {
        if (OperatingSystem.IsWindows() && _icon is TrayIcon icon)
        {
            icon.Notify(string.Format(CultureInfo.InvariantCulture, Text(key + ".Title"), argument), Text(key), () => Open(path));
        }
    }

    public void Dispose() => Interlocked.Exchange(ref _icon, null)?.Dispose();

    private static string LanguageFor(string culture) =>
        culture.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "vi-VN";

    private string Text(string key) => texts.GetString(_language, key).Value;

    [SupportedOSPlatform("windows")]
    private IReadOnlyList<TrayMenuItem> Menu() =>
    [
        new(Text("Desktop.Tray.Open"), Open),
        new(null, null),
        new(Text("Desktop.Exit"), () => _ = Task.Run(QuitAsync))
    ];

    private void Open() => Open(string.Empty);

    private void Open(string path)
    {
        if (AppWindow.TryBringToFront(mode.DataRoot))
        {
            return;
        }

        var now = Environment.TickCount64;
        if (_openedAt != 0 && now - _openedAt < WindowOpens.TotalMilliseconds)
        {
            return;
        }

        _openedAt = now;
        AppWindow.Open(_url.TrimEnd('/') + path, mode.DataRoot, configuration, logger);
        _ = Task.Run(() => AppWindow.JoinTaskbarIconAsync(mode.DataRoot, logger));
    }

    /// <summary>
    /// Closes the windows first, while Toolkit can still save what they send, then stops. When the
    /// person chooses to stay on a page with unsaved changes, Toolkit keeps running; "Quit" again
    /// closes the windows again. No window may stay behind: the pinned icon would only show that one
    /// again instead of starting Toolkit.
    /// </summary>
    public async Task QuitAsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            lifetime.StopApplication();
            return;
        }

        Volatile.Write(ref _quitAskedAt, Environment.TickCount64);
        foreach (var window in OpenAppWindows.Find(mode.DataRoot))
        {
            OpenAppWindows.Close(window);
        }

        if (Interlocked.Exchange(ref _quitting, 1) == 1)
        {
            // The first one is still waiting for the windows and goes on from here.
            return;
        }

        try
        {
            var asked = false;
            while (OpenAppWindows.Find(mode.DataRoot) is [var left, ..])
            {
                var waited = Environment.TickCount64 - Volatile.Read(ref _quitAskedAt);
                if (waited > WindowsClose.TotalMilliseconds)
                {
                    logger.LogInformation("Toolkit keeps running: a window with unsaved changes stayed open.");
                    return;
                }

                if (!asked && waited > 1000)
                {
                    asked = true;
                    OpenAppWindows.BringToFront(left);
                }

                await Task.Delay(200);
            }

            lifetime.StopApplication();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Toolkit could not quit.");
        }
        finally
        {
            Interlocked.Exchange(ref _quitting, 0);
        }
    }
}
