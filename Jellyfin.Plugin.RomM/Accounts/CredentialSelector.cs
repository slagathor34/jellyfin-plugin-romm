namespace Jellyfin.Plugin.RomM.Accounts;

/// <summary>
/// Chooses whose RomM account a Jellyfin user's game requests run as.
/// </summary>
public static class CredentialSelector
{
    /// <summary>The user's own account when linked; otherwise the shared account if allowed.</summary>
    /// <param name="account">The user's linked account, if any.</param>
    /// <param name="allowShared">Whether unlinked users may play as the shared account.</param>
    /// <returns>The credentials, or null when the user must link an account first.</returns>
    public static RommCredentials? Select(RommAccount? account, bool allowShared)
    {
        if (account is not null)
        {
            return RommCredentials.For(account);
        }

        return allowShared ? RommCredentials.Service : null;
    }
}
