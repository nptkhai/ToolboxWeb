using System.Diagnostics;

namespace ToolboxWeb.Web.Infrastructure.Hosting;

/// <summary>
/// Opens the desktop app on screen. Desktop:Window = "App" (the default) uses Microsoft Edge or
/// Google Chrome in app mode (--app): its own window without an address bar, with its own profile
/// in the data folder (window/). Without either browser, or with Desktop:Window = "Browser", the
/// default browser opens a tab. Closing the window leaves the app running, which its icon next to
/// the clock shows (DesktopTray); "Quit Toolkit" stops it.
/// </summary>
public static class AppWindow
{
    /// <summary>The browser profile of Toolkit's own window; OpenAppWindows finds the window by it.</summary>
    public static string ProfileFolder(string dataRoot) => Path.Combine(dataRoot, "window");

    public static void Open(string url, string dataRoot, IConfiguration configuration, ILogger? logger)
    {
        var wantApp = !string.Equals(configuration["Desktop:Window"], "Browser", StringComparison.OrdinalIgnoreCase);
        var browser = wantApp ? FindAppBrowser(configuration["Desktop:BrowserPath"]) : null;
        try
        {
            if (browser is not null)
            {
                var start = new ProcessStartInfo(browser) { UseShellExecute = false };
                start.ArgumentList.Add("--app=" + url);
                var profile = ProfileFolder(dataRoot);
                var firstWindow = !Directory.Exists(profile);
                start.ArgumentList.Add("--user-data-dir=" + profile);
                if (firstWindow)
                {
                    // Only the first time: afterwards the browser profile remembers where the
                    // window was and how large, and a fixed size would override that.
                    start.ArgumentList.Add("--window-size=1320,880");
                }

                start.ArgumentList.Add("--no-first-run");
                start.ArgumentList.Add("--no-default-browser-check");
                Process.Start(start);
                return;
            }

            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not open the app window at {Url}.", url);
        }
    }

    /// <summary>Brings the open window to the front; false when there is none.</summary>
    public static bool TryBringToFront(string dataRoot)
    {
        if (!OperatingSystem.IsWindows() || OpenAppWindows.Find(dataRoot) is not [var window, ..])
        {
            return false;
        }

        OpenAppWindows.BringToFront(window);
        return true;
    }

    /// <summary>
    /// After <see cref="Open"/>: shows the window under the icon of Toolkit's shortcuts on the taskbar
    /// (the pinned one too) rather than next to it. Done when the window has it.
    /// </summary>
    public static async Task JoinTaskbarIconAsync(string dataRoot, ILogger? logger)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            await OpenAppWindows.JoinShortcutAsync(dataRoot);
        }
        catch (Exception ex)
        {
            // The window works all the same, with an icon of its own.
            logger?.LogWarning(ex, "The window could not be put under Toolkit's icon on the taskbar.");
        }
    }

    /// <summary>Edge first (it comes with Windows), then Chrome; a configured path wins.</summary>
    public static string? FindAppBrowser(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return File.Exists(configured) ? configured : null;
        }

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        }.Where(root => !string.IsNullOrEmpty(root));
        var candidates = new[] { @"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe" };
        return candidates
            .SelectMany(candidate => roots.Select(root => Path.Combine(root, candidate)))
            .FirstOrDefault(File.Exists);
    }
}
