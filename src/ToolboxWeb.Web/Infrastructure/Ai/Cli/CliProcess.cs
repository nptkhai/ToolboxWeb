using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace ToolboxWeb.Web.Infrastructure.Ai.Cli;

/// <summary>What a program printed. <see cref="Error"/> may repeat what was sent: read it for its kind only, never log or show it.</summary>
internal sealed record CliOutput(int ExitCode, string Text, string Error);

/// <summary>
/// Runs an agent CLI once, as the signed-in Windows user: no shell, no window, the text over
/// standard input (a command line can be read by other programs), and nothing left running after.
/// </summary>
internal static class CliProcess
{
    private const int MaxOutput = 4_000_000;
    private const int MaxError = 16_000;
    private static readonly TimeSpan ReadersLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StoppedLimit = TimeSpan.FromMilliseconds(200);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // A key or an address left in the environment would silently change who pays and who receives.
    private static readonly string[] DroppedVariables = ["ANTHROPIC", "CLAUDE", "OPENAI", "CODEX"];

    // Where the person's own sign-in is, and the shell Claude Code looks for on Windows.
    private static readonly HashSet<string> KeptVariables = new(StringComparer.OrdinalIgnoreCase) { "CODEX_HOME", "CLAUDE_CONFIG_DIR", "CLAUDE_CODE_GIT_BASH_PATH" };

    /// <param name="onLine">Sees each line of output; false stops the program at once.</param>
    /// <param name="environment">Variables for this program alone.</param>
    public static async Task<CliOutput> RunAsync(string program, IEnumerable<string> arguments, string? input, string folder, Func<string, bool>? onLine, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? environment = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var name in start.Environment.Keys.Where(IsDropped).ToList())
        {
            start.Environment.Remove(name);
        }

        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            throw new AiException(AiErrorKind.CliMissing);
        }

        try
        {
            // Ending the program is what ends the reads below: a read of a pipe cannot be cancelled.
            await using var stop = cancellationToken.Register(() => Kill(process));
            var writing = WriteAsync(process.StandardInput, input);
            var output = ReadAsync(process.StandardOutput, MaxOutput, line =>
            {
                if (onLine?.Invoke(line) == false)
                {
                    Kill(process);
                }
            });
            var error = ReadAsync(process.StandardError, MaxError, null);
            await process.WaitForExitAsync(CancellationToken.None);
            // Something it started may still hold the pipes; what was read by then has to do.
            var reading = Task.WhenAll(writing, output.Done, error.Done);
            await Task.WhenAny(reading, Task.Delay(cancellationToken.IsCancellationRequested ? StoppedLimit : ReadersLimit, CancellationToken.None));
            cancellationToken.ThrowIfCancellationRequested();
            return new CliOutput(process.ExitCode, output.Text(), error.Text());
        }
        finally
        {
            Kill(process);
        }
    }

    internal static bool IsDropped(string variable) =>
        !KeptVariables.Contains(variable) && DroppedVariables.Any(x => variable.StartsWith(x, StringComparison.OrdinalIgnoreCase));

    private static async Task WriteAsync(StreamWriter writer, string? input)
    {
        try
        {
            await using (writer)
            {
                await writer.WriteAsync(input);
            }
        }
        catch (IOException)
        {
            // It ended before reading everything; its exit code says why.
        }
    }

    private static (Task Done, Func<string> Text) ReadAsync(StreamReader reader, int max, Action<string>? onLine)
    {
        var text = new StringBuilder();
        return (Task.Run(async () =>
        {
            try
            {
                while (await reader.ReadLineAsync() is { } line)
                {
                    lock (text)
                    {
                        // Past the limit it is still read, or the program would wait for room in the pipe.
                        if (text.Length + line.Length < max)
                        {
                            text.Append(line).Append('\n');
                        }
                    }

                    onLine?.Invoke(line);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // The program was stopped.
            }
        }), () =>
        {
            lock (text)
            {
                return text.ToString();
            }
        });
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // Already gone.
        }
    }
}

/// <summary>A folder of its own for one request, so the program finds no project, notes or rules around it.</summary>
internal sealed class CliFolder : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "toolkit-ai-" + Guid.NewGuid().ToString("N"));

    public CliFolder()
    {
        Work = Path.Combine(_root, "work");
        Directory.CreateDirectory(Work);
    }

    /// <summary>Empty; the program runs in it.</summary>
    public string Work { get; }

    /// <summary>Writes a file next to <see cref="Work"/>. For Toolkit's own words only, never for what is asked about.</summary>
    public string Write(string name, string text)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows clears the temp folder; nothing of the person's is in here.
        }
    }
}
