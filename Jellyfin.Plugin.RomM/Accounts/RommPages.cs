using System;

namespace Jellyfin.Plugin.RomM.Accounts;

/// <summary>Addresses of RomM's own web pages, for links shown to people.</summary>
public static class RommPages
{
    /// <summary>RomM's "Client API tokens" page, where a person makes the token and pair code to link Jellyfin.</summary>
    /// <param name="webAddress">RomM's address as people open it in a browser (setting "RomM address for people").</param>
    /// <returns>The page's URL, or null when the address is not set, not an http(s) URL, or carries a user name or password.</returns>
    public static string? ClientTokens(string? webAddress)
    {
        var address = webAddress?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(address.TrimEnd('/') + "/", UriKind.Absolute, out var root)
            || (root.Scheme != Uri.UriSchemeHttp && root.Scheme != Uri.UriSchemeHttps)
            || root.UserInfo.Length > 0)
        {
            return null;
        }

        return new Uri(root, "client-api-tokens").ToString();
    }
}
