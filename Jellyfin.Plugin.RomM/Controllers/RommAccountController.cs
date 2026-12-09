using System;
using System.Linq;
using System.Net.Http;
using System.Security.Claims;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Accounts;
using Jellyfin.Plugin.RomM.Api;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.RomM.Controllers;

/// <summary>
/// Links a Jellyfin user to their own RomM account with a RomM pair code (no RomM password reaches Jellyfin),
/// shows and removes the link, and lists links for admins (never tokens).
/// </summary>
[ApiController]
[Route("RomM")]
public class RommAccountController : ControllerBase
{
    /// <summary>The claim Jellyfin puts the signed-in user's id in.</summary>
    internal const string UserIdClaim = "Jellyfin-UserId";

    private readonly RommClient _client;
    private readonly RommAccountStore _store;
    private readonly ILogger<RommAccountController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RommAccountController"/> class.
    /// </summary>
    /// <param name="client">RomM client.</param>
    /// <param name="store">Linked accounts.</param>
    /// <param name="logger">The logger.</param>
    public RommAccountController(RommClient client, RommAccountStore store, ILogger<RommAccountController> logger)
    {
        _client = client;
        _store = store;
        _logger = logger;
    }

    /// <summary>The signed-in user's link.</summary>
    /// <returns>{ linked, rommUsername }.</returns>
    [HttpGet("Account")]
    [Authorize]
    public ActionResult Account()
    {
        if (CurrentUserId(User) is not Guid userId)
        {
            return Unauthorized();
        }

        var account = _store.Get(userId);
        var config = Plugin.Instance?.Configuration;
        var allowShared = config?.AllowSharedAccount ?? true;
        var rommTokensUrl = RommPages.ClientTokens(config?.RommPublicUrl);
        return Ok(new { linked = account is not null, rommUsername = account?.RommUsername, allowShared, rommTokensUrl });
    }

    /// <summary>Links the signed-in user's RomM account with a pair code made in RomM.</summary>
    /// <param name="request">The pair code.</param>
    /// <returns>{ rommUsername }, or 400 when RomM rejects the code.</returns>
    [HttpPost("Account/Link")]
    [Authorize]
    public async Task<ActionResult> Link([FromBody] LinkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (CurrentUserId(User) is not Guid userId)
        {
            return Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(request.Code))
        {
            return BadRequest(new { error = "Enter the pair code RomM showed you." });
        }

        var ct = HttpContext.RequestAborted;
        var token = await _client.ExchangePairCodeAsync(request.Code, ct).ConfigureAwait(false);
        if (token is null || string.IsNullOrEmpty(token.RawToken))
        {
            return BadRequest(new { error = "RomM did not accept that code. Codes work once and expire quickly; make a new one." });
        }

        var me = await _client.GetMeAsync(RommCredentials.For(new RommAccount(token.UserId, string.Empty, token.Id, token.RawToken, DateTimeOffset.UtcNow)), ct).ConfigureAwait(false);
        _store.Set(userId, new RommAccount(me.Id, me.Username, token.Id, token.RawToken, DateTimeOffset.UtcNow));
        _logger.LogInformation("Jellyfin user {UserId} linked RomM account {RommUser}", userId, me.Username);
        return Ok(new { rommUsername = me.Username });
    }

    /// <summary>Removes the signed-in user's link (and asks RomM to delete the token).</summary>
    /// <returns>204.</returns>
    [HttpDelete("Account")]
    [Authorize]
    public async Task<ActionResult> Unlink()
    {
        if (CurrentUserId(User) is not Guid userId)
        {
            return Unauthorized();
        }

        await ForgetAsync(userId).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>All links, for the plugin settings page. Admins only; no tokens.</summary>
    /// <returns>[{ jellyfinUserId, rommUsername, linkedAt }].</returns>
    [HttpGet("Accounts")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult Accounts()
    {
        return Ok(_store.List()
            .OrderBy(kv => kv.Value.RommUsername, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new { jellyfinUserId = kv.Key.ToString("N"), rommUsername = kv.Value.RommUsername, linkedAt = kv.Value.LinkedAt })
            .ToList());
    }

    /// <summary>Removes one user's link. Admins only.</summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <returns>204, or 404 when the user has no link.</returns>
    [HttpDelete("Accounts/{userId:guid}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> UnlinkUser([FromRoute] Guid userId)
    {
        return await ForgetAsync(userId).ConfigureAwait(false) ? NoContent() : NotFound();
    }

    private async Task<bool> ForgetAsync(Guid userId)
    {
        var removed = _store.Remove(userId);
        if (removed is null)
        {
            return false;
        }

        // Best effort: the token may not hold the scope to delete itself, or RomM may be down; the link is
        // already gone here and the person can revoke the token in RomM.
        try
        {
            await _client.RevokeTokenAsync(removed.TokenId, RommCredentials.For(removed), HttpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Could not reach RomM to delete client token {TokenId}; the person can revoke it in RomM", removed.TokenId);
        }

        _logger.LogInformation("Jellyfin user {UserId} unlinked RomM account {RommUser}", userId, removed.RommUsername);
        return true;
    }

    /// <summary>The signed-in user's id, from Jellyfin's claim.</summary>
    /// <param name="user">The request's principal.</param>
    /// <returns>The id, or null when the request carries none.</returns>
    internal static Guid? CurrentUserId(ClaimsPrincipal user)
        => Guid.TryParse(user?.FindFirst(UserIdClaim)?.Value, out var id) ? id : null;
}
