using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using ToolboxWeb.Web.Infrastructure.Agents;

namespace ToolboxWeb.Web.Infrastructure.Hosting;

/// <summary>
/// Start-up rules for the desktop copy (App:Mode=Desktop): appsettings.Desktop.json, the content
/// root next to the executable, one running copy per Windows account, a loopback-only address,
/// the browser opened on start, the icon next to the clock (DesktopTray), and the pages a desktop
/// has no use for.
/// </summary>
public static class DesktopHost
{
    public const string Switch = "--desktop";
    public const string PingPath = "/desktop/ping";
    public const string PingReply = "toolkit";

    /// <summary>
    /// A file of this name next to the executable makes it a desktop copy without the switch:
    /// the installer (tools/release) adds it, so the Start menu shortcut opens the desktop app.
    /// </summary>
    public const string FlagFileName = "toolkit.desktop";

    private const string InstanceFileName = "instance.json";
    private const int DefaultPort = 5180;

    // Sign-in pages lead nowhere on a desktop (the owner is signed in automatically)...
    private static readonly string[] RedirectedPaths =
    [
        "/Identity/Account/Login",
        "/Identity/Account/Register",
        "/Identity/Account/Logout",
        "/Identity/Account/LoginWith2fa",
        "/Identity/Account/LoginWithRecoveryCode",
        "/Identity/Account/Lockout"
    ];

