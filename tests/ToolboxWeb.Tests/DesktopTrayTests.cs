using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Localization;

namespace ToolboxWeb.Tests;

/// <summary>The icon next to the clock: which windows are Toolkit's, and the language of its menu.</summary>
public class DesktopTrayTests
{
    [Theory]
    [InlineData("MSEdge.localhost_/.window.Default", true)]
    [InlineData("Chrome.localhost_/files.html.window.Default", true)]
    // Already under the icon of the shortcuts.
    [InlineData("velopack.ToolkitApp", true)]
    // An ordinary window of the same profile, a page of another site, and a window without an id.
    [InlineData("MSEdge.window.Default", false)]
    [InlineData("MSEdge.task.example.com_/.window.Default", false)]
    [InlineData(null, false)]
    public void Only_windows_opened_on_this_computer_are_Toolkits(string? taskbarId, bool expected)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(expected, OpenAppWindows.IsToolkitWindow(taskbarId, "velopack.ToolkitApp"));
            // A copy that was not installed has no shortcuts; no id is not the same as "none".
            Assert.False(OpenAppWindows.IsToolkitWindow(null, null));
        }
    }

    [Fact]
    public void No_window_is_found_for_a_folder_that_never_had_one()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Empty(OpenAppWindows.Find(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        }
    }

    [Theory]
    [InlineData("document", "en-US")]
    [InlineData("iframe", "en-US")]
    [InlineData("script", "vi-VN")]
    [InlineData("empty", "vi-VN")]
    [InlineData(null, "vi-VN")]
    public void The_menu_follows_the_language_of_pages_only(string? destination, string expected)
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            using var tray = Tray();
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var request = new DefaultHttpContext().Request;
            if (destination is not null)
            {
                request.Headers["Sec-Fetch-Dest"] = destination;
            }

            tray.Follow(request);

            Assert.Equal(expected, tray.Language);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    private static DesktopTray Tray()
    {
        var environment = new Folder();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["App:Mode"] = "Desktop", ["Desktop:DataRoot"] = environment.ContentRootPath })
            .Build();
        return new DesktopTray(AppModeInfo.Create(configuration, environment.ContentRootPath), configuration, environment, new Lifetime(),
            new JsonLocalizationStore(environment), NullLogger<DesktopTray>.Instance);
    }

    private sealed class Folder : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string EnvironmentName { get; set; } = "Development";
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
