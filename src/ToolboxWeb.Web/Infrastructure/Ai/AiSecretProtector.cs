using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>
/// Encrypts the key of an AI connection with Data Protection, one sub-purpose per user, like
/// NoteSecretProtector: a key copied to another user's row, or to a computer with other keys,
/// cannot be read.
/// </summary>
public interface IAiSecretProtector
{
    string Protect(string userId, string plaintext);

    /// <summary>Null when the value cannot be decrypted here.</summary>
    string? Unprotect(string userId, string protectedValue);
}

public sealed class AiSecretProtector(IDataProtectionProvider provider) : IAiSecretProtector
{
    // Versioned so a future change of scheme can coexist with rows written by this one.
    private const string Purpose = "Toolkit.Ai.ConnectionSecret.v1";

    public string Protect(string userId, string plaintext) =>
        provider.CreateProtector(Purpose, userId).Protect(plaintext);

    public string? Unprotect(string userId, string protectedValue)
    {
        try
        {
            return provider.CreateProtector(Purpose, userId).Unprotect(protectedValue);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
