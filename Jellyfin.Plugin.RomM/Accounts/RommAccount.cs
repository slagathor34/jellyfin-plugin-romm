using System;

namespace Jellyfin.Plugin.RomM.Accounts;

/// <summary>
/// A Jellyfin user's link to their own RomM account: a RomM client API token obtained with a pair code.
/// </summary>
/// <param name="RommUserId">The RomM user id.</param>
/// <param name="RommUsername">The RomM user name.</param>
/// <param name="TokenId">The RomM client token id (for revoking it).</param>
/// <param name="Token">The token secret. Never logged or returned by the API.</param>
/// <param name="LinkedAt">When the link was made.</param>
public sealed record RommAccount(int RommUserId, string RommUsername, int TokenId, string Token, DateTimeOffset LinkedAt);
