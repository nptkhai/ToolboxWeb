using System.Net;
using System.Net.Sockets;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>
/// The address of an OpenAI-compatible server. https anywhere; plain http only to this computer or
/// this network, where nothing secret crosses the internet unencrypted.
/// </summary>
public static class AiEndpoint
{
    /// <summary>The address without a trailing slash, or null when it is not acceptable.</summary>
    public static string? Normalize(string? value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri)
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
            || uri.Host.Length == 0)
        {
            return null;
        }

        var allowed = uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && IsNear(uri));
        return allowed ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/') : null;
    }

    private static bool IsNear(Uri uri)
    {
        if (uri.IsLoopback)
        {
            return true;
        }

        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address))
        {
            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                return address.IsIPv6UniqueLocal || address.IsIPv6LinkLocal;
            }

            var b = address.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
        }

        // A bare computer name or a name that only resolves inside a network.
        return !uri.Host.Contains('.')
            || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase);
    }
}
