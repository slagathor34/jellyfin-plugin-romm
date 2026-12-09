using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Accounts;
using Jellyfin.Plugin.RomM.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// Talks to RomM as the service account (HTTP Basic auth; RomM rejects POSTs without an
/// Authorization header) or as a person's linked RomM client token (Bearer). The browser never
/// sees these credentials: every RomM call goes through the plugin.
/// </summary>
public class RommClient
{
    /// <summary>Name of the HttpClient registration.</summary>
    public const string HttpClientName = "RomM";

    /// <summary>Roms fetched per page.</summary>
    internal const int PageSize = 500;

    private static readonly TimeSpan _heartbeatTtl = TimeSpan.FromMinutes(10);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<RommClient> _logger;
    private readonly Func<PluginConfiguration> _config;
    private RommHeartbeat? _heartbeat;
    private DateTime _heartbeatAt;

    /// <summary>
    /// Initializes a new instance of the <see cref="RommClient"/> class using the plugin's saved settings.
    /// </summary>
    /// <param name="httpClientFactory">HttpClient factory.</param>
    /// <param name="logger">The logger.</param>
    public RommClient(IHttpClientFactory httpClientFactory, ILogger<RommClient> logger)
        : this(httpClientFactory, logger, () => Plugin.Instance?.Configuration ?? throw new InvalidOperationException("RomM plugin is not loaded"))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RommClient"/> class with explicit settings (tests).
    /// </summary>
    /// <param name="httpClientFactory">HttpClient factory.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="config">Settings provider.</param>
    internal RommClient(IHttpClientFactory httpClientFactory, ILogger<RommClient> logger, Func<PluginConfiguration> config)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _config = config;
    }

    /// <summary>Gets RomM's public settings (EmulatorJS cores), cached for 10 minutes.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The heartbeat.</returns>
    public async Task<RommHeartbeat> GetHeartbeatAsync(CancellationToken cancellationToken)
    {
        // A cache race only costs a duplicate fetch of a tiny public document, so no lock.
        var cached = _heartbeat;
        if (cached is not null && DateTime.UtcNow - _heartbeatAt <= _heartbeatTtl)
        {
            return cached;
        }

        using var client = CreateClient(authenticated: false);
        cached = await client.GetFromJsonAsync<RommHeartbeat>("api/heartbeat", cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("RomM returned an empty heartbeat");
        _heartbeat = cached;
        _heartbeatAt = DateTime.UtcNow;
        return cached;
    }

    /// <summary>Gets every rom, paging through <c>/api/roms</c>.</summary>
    /// <param name="progress">Receives the fraction fetched (0..1) after every page; may be null.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>All roms.</returns>
    public async Task<IReadOnlyList<RommRom>> GetAllRomsAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using var client = CreateClient(authenticated: true);
        var all = new List<RommRom>();
        int? total = null;
        for (var offset = 0; ; offset += PageSize)
        {
            // The total (for progress) is only asked for once; RomM counts the whole library to answer it.
            var url = string.Format(CultureInfo.InvariantCulture, "api/roms?limit={0}&offset={1}&with_files=true&order_by=name&order_dir=asc", PageSize, offset)
                + (offset == 0 ? "&with_total=true" : string.Empty);
            var page = await client.GetFromJsonAsync<RommRomPage>(url, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("RomM returned an empty rom page");
            total ??= page.Total;
            all.AddRange(page.Items);
            if (page.Items.Count < PageSize)
            {
                break;
            }

            if (total is int known && known > 0)
            {
                progress?.Report(Math.Min(1.0, (double)all.Count / known));
            }
        }

        progress?.Report(1);

        _logger.LogInformation("RomM returned {Count} roms", all.Count);
        return all;
    }

    /// <summary>Gets one rom.</summary>
    /// <param name="romId">The rom id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rom, or null when RomM does not know it.</returns>
    public Task<RommRom?> GetRomAsync(int romId, CancellationToken cancellationToken)
        => GetRomAsync(romId, RommCredentials.Service, cancellationToken);

    /// <summary>Gets one rom as the given RomM account.</summary>
    /// <param name="romId">The rom id.</param>
    /// <param name="credentials">Whose account to use.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rom, or null when RomM does not know it.</returns>
    public async Task<RommRom?> GetRomAsync(int romId, RommCredentials credentials, CancellationToken cancellationToken)
    {
        using var client = CreateClient(credentials);
        using var response = await client.GetAsync(new Uri("api/roms/" + romId.ToString(CultureInfo.InvariantCulture), UriKind.Relative), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RommRom>(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets the firmware (BIOS files) RomM holds for a platform.</summary>
    /// <param name="platformId">The platform id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The firmware list.</returns>
    public Task<IReadOnlyList<RommFirmware>> GetFirmwareAsync(int platformId, CancellationToken cancellationToken)
        => GetFirmwareAsync(platformId, RommCredentials.Service, cancellationToken);

    /// <summary>Gets a platform's firmware as the given RomM account.</summary>
    /// <param name="platformId">The platform id.</param>
    /// <param name="credentials">Whose account to use.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The firmware list.</returns>
    public async Task<IReadOnlyList<RommFirmware>> GetFirmwareAsync(int platformId, RommCredentials credentials, CancellationToken cancellationToken)
    {
        using var client = CreateClient(credentials);
        var url = "api/firmware?platform_id=" + platformId.ToString(CultureInfo.InvariantCulture);
        return await client.GetFromJsonAsync<List<RommFirmware>>(url, cancellationToken).ConfigureAwait(false) ?? new List<RommFirmware>();
    }

    /// <summary>Starts a streamed GET to RomM. The caller disposes the response.</summary>
    /// <param name="relativeUrl">Path and query under the RomM base URL; must be relative.</param>
    /// <param name="range">An HTTP Range header to forward, if any.</param>
    /// <param name="authenticated">Whether to send the service account credentials.</param>
    /// <param name="headOnly">Send HEAD instead of GET (size and type only, no body).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The response, headers read, body not yet buffered.</returns>
    public Task<HttpResponseMessage> SendRawAsync(string relativeUrl, string? range, bool authenticated, bool headOnly, CancellationToken cancellationToken)
        => SendRawAsync(relativeUrl, range, authenticated ? RommCredentials.Service : null, headOnly, cancellationToken);

    /// <summary>Starts a streamed GET (or HEAD) to RomM as the given account, or anonymously. The caller disposes the response.</summary>
    /// <param name="relativeUrl">Path and query under the RomM base URL; must be relative.</param>
    /// <param name="range">An HTTP Range header to forward, if any.</param>
    /// <param name="credentials">Whose account to use; null sends no credentials.</param>
    /// <param name="headOnly">Send HEAD instead of GET.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The response, headers read, body not yet buffered.</returns>
    public async Task<HttpResponseMessage> SendRawAsync(string relativeUrl, string? range, RommCredentials? credentials, bool headOnly, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativeUrl);
        var target = new Uri(relativeUrl.TrimStart('/'), UriKind.Relative);
        var client = credentials is null ? CreateAnonymousClient() : CreateClient(credentials);
        using var request = new HttpRequestMessage(headOnly ? HttpMethod.Head : HttpMethod.Get, target);
        if (!string.IsNullOrEmpty(range))
        {
            request.Headers.TryAddWithoutValidation("Range", range);
        }

        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets the newest save state of a rom.</summary>
    /// <param name="romId">The rom id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The newest state, or null when there is none.</returns>
    public Task<RommState?> GetLatestStateAsync(int romId, CancellationToken cancellationToken)
        => GetLatestStateAsync(romId, RommCredentials.Service, cancellationToken);

    /// <summary>Gets the newest save state of a rom in the given RomM account.</summary>
    /// <param name="romId">The rom id.</param>
    /// <param name="credentials">Whose account to use.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The newest state, or null when there is none.</returns>
    public async Task<RommState?> GetLatestStateAsync(int romId, RommCredentials credentials, CancellationToken cancellationToken)
    {
        using var client = CreateClient(credentials);
        var url = "api/states?rom_id=" + romId.ToString(CultureInfo.InvariantCulture);
        var states = await client.GetFromJsonAsync<List<RommState>>(url, cancellationToken).ConfigureAwait(false) ?? new List<RommState>();
        return states.Where(s => s.RomId == romId).OrderByDescending(s => s.UpdatedAt).FirstOrDefault();
    }

    /// <summary>Stores a save state (and its screenshot) in RomM.</summary>
    /// <param name="romId">The rom id.</param>
    /// <param name="fileName">State file name.</param>
    /// <param name="core">The EmulatorJS core that made it.</param>
    /// <param name="state">The state bytes.</param>
    /// <param name="screenshot">PNG screenshot, if any.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored state.</returns>
    /// <exception cref="HttpRequestException">RomM refused the upload.</exception>
    public Task<RommState> UploadStateAsync(int romId, string fileName, string? core, byte[] state, byte[]? screenshot, CancellationToken cancellationToken)
        => UploadStateAsync(romId, fileName, core, state, screenshot, RommCredentials.Service, cancellationToken);

    /// <summary>Stores a save state in the given RomM account.</summary>
    /// <param name="romId">The rom id.</param>
    /// <param name="fileName">State file name.</param>
    /// <param name="core">The EmulatorJS core that made it.</param>
    /// <param name="state">The state bytes.</param>
    /// <param name="screenshot">PNG screenshot, if any.</param>
    /// <param name="credentials">Whose account to use.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored state.</returns>
    /// <exception cref="HttpRequestException">RomM refused the upload.</exception>
    public async Task<RommState> UploadStateAsync(int romId, string fileName, string? core, byte[] state, byte[]? screenshot, RommCredentials credentials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var client = CreateClient(credentials);
        using var form = new MultipartFormDataContent();
        var stateContent = new ByteArrayContent(state);
        stateContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(stateContent, "stateFile", fileName);
        if (screenshot is { Length: > 0 })
        {
            var shot = new ByteArrayContent(screenshot);
            shot.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(shot, "screenshotFile", Path.ChangeExtension(fileName, ".png"));
        }

        var url = "api/states?rom_id=" + romId.ToString(CultureInfo.InvariantCulture) + "&emulator=emulatorjs";
        if (!string.IsNullOrEmpty(core))
        {
            url += "&core=" + Uri.EscapeDataString(core);
        }

        using var response = await client.PostAsync(new Uri(url, UriKind.Relative), form, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            // The body is RomM's error JSON (no secrets); the status is what matters for the log.
            _logger.LogWarning("RomM refused a save state for rom {RomId}: HTTP {Status}", romId, (int)response.StatusCode);
            response.EnsureSuccessStatusCode();
        }

        return await response.Content.ReadFromJsonAsync<RommState>(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("RomM returned an empty state");
    }

    /// <summary>Exchanges a RomM pair code for the token it was made for (no credentials: the code is the secret).</summary>
    /// <param name="code">The pair code the person got in RomM.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The token, or null when RomM rejects the code (wrong, used or expired).</returns>
    public async Task<RommClientToken?> ExchangePairCodeAsync(string code, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        using var client = CreateAnonymousClient();
        using var response = await client.PostAsJsonAsync(new Uri("api/client-tokens/exchange", UriKind.Relative), new { code = code.Trim() }, cancellationToken).ConfigureAwait(false);
        if ((int)response.StatusCode is >= 400 and < 500)
        {
            // RomM's answer for a wrong, used or expired code; the caller asks the person for a new one.
            _logger.LogInformation("RomM rejected a pair code: HTTP {Status}", (int)response.StatusCode);
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RommClientToken>(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The RomM user the credentials belong to.</summary>
    /// <param name="credentials">The credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user.</returns>
    public async Task<RommUser> GetMeAsync(RommCredentials credentials, CancellationToken cancellationToken)
    {
        using var client = CreateClient(credentials);
        return await client.GetFromJsonAsync<RommUser>("api/users/me", cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("RomM returned no user");
    }

    /// <summary>Deletes a client token in RomM, best effort (the token may lack the scope to delete itself).</summary>
    /// <param name="tokenId">The token id.</param>
    /// <param name="credentials">The token's own credentials.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when RomM deleted it.</returns>
    public async Task<bool> RevokeTokenAsync(int tokenId, RommCredentials credentials, CancellationToken cancellationToken)
    {
        using var client = CreateClient(credentials);
        using var response = await client.DeleteAsync(new Uri("api/client-tokens/" + tokenId.ToString(CultureInfo.InvariantCulture), UriKind.Relative), cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogInformation("RomM did not delete client token {TokenId}: HTTP {Status}; the person can revoke it in RomM", tokenId, (int)response.StatusCode);
        }

        return response.IsSuccessStatusCode;
    }

    private HttpClient CreateClient(bool authenticated)
        => authenticated ? CreateClient(RommCredentials.Service) : CreateAnonymousClient();

    private HttpClient CreateClient(RommCredentials credentials)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        var client = CreateAnonymousClient();
        if (credentials.IsService)
        {
            var config = _config();
            var raw = Encoding.UTF8.GetBytes(config.RommUsername + ":" + config.RommPassword);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(raw));
        }
        else
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credentials.Token);
        }

        return client;
    }

    private HttpClient CreateAnonymousClient()
    {
        var url = _config().RommUrl?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var baseAddress)
            || (baseAddress.Scheme != Uri.UriSchemeHttp && baseAddress.Scheme != Uri.UriSchemeHttps))
        {
            throw new HttpRequestException("The RomM URL is not set: enter it under Dashboard, Plugins, RomM (for example http://romm:8080).");
        }

        var client = _httpClientFactory.CreateClient(HttpClientName);
        client.BaseAddress = baseAddress;

        // ROM and core downloads can be large; every call carries a cancellation token instead.
        client.Timeout = Timeout.InfiniteTimeSpan;
        return client;
    }
}
