using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Accounts;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Emulation;
using Jellyfin.Plugin.RomM.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Jellyfin.Plugin.RomM.Controllers;

/// <summary>
/// The plugin's HTTP surface under /RomM. Everything that touches RomM data needs a Jellyfin
/// login; the RomM service account never leaves the server.
/// </summary>
[ApiController]
[Route("RomM")]
public class RommController : ControllerBase
{
    /// <summary>Largest save state accepted from a browser.</summary>
    internal const long MaxStateBytes = 64L * 1024 * 1024;

    private static readonly Lazy<byte[]> _clientScript = new(() => ReadResource("Web.client.js"));
    private static readonly Lazy<byte[]> _playerPage = new(() => ReadResource("Web.player.html"));
    private static readonly Lazy<byte[]> _playerScript = new(() => ReadResource("Web.player.js"));
    private static readonly Lazy<byte[]> _tvSlate = new(() => ReadResource("Web.tv-slate.mp4"));

    private readonly RommClient _client;
    private readonly RommAccountStore _accounts;
    private readonly ILogger<RommController> _logger;
    private readonly Func<bool> _allowShared;

    /// <summary>
    /// Initializes a new instance of the <see cref="RommController"/> class.
    /// </summary>
    /// <param name="client">RomM client.</param>
    /// <param name="accounts">Linked RomM accounts.</param>
    /// <param name="logger">The logger.</param>
    public RommController(RommClient client, RommAccountStore accounts, ILogger<RommController> logger)
        : this(client, accounts, logger, () => Plugin.Instance?.Configuration.AllowSharedAccount ?? true)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RommController"/> class with an explicit sharing setting (tests).
    /// </summary>
    /// <param name="client">RomM client.</param>
    /// <param name="accounts">Linked RomM accounts.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="allowShared">Whether unlinked users may play as the shared account.</param>
    internal RommController(RommClient client, RommAccountStore accounts, ILogger<RommController> logger, Func<bool> allowShared)
    {
        _client = client;
        _accounts = accounts;
        _logger = logger;
        _allowShared = allowShared;
    }

    /// <summary>The script Jellyfin Web loads (injected into index.html). Public: it holds no data.</summary>
    /// <returns>JavaScript.</returns>
    [HttpGet("client.js")]
    [AllowAnonymous]
    public ActionResult ClientScript()
    {
        Response.Headers.CacheControl = "no-cache";
        return File(_clientScript.Value, "application/javascript; charset=utf-8");
    }

    /// <summary>The player page shown in the overlay. Public: it holds no data and fetches the game with the viewer's token.</summary>
    /// <param name="romId">RomM rom id.</param>
    /// <returns>HTML.</returns>
    [HttpGet("Play/{romId:int}")]
    [AllowAnonymous]
    public ActionResult Play([FromRoute] int romId)
    {
        _ = romId; // The page reads the id from its own URL.
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "frame-ancestors 'self'";

        // The page URL carries the viewer's Jellyfin token (?api_key=); keep it out of Referer headers.
        Response.Headers["Referrer-Policy"] = "no-referrer";

        // Lets threaded cores use SharedArrayBuffer when the page is opened on its own; every
        // resource it loads is same-origin through this controller.
        Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
        Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
        return File(_playerPage.Value, "text/html; charset=utf-8");
    }

