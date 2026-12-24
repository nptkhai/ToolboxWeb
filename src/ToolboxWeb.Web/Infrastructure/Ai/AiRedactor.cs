using System.Net;
using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>Text ready to send, and how many places of each kind were masked.</summary>
public sealed record AiRedaction(string Text, IReadOnlyDictionary<string, int> Masked);

/// <summary>
/// Masks what must not leave the company before any text goes to an AI service: connection strings,
/// passwords, tokens and keys, sign-ins inside addresses, email addresses and phone numbers.
/// It looks for known shapes, so it can miss something written in an unusual way; that is why the
/// person always sees the exact text before it is sent. When in doubt it masks too much.
/// Tests: tests/ToolboxWeb.Tests/AiRedactorTests.cs.
/// </summary>
public static partial class AiRedactor
{
    public const string Connection = "connection";
    public const string Secret = "secret";
    public const string Email = "email";
    public const string Phone = "phone";

    public static readonly IReadOnlyList<string> Kinds = [Connection, Secret, Email, Phone];

    private const int TimeoutMs = 2000;

    public static AiRedaction Redact(string? text)
    {
        var masked = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = text ?? string.Empty;

        string Mask(string kind)
        {
            masked[kind] = masked.GetValueOrDefault(kind) + 1;
            return "[" + kind.ToUpperInvariant() + "]";
        }

        // From the largest shape to the smallest: a connection string holds a password, an address a sign-in.
        result = PrivateKey().Replace(result, _ => Mask(Secret));
        result = ConnectionString().Replace(result, _ => Mask(Connection));
        result = AddressSignIn().Replace(result, m => m.Groups[1].Value + Mask(Secret) + "@");
        result = KnownToken().Replace(result, _ => Mask(Secret));
        result = AuthorizationHeader().Replace(result, m => m.Groups[1].Value + " " + Mask(Secret));
        result = LabelledSecret().Replace(result, m => IsMasked(m.Groups[2].Value) ? m.Value : m.Groups[1].Value + Mask(Secret));
        result = LongToken().Replace(result, m => LooksRandom(m.Value) ? Mask(Secret) : m.Value);
        result = EmailAddress().Replace(result, _ => Mask(Email));
        result = PhoneNumber().Replace(result, _ => Mask(Phone));
        return new AiRedaction(result, masked);
    }

    /// <summary>The text of Jira's HTML (descriptions, comments): one line per paragraph, list item and table row.</summary>
    public static string PlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var text = HiddenElement().Replace(html, string.Empty);
        text = LineBreaks().Replace(text, " ");
        text = CellEnd().Replace(text, " | ");
        text = BlockEnd().Replace(text, "\n");
        text = ListItem().Replace(text, "- ");
        text = Tag().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text).Replace('\u00a0', ' ');
        var lines = text.Split('\n').Select(x => Spaces().Replace(x, " ").Trim());
        return BlankLines().Replace(string.Join('\n', lines), "\n\n").Trim();
    }

    private static bool IsMasked(string value) => value.TrimStart('"', '\'').StartsWith('[') && value.Contains(']');

    // Letters of both cases and digits, all mixed: a key. A file path or a long name has few digits or many slashes.
    private static bool LooksRandom(string value) =>
        value.Count(char.IsAsciiDigit) >= 4
        && value.Count(char.IsAsciiLetterUpper) >= 4
        && value.Count(char.IsAsciiLetterLower) >= 4
        && value.Count(x => x == '/') <= 2;

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?(?:-----END [A-Z ]*PRIVATE KEY-----|\z)", RegexOptions.Singleline, TimeoutMs)]
    private static partial Regex PrivateKey();

    // "Server=…;Database=…;User Id=…;Password=…": a known key and at least one more pair.
    [GeneratedRegex(@"\b(?:Server|Data Source|Addr(?:ess)?|Host|Initial Catalog|Database|User ID|Uid|Password|Pwd|AccountKey|DefaultEndpointsProtocol)[ \t]*=[ \t]*[^;\r\n]*(?:;[ \t]*[A-Za-z][A-Za-z ]{1,40}[ \t]*=[ \t]*[^;\r\n]*)+;?", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex ConnectionString();

    [GeneratedRegex(@"(\b[a-z][a-z0-9+.-]{1,20}://)[^\s/@:]+:[^\s/@]+@", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex AddressSignIn();

    [GeneratedRegex(@"\b(?:sk-[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{16,}|xox[abprs]-[A-Za-z0-9-]{10,}|AKIA[A-Z0-9]{16}|AIza[A-Za-z0-9_-]{30,}|eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}(?:\.[A-Za-z0-9_-]*)?)", RegexOptions.None, TimeoutMs)]
    private static partial Regex KnownToken();

    [GeneratedRegex(@"\b(Bearer|Basic)[ \t]+[A-Za-z0-9+/_.=~-]{8,}", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex AuthorizationHeader();

    // "Password: abc", "mật khẩu là abc", "pass=abc", "\"api_key\": \"abc\"", "user/pass: a/b".
    [GeneratedRegex(@"(?<![\p{L}\p{N}])((?:password|passwd|passcode|pass|pwd|mật[ \t]*khẩu|mat[ \t]*khau|mk|secret|client[_ -]?secret|api[_ -]?key|access[_ -]?key|private[_ -]?key|token|access[_ -]?token|otp|mã[ \t]*pin|pin)[""']?[ \t]*(?:[:=]|là(?!\p{L})|is\b)[ \t]*)(""[^""\r\n]+""|'[^'\r\n]+'|[^\s,;""']+)", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex LabelledSecret();

    [GeneratedRegex(@"(?<![A-Za-z0-9+/_-])[A-Za-z0-9+/_-]{32,}={0,2}", RegexOptions.None, TimeoutMs)]
    private static partial Regex LongToken();

    [GeneratedRegex(@"[\p{L}\p{N}._%+-]+@[\p{L}\p{N}-]+(?:\.[\p{L}\p{N}-]+)+", RegexOptions.None, TimeoutMs)]
    private static partial Regex EmailAddress();

    // Vietnamese numbers as people write them: 0912345678, 0912 345 678, 091 234 5678, +84 912 345 678, 028 3823 4567.
    // A date such as 03-12-2026 has other groups.
    [GeneratedRegex(@"(?<![\p{L}\p{N}.,-])(?:(?:\+|00)84[ .-]?|0)(?:[35789]\d{8}|[35789]\d[ .-]\d{3}[ .-]\d{4}|[35789]\d{2}[ .-]\d{3}[ .-]\d{3}|2\d{9}|2\d{1,2}[ .-]\d{3,4}[ .-]?\d{4})(?![\p{L}\p{N}])", RegexOptions.None, TimeoutMs)]
    private static partial Regex PhoneNumber();

    [GeneratedRegex(@"<(script|style)\b.*?</\1\s*>|<!--.*?-->", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeoutMs)]
    private static partial Regex HiddenElement();

    [GeneratedRegex(@"[\r\n]+", RegexOptions.None, TimeoutMs)]
    private static partial Regex LineBreaks();

    [GeneratedRegex(@"</t[dh]\s*>", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex CellEnd();

    [GeneratedRegex(@"<br\s*/?>|</(?:p|div|li|tr|h[1-6]|pre|blockquote|ul|ol|table)\s*>", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"<li\b[^>]*>", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex ListItem();

    [GeneratedRegex(@"</?[A-Za-z][^>]*>", RegexOptions.None, TimeoutMs)]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t]{2,}", RegexOptions.None, TimeoutMs)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}", RegexOptions.None, TimeoutMs)]
    private static partial Regex BlankLines();
}
