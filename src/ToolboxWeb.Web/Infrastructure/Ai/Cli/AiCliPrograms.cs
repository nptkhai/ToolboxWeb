using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using ToolboxWeb.Web.Constants;

namespace ToolboxWeb.Web.Infrastructure.Ai.Cli;

/// <summary>An agent CLI found on this computer.</summary>
public sealed record AiCliProgram(string Path, Version Version);

/// <param name="Path">Null when it is not on this computer.</param>
/// <param name="SignedIn">What the program itself says. Toolkit never reads its sign-in files.</param>
public sealed record AiCliStatus(string Kind, string? Path, string? Version, bool SignedIn);

public interface IAiCliPrograms
{
    /// <summary>The newest one installed, or null.</summary>
    Task<AiCliProgram?> FindAsync(string kind, CancellationToken cancellationToken);

    Task<IReadOnlyList<AiCliStatus>> GetStatusAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Finds codex.exe and claude.exe where their installers put them, not only on PATH: neither Codex's
/// nor Claude Code's installer always adds itself there. Only real .exe files: a .cmd shim would
/// put a shell between Toolkit and the text it passes.
/// </summary>
public sealed partial class AiCliPrograms(Func<string, IEnumerable<string>>? candidates = null) : IAiCliPrograms
{
    private readonly Func<string, IEnumerable<string>> _candidates = candidates ?? Installed;

    // The version of a file never changes; an update writes another file or another time.
    private readonly ConcurrentDictionary<(string Path, DateTime Written), Version?> _versions = new();

    public async Task<AiCliProgram?> FindAsync(string kind, CancellationToken cancellationToken)
    {
        var files = _candidates(kind).Where(File.Exists).Select(Resolve).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var found = await Task.WhenAll(files.Select(async path => (Path: path, Version: await VersionOfAsync(path, cancellationToken))));
        return found.Where(x => x.Version is not null)
            .OrderByDescending(x => x.Version)
            .Select(x => new AiCliProgram(x.Path, x.Version!))
            .FirstOrDefault();
    }

    public async Task<IReadOnlyList<AiCliStatus>> GetStatusAsync(CancellationToken cancellationToken) =>
        await Task.WhenAll(AiConnectionKinds.Cli.Select(async kind =>
        {
            var program = await FindAsync(kind, cancellationToken);
            var signedIn = program is not null && await IsSignedInAsync(kind, program.Path, cancellationToken);
            return new AiCliStatus(kind, program?.Path, program?.Version.ToString(), signedIn);
        }));

    /// <summary>Asks the program. Both answer with exit code 0 only when signed in.</summary>
    internal static async Task<bool> IsSignedInAsync(string kind, string path, CancellationToken cancellationToken)
    {
        string[] arguments = kind == AiConnectionKinds.CodexCli ? ["login", "status"] : ["auth", "status"];
        return (await CliProcess.RunAsync(path, arguments, null, Path.GetTempPath(), null, cancellationToken)).ExitCode == 0;
    }

    private async Task<Version?> VersionOfAsync(string path, CancellationToken cancellationToken)
    {
        var key = (path, File.GetLastWriteTimeUtc(path));
        if (_versions.TryGetValue(key, out var known))
        {
            return known;
        }

        Version? version = null;
        try
        {
            var output = await CliProcess.RunAsync(path, ["--version"], null, Path.GetTempPath(), null, cancellationToken);
            if (output.ExitCode == 0 && VersionNumber().Match(output.Text) is { Success: true } match)
            {
                version = Version.Parse(match.Value);
            }
        }
        catch (AiException)
        {
            // Not a program that can be started.
        }

        return _versions[key] = version;
    }

    private static IEnumerable<string> Installed(string kind)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules");
        if (kind == AiConnectionKinds.CodexCli)
        {
            // The one inside the Codex app is updated with it, so it is often the newest.
            return SubFolders(Path.Combine(local, "OpenAI", "Codex", "bin")).Select(x => Path.Combine(x, "codex.exe"))
                .Append(Path.Combine(local, "Programs", "OpenAI", "Codex", "bin", "codex.exe"))
                .Append(Path.Combine(home, ".codex", "packages", "standalone", "current", "bin", "codex.exe"))
                .Append(Path.Combine(npm, "@openai", "codex", "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe"))
                .Concat(OnPath("codex.exe"));
        }

        return new[]
        {
            Path.Combine(home, ".local", "bin", "claude.exe"),
            Path.Combine(npm, "@anthropic-ai", "claude-code", "bin", "claude.exe")
        }.Concat(OnPath("claude.exe"));
    }

    // Full folders only: a relative one would mean whatever folder Toolkit was started in.
    private static IEnumerable<string> OnPath(string file) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Select(x => Path.Combine(x, file));

    private static IEnumerable<string> SubFolders(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetDirectories(folder) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // The same program is often reachable through a linked folder too.
    private static string Resolve(string path)
    {
        try
        {
            var folder = new DirectoryInfo(Path.GetDirectoryName(path)!);
            var real = folder.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            return Path.GetFullPath(real is null ? path : Path.Combine(real, Path.GetFileName(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return path;
        }
    }

    [GeneratedRegex(@"\d+\.\d+\.\d+")]
    private static partial Regex VersionNumber();
}