    /// <summary>What the player needs to start a rom.</summary>
    /// <param name="romId">RomM rom id.</param>
    /// <returns>Launch info; 404 unknown rom; 409 not playable in a browser.</returns>
    [HttpGet("Game/{romId:int}")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<GameLaunchInfo>> Game([FromRoute] int romId)
    {
        if (Credentials() is not RommCredentials credentials)
        {
            return LinkRequired();
        }

        var ct = HttpContext.RequestAborted;
        var rom = await _client.GetRomAsync(romId, credentials, ct).ConfigureAwait(false);
        if (rom is null)
        {
            return NotFound();
        }

        var heartbeat = await _client.GetHeartbeatAsync(ct).ConfigureAwait(false);
        var firmware = await _client.GetFirmwareAsync(rom.PlatformId, credentials, ct).ConfigureAwait(false);
        return GameLaunchInfo.For(rom, heartbeat.Emulation.Cores, firmware) is GameLaunchInfo info ? info : Conflict();
    }

    /// <summary>The ROM bytes, streamed from RomM (Range supported).</summary>
    /// <param name="romId">RomM rom id.</param>
    /// <param name="fileName">Ignored except as a file name for EmulatorJS; the server picks the file.</param>
    /// <returns>The ROM.</returns>
    [HttpGet("Rom/{romId:int}/{fileName}")]
    [HttpHead("Rom/{romId:int}/{fileName}")]
    [Authorize]
    public async Task<ActionResult> Rom([FromRoute] int romId, [FromRoute] string fileName)
    {
        _ = fileName;
        if (Credentials() is not RommCredentials credentials)
        {
            return LinkRequired();
        }

        var rom = await _client.GetRomAsync(romId, credentials, HttpContext.RequestAborted).ConfigureAwait(false);
        if (rom is null)
        {
            return NotFound();
        }

        var url = "api/roms/" + romId.ToString(CultureInfo.InvariantCulture) + "/content/"
            + Uri.EscapeDataString(EmulatorSelector.GameFileName(rom)) + "?purpose=play";
        await ProxyAsync(url, credentials, cacheFor: null).ConfigureAwait(false);
        return new EmptyResult();
    }

    /// <summary>The BIOS for the rom's platform, streamed from RomM.</summary>
    /// <param name="romId">RomM rom id.</param>
    /// <param name="fileName">Ignored except as a file name for EmulatorJS.</param>
    /// <returns>The BIOS file.</returns>
    [HttpGet("Bios/{romId:int}/{fileName}")]
    [HttpHead("Bios/{romId:int}/{fileName}")]
    [Authorize]
    public async Task<ActionResult> Bios([FromRoute] int romId, [FromRoute] string fileName)
    {
        _ = fileName;
        if (Credentials() is not RommCredentials credentials)
        {
            return LinkRequired();
        }

        var ct = HttpContext.RequestAborted;
        var rom = await _client.GetRomAsync(romId, credentials, ct).ConfigureAwait(false);
        if (rom is null)
        {
            return NotFound();
        }

        var bios = EmulatorSelector.SelectBios(await _client.GetFirmwareAsync(rom.PlatformId, credentials, ct).ConfigureAwait(false));
        if (bios is null)
        {
            return NotFound();
        }

        var url = "api/firmware/" + bios.Id.ToString(CultureInfo.InvariantCulture) + "/content/" + Uri.EscapeDataString(bios.FileName);
        await ProxyAsync(url, credentials, cacheFor: null).ConfigureAwait(false);
        return new EmptyResult();
    }

    /// <summary>The newest save state of a rom (shared account: everybody's latest).</summary>
    /// <param name="romId">RomM rom id.</param>
    /// <returns>State bytes, or 404 when there is none.</returns>
    [HttpGet("State/{romId:int}")]
    [Authorize]
    public async Task<ActionResult> GetState([FromRoute] int romId)
    {
        if (Credentials() is not RommCredentials credentials)
        {
            return LinkRequired();
        }

        var state = await _client.GetLatestStateAsync(romId, credentials, HttpContext.RequestAborted).ConfigureAwait(false);
        if (state is null)
        {
            return NotFound();
        }

        await ProxyAsync("api/states/" + state.Id.ToString(CultureInfo.InvariantCulture) + "/content", credentials, cacheFor: null).ConfigureAwait(false);
        return new EmptyResult();
    }

    /// <summary>Stores a save state in RomM.</summary>
    /// <param name="romId">RomM rom id.</param>
    /// <param name="state">The state file.</param>
    /// <param name="screenshot">Optional PNG screenshot.</param>
    /// <returns>The stored state id.</returns>
    [HttpPost("State/{romId:int}")]
    [Authorize]
    [RequestSizeLimit(MaxStateBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxStateBytes)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult> PostState([FromRoute] int romId, IFormFile? state, IFormFile? screenshot)
    {
        if (state is null || state.Length == 0)
        {
            return BadRequest("A non-empty 'state' file is required.");
        }

        if (Credentials() is not RommCredentials credentials)
        {
            return LinkRequired();
        }

        var ct = HttpContext.RequestAborted;
        var rom = await _client.GetRomAsync(romId, credentials, ct).ConfigureAwait(false);
        if (rom is null)
        {
            return NotFound();
        }

        var heartbeat = await _client.GetHeartbeatAsync(ct).ConfigureAwait(false);
        var core = EmulatorSelector.SelectCore(rom.PlatformSlug, heartbeat.Emulation.Cores);
        var stateBytes = await ReadAllAsync(state).ConfigureAwait(false);
        var shotBytes = screenshot is { Length: > 0 } ? await ReadAllAsync(screenshot).ConfigureAwait(false) : null;
        try
        {
            var stored = await _client.UploadStateAsync(romId, GameLaunchInfo.StateFileName(rom, DateTimeOffset.UtcNow), core, stateBytes, shotBytes, credentials, ct).ConfigureAwait(false);
            return Ok(new { id = stored.Id });
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Save state for rom {RomId} was not stored", romId);
            return StatusCode(StatusCodes.Status502BadGateway);
        }
    }

    /// <summary>EmulatorJS files (loader, cores, BIOS helpers) from RomM's bundled copy. Public, like on RomM.</summary>
    /// <param name="path">Asset path under emulatorjs/data.</param>
    /// <returns>The asset.</returns>
    [HttpGet("ejs/{**path}")]
    [HttpHead("ejs/{**path}")]
    [AllowAnonymous]
    public async Task<ActionResult> EmulatorAsset([FromRoute] string? path)
    {
        if (!ProxyPaths.TryNormalizeAssetPath(path, out var asset))
        {
            return BadRequest();
        }

        await ProxyAsync("assets/emulatorjs/data/" + asset, credentials: null, cacheFor: TimeSpan.FromDays(7)).ConfigureAwait(false);
        return new EmptyResult();
    }

    /// <summary>
    /// Target of the library's .strm files. Native apps (the Android TV app) cannot run EmulatorJS; their video
    /// player gets a 12 s slate saying games play in the TV's web browser.
    /// </summary>
    /// <param name="romId">RomM rom id.</param>
    /// <returns>The slate video (Range supported).</returns>
    [HttpGet("Launch/{romId:int}")]
    [HttpHead("Launch/{romId:int}")]
    [AllowAnonymous]
    public ActionResult Launch([FromRoute] int romId)
    {
        _ = romId;
        return File(_tvSlate.Value, "video/mp4", enableRangeProcessing: true);
    }

    /// <summary>The player page's script (public, like the page: it holds no data).</summary>
    /// <returns>JavaScript.</returns>
    [HttpGet("player.js")]
    [AllowAnonymous]
    public ActionResult PlayerScript()
    {
        Response.Headers.CacheControl = "no-cache";
        return File(_playerScript.Value, "application/javascript; charset=utf-8");
    }

    /// <summary>The signed-in user's RomM account, the shared account when allowed, or null when they must link.</summary>
    private RommCredentials? Credentials()
    {
        var account = RommAccountController.CurrentUserId(User) is Guid userId ? _accounts.Get(userId) : null;
        return CredentialSelector.Select(account, _allowShared());
    }

    private ObjectResult LinkRequired() => StatusCode(StatusCodes.Status403Forbidden, new { linkRequired = true });

    private static byte[] ReadResource(string name)
    {
        var resource = typeof(Plugin).Namespace + "." + name;
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded resource " + resource);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static async Task<byte[]> ReadAllAsync(IFormFile file)
    {
        var stream = file.OpenReadStream();
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer).ConfigureAwait(false);
            return buffer.ToArray();
        }
    }

    /// <summary>Streams a RomM response to the browser without buffering it.</summary>
    private async Task ProxyAsync(string relativeUrl, RommCredentials? credentials, TimeSpan? cacheFor)
    {
        var ct = HttpContext.RequestAborted;
        var range = Request.Headers.Range.ToString();

        // EmulatorJS sizes downloads with HEAD before it GETs them; answer HEAD with RomM's headers only.
        var headOnly = HttpMethods.IsHead(Request.Method);
        using var upstream = await _client.SendRawAsync(relativeUrl, range, credentials, headOnly, ct).ConfigureAwait(false);

        if (!upstream.IsSuccessStatusCode)
        {
            // Never relay RomM's 401/403/500 as-is: a 401 here would look like the viewer's
            // Jellyfin login failing. 404 and 416 keep their meaning.
            Response.StatusCode = upstream.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.RequestedRangeNotSatisfiable
                ? (int)upstream.StatusCode
                : StatusCodes.Status502BadGateway;
            _logger.LogWarning("RomM answered HTTP {Status} for a proxied request", (int)upstream.StatusCode);
            return;
        }

        Response.StatusCode = (int)upstream.StatusCode;
        var headers = upstream.Content.Headers;
        if (headers.ContentType is not null)
        {
            Response.ContentType = headers.ContentType.ToString();
        }

        Response.ContentLength = headers.ContentLength;
        if (headers.ContentRange is not null)
        {
            Response.Headers.ContentRange = headers.ContentRange.ToString();
        }

        if (upstream.Headers.AcceptRanges.Count > 0)
        {
            Response.Headers.AcceptRanges = upstream.Headers.AcceptRanges.ToString();
        }

        Response.Headers.CacheControl = cacheFor is TimeSpan age
            ? "public, max-age=" + ((long)age.TotalSeconds).ToString(CultureInfo.InvariantCulture)
            : "private, no-store";
        Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";

        if (!headOnly)
        {
            await upstream.Content.CopyToAsync(Response.Body, ct).ConfigureAwait(false);
        }
    }
}
