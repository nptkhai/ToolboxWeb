using System.Text.RegularExpressions;

namespace ToolboxWeb.Web.Infrastructure.Agents;

/// <summary>
/// Looks through a script that is meant only to read before the person runs it: which words in it
/// change data or run something. Pure. It reads text, not SQL, so it can only warn.
/// </summary>
public static partial class SqlScriptCheck
{
    /// <summary>07-check_KEY.sql, 07-check_KEY_2.sql: only to look.</summary>
    public static bool IsCheck(string name) => name.StartsWith("07-check", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase);

    /// <returns>The words found, each once, in capitals; empty when it only reads.</returns>
    public static IReadOnlyList<string> Writes(string sql) =>
        Writing().Matches(NotCode().Replace(sql, " ")).Select(x => x.Groups["word"].Value.ToUpperInvariant()).Distinct().ToList();

    [GeneratedRegex(@"--[^\r\n]*|/\*.*?\*/|N?'(?:[^']|'')*'", RegexOptions.Singleline)]
    private static partial Regex NotCode();

    // Temporary tables and table variables are the script's own.
    [GeneratedRegex(@"\b(?:(?<word>INSERT)\s+(?:INTO\s+)?(?![#@]|INTO\b)|(?<word>UPDATE)\s+(?![#@]|STATISTICS\b)|(?<word>DELETE)\s+(?:FROM\s+)?(?![#@]|FROM\b)|(?<word>MERGE|ALTER|EXEC|EXECUTE|GRANT|REVOKE|DENY|BULK|RESTORE|BACKUP|SHUTDOWN|KILL)\b|(?<word>TRUNCATE)\s+TABLE\s+(?!#)|(?<word>DROP)\s+(?!TABLE\s+(?:IF\s+EXISTS\s+)?#)|(?<word>CREATE)\s+(?!TABLE\s+#|(?:UNIQUE\s+)?(?:CLUSTERED\s+|NONCLUSTERED\s+)?INDEX\s+\S+\s+ON\s+#)|SELECT\b[^;]*?\b(?<word>INTO)\s+(?!#))", RegexOptions.IgnoreCase)]
    private static partial Regex Writing();
}
