namespace Jellyfin.Plugin.RomM.Accounts;

/// <summary>
/// Who a RomM request runs as: the plugin's shared service account (HTTP Basic, from the settings) or one
/// person's RomM account (their client API token as a Bearer token).
/// </summary>
public sealed record RommCredentials
{
    private RommCredentials(string? token, string? rommUsername)
    {
        Token = token;
        RommUsername = rommUsername;
    }

    /// <summary>Gets the shared service account.</summary>
    public static RommCredentials Service { get; } = new(null, null);

    /// <summary>Gets the person's token, or null for the service account.</summary>
    public string? Token { get; }

    /// <summary>Gets the person's RomM user name, or null for the service account.</summary>
    public string? RommUsername { get; }

    /// <summary>Gets a value indicating whether this is the shared service account.</summary>
    public bool IsService => Token is null;

    /// <summary>Credentials for one person's RomM account.</summary>
    /// <param name="account">The linked account.</param>
    /// <returns>Bearer credentials.</returns>
    public static RommCredentials For(RommAccount account)
    {
        System.ArgumentNullException.ThrowIfNull(account);
        return new RommCredentials(account.Token, account.RommUsername);
    }
}