    // ...and a desktop owner has no password, email or two-factor sign-in to manage.
    private static readonly string[] HiddenPaths =
    [
        "/Identity/Account/Manage/Email",
        "/Identity/Account/Manage/ChangePassword",
        "/Identity/Account/Manage/SetPassword",
        "/Identity/Account/Manage/TwoFactorAuthentication",
        "/Identity/Account/Manage/EnableAuthenticator",
        "/Identity/Account/Manage/Disable2fa",
        "/Identity/Account/Manage/ResetAuthenticator",
        "/Identity/Account/Manage/GenerateRecoveryCodes",
        "/Identity/Account/Manage/ShowRecoveryCodes"
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>
    /// True when the app is started as a desktop copy: the <c>--desktop</c> switch (removed from
    /// <paramref name="args"/>, since the command-line configuration cannot read a bare switch),
    /// <c>TOOLKIT_DESKTOP=1</c>, or <c>App__Mode=Desktop</c> in the environment.
    /// </summary>
    /// <summary>Given by the updater when it starts the new version: the window that asked for the update reloads itself.</summary>
    public const string NoWindowSwitch = "--no-window";

    /// <summary>True when <paramref name="name"/> is among the arguments; removes it, since the command-line configuration cannot read a bare switch.</summary>
    public static bool TakeSwitch(ref string[] args, string name)
    {
        var found = args.Any(arg => string.Equals(arg, name, StringComparison.OrdinalIgnoreCase));
        args = args.Where(arg => !string.Equals(arg, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        return found;
    }

    /// <summary>Removes "--name value" from <paramref name="args"/> and returns the value (null when absent).</summary>
    public static string? TakeOption(ref string[] args, string name)
    {
        var at = Array.FindIndex(args, arg => string.Equals(arg, name, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
        {
            return null;
        }

        var value = at + 1 < args.Length ? args[at + 1] : null;
        args = args.Where((_, i) => i != at && i != at + 1).ToArray();
        return value;
    }

    public static bool IsRequested(ref string[] args)
    {
        var requested = args.Any(IsSwitch) || File.Exists(Path.Combine(AppContext.BaseDirectory, FlagFileName));
        args = args.Where(arg => !IsSwitch(arg)).ToArray();

        var flag = Environment.GetEnvironmentVariable("TOOLKIT_DESKTOP");
        return requested
            || flag is "1" || string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Environment.GetEnvironmentVariable("App__Mode"), nameof(AppMode.Desktop), StringComparison.OrdinalIgnoreCase);

        static bool IsSwitch(string arg) => string.Equals(arg, Switch, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A shortcut may start the app from any working folder; the web root then has to come from
    /// the folder of the executable. During development (dotnet run) the project folder is kept.
    /// </summary>
    public static string? ContentRoot()
    {
        var current = Directory.GetCurrentDirectory();
        var appFolder = AppContext.BaseDirectory;
        return !Directory.Exists(Path.Combine(current, "Content")) && Directory.Exists(Path.Combine(appFolder, "Content"))
            ? appFolder
            : null;
    }

    /// <summary>
    /// Adds appsettings.Desktop.json over the base settings, then the environment and the
    /// command line again so they still win, as they do for the other settings files.
    /// </summary>
    public static void AddConfiguration(ConfigurationManager configuration, string[] args)
    {
        configuration.AddJsonFile("appsettings.Desktop.json", optional: false, reloadOnChange: false);
        configuration.AddEnvironmentVariables();
        configuration.AddCommandLine(args);
    }

    /// <summary>
    /// When this Windows account already runs a copy, shows its window (the open one, or a new one)
    /// and returns true: the new process then exits instead of starting a second copy on the same data.
    /// </summary>
    public static async Task<bool> HandOverToRunningInstanceAsync(AppModeInfo mode, IConfiguration configuration)
    {
        var instance = ReadInstance(mode.DataRoot);
        if (instance is null || !ProcessIsAlive(instance.Pid) || !Uri.TryCreate(instance.Url, UriKind.Absolute, out var url) || !url.IsLoopback)
        {
            return false;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            // By number, as in RunningAddress: "localhost" would take two seconds.
            var reply = await http.GetStringAsync(new Uri(new UriBuilder(url) { Host = "127.0.0.1" }.Uri, PingPath));
            if (!string.Equals(reply.Trim(), PingReply, StringComparison.Ordinal))
            {
                return false;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }

        // A file opened from Explorer gets a window of its own: the open one may hold unsaved changes.
        var startPath = StartPath(configuration);
        if (startPath.Length == 0 && AppWindow.TryBringToFront(mode.DataRoot))
        {
            return true;
        }

        AppWindow.Open(instance.Url.TrimEnd('/') + startPath, mode.DataRoot, configuration, logger: null);
        await AppWindow.JoinTaskbarIconAsync(mode.DataRoot, logger: null);
        return true;
    }

    /// <summary>
    /// The address of the copy that runs on this data folder, by number: "localhost" is tried over
    /// IPv6 first, which takes Windows two seconds to give up on. Null when none runs.
    /// </summary>
    public static Uri? RunningAddress(string dataRoot) =>
        ReadInstance(dataRoot) is { } instance && ProcessIsAlive(instance.Pid) && Uri.TryCreate(instance.Url, UriKind.Absolute, out var url) && url.IsLoopback
            ? new UriBuilder(url) { Host = "127.0.0.1" }.Uri
            : null;

    /// <summary>
    /// Listens on 127.0.0.1 only: the configured port (Desktop:Port, 5180), or any free port when
    /// another program holds it. An address given in ASPNETCORE_URLS or Kestrel settings wins.
    /// </summary>
    public static void ConfigureUrls(WebApplicationBuilder builder)
    {
        if (!string.IsNullOrWhiteSpace(builder.Configuration["urls"]) || builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
        {
            return;
        }

        var port = builder.Configuration.GetValue<int?>("Desktop:Port") ?? DefaultPort;
        builder.WebHost.UseUrls($"http://127.0.0.1:{(PortIsFree(port) ? port : 0)}");
    }

    /// <summary>
    /// Desktop request rules, placed before routing: only this computer may connect, and the
    /// sign-in and password pages are left out. Also records the running copy, shows the icon next to
    /// the clock and opens the browser.
    /// </summary>
    public static void UseDesktop(WebApplication app, AppModeInfo mode)
    {
        var tray = app.Services.GetRequiredService<DesktopTray>();
        app.Use(async (context, next) =>
        {
            var remote = context.Connection.RemoteIpAddress;
            if (remote is not null && !IPAddress.IsLoopback(remote))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            var path = context.Request.Path;
            if (RedirectedPaths.Any(p => path.Equals(p, StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.Redirect("/");
                return;
            }

            if (HiddenPaths.Any(p => path.Equals(p, StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            tray.Follow(context.Request);
            await next();
        });

        var lifetime = app.Lifetime;
        lifetime.ApplicationStarted.Register(() =>
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
            if (address is null)
            {
                return;
            }

            // Kestrel reports 127.0.0.1; the browser gets "localhost" so the sign-in cookie
            // and the browser's saved settings stay on one host name.
            var url = address.Replace("127.0.0.1", "localhost", StringComparison.Ordinal);
            WriteInstance(mode, new InstanceFile(Environment.ProcessId, url), app.Logger);
            app.Logger.LogInformation("Toolkit desktop is running at {Url}; data folder {DataRoot}.", url, mode.DataRoot);
            tray.Show(url);
            app.Services.GetRequiredService<AgentHookSetup>().ListenAt(address);
            if (app.Configuration.GetValue("Desktop:OpenBrowser", false))
            {
                AppWindow.Open(url.TrimEnd('/') + StartPath(app.Configuration), mode.DataRoot, app.Configuration, app.Logger);
            }

            // Without a new window too: after an update the window of the version before is still open.
            _ = Task.Run(() => AppWindow.JoinTaskbarIconAsync(mode.DataRoot, app.Logger));
        });
        lifetime.ApplicationStopping.Register(() =>
        {
            tray.Dispose();
            DeleteInstance(mode);
        });
    }

    /// <summary>The page the window opens on (Desktop:StartPath, set for a file opened from Explorer); "" for the home page.</summary>
    private static string StartPath(IConfiguration configuration)
    {
        var path = configuration["Desktop:StartPath"];
        return !string.IsNullOrEmpty(path) && path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal) ? path : string.Empty;
    }

    private static bool PortIsFree(int port)
    {
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static bool ProcessIsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string InstancePath(string dataRoot) => Path.Combine(dataRoot, InstanceFileName);

    private static InstanceFile? ReadInstance(string dataRoot)
    {
        try
        {
            var path = InstancePath(dataRoot);
            return File.Exists(path) ? JsonSerializer.Deserialize<InstanceFile>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void WriteInstance(AppModeInfo mode, InstanceFile instance, ILogger logger)
    {
        try
        {
            Directory.CreateDirectory(mode.DataRoot);
            File.WriteAllText(InstancePath(mode.DataRoot), JsonSerializer.Serialize(instance, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not record the running copy in {Path}.", InstancePath(mode.DataRoot));
        }
    }

    private static void DeleteInstance(AppModeInfo mode)
    {
        try
        {
            if (ReadInstance(mode.DataRoot)?.Pid == Environment.ProcessId)
            {
                File.Delete(InstancePath(mode.DataRoot));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A stale file is harmless: the next start checks that its process is still alive.
        }
    }

    private sealed record InstanceFile(int Pid, string Url);
}
