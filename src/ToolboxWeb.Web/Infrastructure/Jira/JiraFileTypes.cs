namespace ToolboxWeb.Web.Infrastructure.Jira;

/// <summary>
/// Which attached files the browser may show by itself. Anyone who can write to an issue chooses
/// both the file and its type, and the answer comes from Toolkit's own address: everything that is
/// not on this list goes out as a download, so a stored HTML page never runs as a page of Toolkit.
/// </summary>
public static class JiraFileTypes
{
    public const string Download = "application/octet-stream";
    public const string Pdf = "application/pdf";

    private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".jfif"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".bmp"] = "image/bmp",
        [".avif"] = "image/avif",
        [".svg"] = "image/svg+xml",
        [".pdf"] = Pdf,
        [".mp4"] = "video/mp4",
        [".m4v"] = "video/mp4",
        [".webm"] = "video/webm",
        [".ogv"] = "video/ogg",
        [".mov"] = "video/quicktime",
        [".mp3"] = "audio/mpeg",
        [".wav"] = "audio/wav",
        [".ogg"] = "audio/ogg",
        [".m4a"] = "audio/mp4"
    };

    private static readonly HashSet<string> Shown = new(ByExtension.Values, StringComparer.OrdinalIgnoreCase) { "audio/x-wav", "image/x-ms-bmp" };

    /// <summary>The type to send a file with, or null when it is only offered as a download.</summary>
    public static string? Inline(string? mimeType, string? name)
    {
        var type = (mimeType ?? string.Empty).Split(';')[0].Trim();
        if (Shown.Contains(type))
        {
            return type.ToLowerInvariant();
        }

        // Some browsers attach a file without knowing its type; then its name tells.
        return type.Length == 0 || type.Equals(Download, StringComparison.OrdinalIgnoreCase)
            ? ByExtension.GetValueOrDefault(Path.GetExtension(name ?? string.Empty))
            : null;
    }
}
