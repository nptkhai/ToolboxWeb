using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ToolboxWeb.Web.Infrastructure.Files;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>A file of a dossier as it was before Toolkit wrote into it.</summary>
/// <param name="Name">Its name in the store.</param>
/// <param name="File">The file it is a copy of.</param>
/// <param name="At">When it was copied (UTC).</param>
/// <param name="IsCurrent">The file is the same again.</param>
public sealed record DossierCopy(string Name, string File, DateTime At, long Size, bool IsCurrent);

/// <summary>
/// Writes into the files of a dossier (docs/AI_WORK_PLAN.md, stage 1b). TASK is in no repository,
/// so a wrong write could not be taken back: the file as it was is copied into the app's own data
/// first (agent-backup), and nothing is written when the file is another one than the page showed.
/// </summary>
public sealed class DossierStore(AppModeInfo mode)
{
    public const string BackupFolder = "agent-backup";

    /// <summary>Copies kept per issue; the oldest go first.</summary>
    internal const int MaxCopies = 100;

    private const string TimeFormat = "yyyyMMdd-HHmmss-fff";
    private const int MaxBytes = 4_000_000;
    private const int Tries = 6;
    private static readonly string[] Writable = [DossierReader.PlanFile, DossierReader.TestsFile];

    /// <summary>Changes a file's text. The encoding, the BOM and every line ending stay.</summary>
    /// <param name="folder">The issue's folder.</param>
    /// <param name="version">The file the page showed (<see cref="TextFileCodec.Hash"/>).</param>
    /// <param name="change">Gives the new text; the same text writes nothing.</param>
    public async Task ChangeAsync(string folder, string file, string? version, Func<string, string> change, CancellationToken cancellationToken)
    {
        await using var stream = await OpenAsync(folder, file, cancellationToken);
        var bytes = await ReadAsync(stream, version, cancellationToken);
        var (text, format) = TextFileCodec.Decode(bytes);
        var changed = change(text);
        if (changed == text)
        {
            return;
        }

        // A file that does not come back byte for byte would change in places nobody asked for.
        if (!TextFileCodec.EncodeExact(text, format).AsSpan().SequenceEqual(bytes) || !TextFileCodec.CanEncode(changed, format))
        {
            throw new DossierWriteException(DossierWriteProblem.Form);
        }

        await WriteAsync(stream, folder, file, bytes, TextFileCodec.EncodeExact(changed, format));
    }

    /// <summary>Puts a copy back. What the file is now is copied first, so this can be undone too.</summary>
    public async Task RestoreAsync(string folder, string name, string? version, CancellationToken cancellationToken)
    {
        var copy = Copies(folder).FirstOrDefault(x => x.Name == name) ?? throw new DossierWriteException(DossierWriteProblem.Changed);
        var old = await File.ReadAllBytesAsync(Path.Combine(StoreOf(folder), copy.Name), cancellationToken);
        await using var stream = await OpenAsync(folder, copy.File, cancellationToken);
        var bytes = await ReadAsync(stream, version, cancellationToken);
        if (!old.AsSpan().SequenceEqual(bytes))
        {
            await WriteAsync(stream, folder, copy.File, bytes, old);
        }
    }

    /// <summary>The copies of an issue's files, newest first.</summary>
    /// <param name="versions">What the files are now, by name.</param>
    public IReadOnlyList<DossierCopy> List(string folder, IReadOnlyDictionary<string, string> versions) =>
        Copies(folder).Select(x => x with { IsCurrent = versions.TryGetValue(x.File, out var now) && now == TextFileCodec.Hash(File.ReadAllBytes(Path.Combine(StoreOf(folder), x.Name))) }).ToList();

    /// <summary>Where the copies of an issue are. Its folder is part of the name: two workspaces may have the same key.</summary>
    internal string StoreOf(string folder)
    {
        var full = FilePathGuard.NormalizeRoot(folder);
        var mark = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant())))[..8].ToLowerInvariant();
        return Path.Combine(mode.DataRoot, BackupFolder, $"{Path.GetFileName(full)}.{mark}");
    }

    private List<DossierCopy> Copies(string folder)
    {
        var store = new DirectoryInfo(StoreOf(folder));
        return !store.Exists
            ? []
            : store.EnumerateFiles()
                .Where(x => x.Name.Length > TimeFormat.Length + 1 && x.Name[TimeFormat.Length] == '_' && Writable.Contains(x.Name[(TimeFormat.Length + 1)..], StringComparer.Ordinal))
                .Select(x => DateTime.TryParseExact(x.Name[..TimeFormat.Length], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
                    ? new DossierCopy(x.Name, x.Name[(TimeFormat.Length + 1)..], at, x.Length, false)
                    : null)
                .OfType<DossierCopy>()
                .OrderByDescending(x => x.Name, StringComparer.Ordinal)
                .ToList();
    }

    /// <summary>The file for this program alone: others may read it, nobody can write in between.</summary>
    private static async Task<FileStream> OpenAsync(string folder, string file, CancellationToken cancellationToken)
    {
        if (!Writable.Contains(file, StringComparer.Ordinal))
        {
            throw new DossierWriteException(DossierWriteProblem.Form);
        }

        var path = Path.Combine(folder, file);
        for (var tried = 1; ; tried++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            }
            catch (FileNotFoundException)
            {
                throw new DossierWriteException(DossierWriteProblem.Changed);
            }
            catch (IOException) when (tried < Tries)
            {
                // The agent or an editor is saving it this moment.
                await Task.Delay(80, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new DossierWriteException(DossierWriteProblem.Busy);
            }
        }
    }

    private static async Task<byte[]> ReadAsync(FileStream stream, string? version, CancellationToken cancellationToken)
    {
        if (stream.Length > MaxBytes)
        {
            throw new DossierWriteException(DossierWriteProblem.Form);
        }

        var bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes, cancellationToken);
        return TextFileCodec.Hash(bytes) == version ? bytes : throw new DossierWriteException(DossierWriteProblem.Changed);
    }

    // Not to be cancelled: from here on the file must end up whole.
    private async Task WriteAsync(FileStream stream, string folder, string file, byte[] before, byte[] after)
    {
        var store = Directory.CreateDirectory(StoreOf(folder)).FullName;
        await using (var copy = NewCopy(store, file))
        {
            await copy.WriteAsync(before);
            copy.Flush(flushToDisk: true);
        }

        stream.Position = 0;
        await stream.WriteAsync(after);
        stream.SetLength(after.Length);
        stream.Flush(flushToDisk: true);
        foreach (var old in Copies(folder).Skip(MaxCopies))
        {
            try
            {
                File.Delete(Path.Combine(store, old.Name));
            }
            catch (IOException)
            {
                // Open somewhere; the next write tries again.
            }
        }
    }

    private static FileStream NewCopy(string store, string file)
    {
        for (var at = DateTime.UtcNow; ; at = at.AddMilliseconds(1))
        {
            var path = Path.Combine(store, $"{at.ToString(TimeFormat, CultureInfo.InvariantCulture)}_{file}");
            if (!File.Exists(path))
            {
                return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
        }
    }
}
