using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Accounts;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

/// <summary>Drives <see cref="RommClient"/> through a real HttpClient with a recording handler that answers like RomM.</summary>
public class RommClientTests
{
    private readonly PluginConfiguration _config = new()
    {
        RommUrl = "http://romm.test:8097/",
        RommUsername = "jellyfin",
        RommPassword = "s3cret:with:colons",
    };

    private static string RomsJson(int count, int startId, int? total = null) => JsonSerializer.Serialize(new
    {
        items = Enumerable.Range(startId, count).Select(i => new { id = i, name = "Game " + i, fs_name = "g" + i + ".nes", platform_slug = "nes", updated_at = "2026-12-01T00:00:00Z" }),
        total,
    });

    private (RommClient Client, RecordingHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new RecordingHandler(respond);
        return (new RommClient(new SingleClientFactory(handler), NullLogger<RommClient>.Instance, () => _config), handler);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public void A_fresh_install_has_no_romm_address_built_in()
    {
        var fresh = new PluginConfiguration();

        Assert.Equal(string.Empty, fresh.RommUrl);
        Assert.Null(typeof(PluginConfiguration).GetProperty("RommPublicUrl"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("romm.local:8097")]
    [InlineData("ftp://romm.local")]
    public async Task Calls_fail_as_a_romm_error_until_an_http_address_is_set(string url)
    {
        _config.RommUrl = url;
        var (client, handler) = Create(_ => Json("{}"));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetHeartbeatAsync(TestContext.Current.CancellationToken));

        Assert.Contains("RomM URL", ex.Message, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetAllRomsAsync_pages_until_a_short_page_and_returns_every_rom()
    {
        var (client, handler) = Create(req =>
            Json(req.RequestUri!.Query.Contains("offset=0", StringComparison.Ordinal) ? RomsJson(RommClient.PageSize, 1) : RomsJson(3, 1000)));

        var roms = await client.GetAllRomsAsync(null, TestContext.Current.CancellationToken);

        Assert.Equal(RommClient.PageSize + 3, roms.Count);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("/api/roms", handler.Requests[1].Path);
        Assert.Contains("limit=500", handler.Requests[1].Query, StringComparison.Ordinal);
        Assert.Contains("offset=500", handler.Requests[1].Query, StringComparison.Ordinal);
        Assert.Contains("with_files=true", handler.Requests[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAllRomsAsync_reports_progress_after_every_page_using_rommss_total()
    {
        // 1,003 roms in pages of 500: RomM gives the total on the first page (with_total=true).
        var (client, handler) = Create(req =>
        {
            var query = req.RequestUri!.Query;
            return Json(query.Contains("offset=0", StringComparison.Ordinal) ? RomsJson(RommClient.PageSize, 1, total: 1003)
                : query.Contains("offset=500", StringComparison.Ordinal) ? RomsJson(RommClient.PageSize, 501)
                : RomsJson(3, 1001));
        });
        var seen = new List<double>();

        await client.GetAllRomsAsync(new SyncProgress(seen), TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 500 / 1003.0, 1000 / 1003.0, 1.0 }, seen);
        Assert.Contains("with_total=true", handler.Requests[0].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAllRomsAsync_reports_only_completion_when_romm_gives_no_total()
    {
        var (client, _) = Create(req => Json(req.RequestUri!.Query.Contains("offset=0", StringComparison.Ordinal) ? RomsJson(RommClient.PageSize, 1) : RomsJson(3, 1000)));
        var seen = new List<double>();

        await client.GetAllRomsAsync(new SyncProgress(seen), TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 1.0 }, seen);
    }

    [Fact]
    public async Task GetAllRomsAsync_reports_completion_for_an_empty_library()
    {
        var (client, _) = Create(_ => Json(RomsJson(0, 1, total: 0)));
        var seen = new List<double>();

        await client.GetAllRomsAsync(new SyncProgress(seen), TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 1.0 }, seen);
    }

    [Fact]
    public async Task GetAllRomsAsync_stops_after_one_request_when_the_library_is_small()
    {
        var (client, handler) = Create(_ => Json(RomsJson(2, 1)));

        var roms = await client.GetAllRomsAsync(null, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 1, 2 }, roms.Select(r => r.Id).ToArray());
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Authenticated_calls_send_basic_auth_for_the_service_account()
    {
        var (client, handler) = Create(_ => Json(RomsJson(0, 1)));

        await client.GetAllRomsAsync(null, TestContext.Current.CancellationToken);

        var auth = handler.Requests.Single().Authorization;
        Assert.StartsWith("Basic ", auth, StringComparison.Ordinal);
        Assert.Equal("jellyfin:s3cret:with:colons", Encoding.UTF8.GetString(Convert.FromBase64String(auth!["Basic ".Length..])));
    }

    [Fact]
    public async Task Heartbeat_is_fetched_without_credentials_and_cached()
    {
        var (client, handler) = Create(_ => Json("{\"EMULATION\":{\"DISABLE_EMULATOR_JS\":false,\"EJS_CORES\":{\"snes\":[\"snes9x\"]}}}"));

        var first = await client.GetHeartbeatAsync(TestContext.Current.CancellationToken);
        var second = await client.GetHeartbeatAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "snes9x" }, first.Emulation.Cores["snes"]);
        Assert.Same(first, second);
        Assert.Single(handler.Requests);
        Assert.Null(handler.Requests[0].Authorization);
    }

    [Fact]
    public async Task GetRomAsync_returns_null_for_an_unknown_rom()
    {
        var (client, _) = Create(_ => Json("{\"detail\":\"Rom not found\"}", HttpStatusCode.NotFound));

        Assert.Null(await client.GetRomAsync(999, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetRomAsync_surfaces_server_errors_instead_of_pretending_the_rom_is_missing()
    {
        var (client, _) = Create(_ => Json("{}", HttpStatusCode.InternalServerError));

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetRomAsync(1, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetLatestStateAsync_picks_the_newest_state_of_that_rom()
    {
        var (client, handler) = Create(_ => Json("""
            [
              {"id": 1, "rom_id": 42, "file_name": "a.state", "updated_at": "2026-12-01T10:00:00Z"},
              {"id": 2, "rom_id": 42, "file_name": "b.state", "updated_at": "2026-12-07T10:00:00Z"},
              {"id": 3, "rom_id": 7,  "file_name": "other.state", "updated_at": "2026-12-08T10:00:00Z"},
              {"id": 4, "rom_id": 42, "file_name": "c.state", "updated_at": "2026-12-03T10:00:00Z"}
            ]
            """));

        var state = await client.GetLatestStateAsync(42, TestContext.Current.CancellationToken);

        Assert.Equal(2, state!.Id);
        Assert.Equal("rom_id=42", handler.Requests.Single().Query.TrimStart('?'));
    }

    [Fact]
    public async Task GetLatestStateAsync_returns_null_when_the_rom_has_no_states()
    {
        var (client, _) = Create(_ => Json("[]"));

        Assert.Null(await client.GetLatestStateAsync(42, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UploadStateAsync_posts_multipart_state_and_screenshot_with_rom_and_core()
    {
        var (client, handler) = Create(_ => Json("{\"id\": 77, \"rom_id\": 42, \"file_name\": \"Super Metroid.state\", \"updated_at\": \"2026-12-08T10:00:00Z\"}"));

        var stored = await client.UploadStateAsync(42, "Super Metroid.state", "snes9x", new byte[] { 1, 2, 3 }, new byte[] { 0x89, 0x50 }, TestContext.Current.CancellationToken);

        Assert.Equal(77, stored.Id);
        var request = handler.Requests.Single();
        Assert.Equal("POST", request.Method);
        Assert.Equal("/api/states", request.Path);
        Assert.Equal("?rom_id=42&emulator=emulatorjs&core=snes9x", request.Query);
        Assert.NotNull(request.Authorization);
        Assert.Contains("name=stateFile; filename=\"Super Metroid.state\"", request.Body, StringComparison.Ordinal);
        Assert.Contains("name=screenshotFile; filename=\"Super Metroid.png\"", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UploadStateAsync_throws_when_romm_refuses_the_state()
    {
        var (client, _) = Create(_ => Json("{\"detail\":\"Forbidden\"}", HttpStatusCode.Forbidden));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.UploadStateAsync(42, "x.state", null, new byte[] { 1 }, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SendRawAsync_forwards_range_and_omits_credentials_when_asked()
    {
        var (client, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(new byte[] { 9 }) });

        using var response = await client.SendRawAsync("/assets/emulatorjs/data/loader.js", "bytes=0-0", authenticated: false, headOnly: false, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        var request = handler.Requests.Single();
        Assert.Equal("/assets/emulatorjs/data/loader.js", request.Path);
        Assert.Equal("bytes=0-0", request.Range);
        Assert.Null(request.Authorization);
    }

    /// <summary>Records reports synchronously (Progress&lt;T&gt; would post them later).</summary>
    private sealed class SyncProgress : IProgress<double>
    {
        private readonly List<double> _values;

        public SyncProgress(List<double> values) => _values = values;

        public void Report(double value) => _values.Add(value);
    }

    /// <summary>What the fake RomM saw.</summary>
    private sealed record SeenRequest(string Method, string Path, string Query, string? Authorization, string? Range, string Body);

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        public List<SeenRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new SeenRequest(
                request.Method.Method,
                request.RequestUri!.AbsolutePath,
                request.RequestUri.Query,
                request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("Range", out var range) ? range.Single() : null,
                body));
            return _respond(request);
        }
    }

    private sealed class SingleClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public SingleClientFactory(HttpMessageHandler handler) => _handler = handler;

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }
}

/// <summary>Per-person RomM accounts: pair-code exchange and Bearer tokens.</summary>
public class RommClientAccountTests
{
    private readonly PluginConfiguration _config = new() { RommUrl = "http://romm.test:8097", RommUsername = "jellyfin", RommPassword = "pw" };
    private readonly List<HttpRequestMessage> _seen = new();
    private readonly List<string> _bodies = new();

    private RommClient Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new Handler(req =>
        {
            _seen.Add(req);
            _bodies.Add(req.Content is null ? string.Empty : req.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            return respond(req);
        });
        return new RommClient(new Factory(handler), NullLogger<RommClient>.Instance, () => _config);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static RommCredentials Alice => RommCredentials.For(new Accounts.RommAccount(3, "alice", 41, "rmm_abc123", DateTimeOffset.UnixEpoch));

    [Fact]
    public async Task ExchangePairCodeAsync_posts_the_code_without_credentials_and_returns_the_token()
    {
        var client = Create(_ => Json("{\"id\": 41, \"user_id\": 3, \"name\": \"jellyfin\", \"scopes\": [\"roms.read\"], \"raw_token\": \"rmm_abc123\", \"created_at\": \"x\"}"));

        var token = await client.ExchangePairCodeAsync("ABCD-1234", TestContext.Current.CancellationToken);

        Assert.Equal((41, 3, "rmm_abc123"), (token!.Id, token.UserId, token.RawToken));
        var request = _seen.Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/api/client-tokens/exchange", request.RequestUri!.AbsolutePath);
        Assert.Null(request.Headers.Authorization);
        Assert.Equal("{\"code\":\"ABCD-1234\"}", _bodies.Single());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task ExchangePairCodeAsync_returns_null_for_a_rejected_code(HttpStatusCode status)
    {
        var client = Create(_ => Json("{\"detail\":\"Invalid or expired code\"}", status));

        Assert.Null(await client.ExchangePairCodeAsync("WRONG", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExchangePairCodeAsync_surfaces_server_errors()
    {
        var client = Create(_ => Json("{}", HttpStatusCode.InternalServerError));

        await Assert.ThrowsAsync<HttpRequestException>(() => client.ExchangePairCodeAsync("X", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetMeAsync_sends_the_persons_token_as_bearer()
    {
        var client = Create(_ => Json("{\"id\": 3, \"username\": \"alice\", \"role\": \"admin\"}"));

        var me = await client.GetMeAsync(Alice, TestContext.Current.CancellationToken);

        Assert.Equal((3, "alice"), (me.Id, me.Username));
        Assert.Equal("Bearer", _seen.Single().Headers.Authorization!.Scheme);
        Assert.Equal("rmm_abc123", _seen.Single().Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task Game_requests_run_as_the_person_when_given_their_credentials()
    {
        var client = Create(req => req.RequestUri!.AbsolutePath == "/api/roms/42"
            ? Json("{\"id\": 42, \"fs_name\": \"g.sfc\", \"platform_slug\": \"snes\", \"updated_at\": \"x\"}")
            : Json("[]"));

        await client.GetRomAsync(42, Alice, TestContext.Current.CancellationToken);
        await client.GetLatestStateAsync(42, Alice, TestContext.Current.CancellationToken);
        await client.GetFirmwareAsync(3, Alice, TestContext.Current.CancellationToken);

        Assert.All(_seen, r => Assert.Equal("Bearer rmm_abc123", r.Headers.Authorization!.ToString()));
    }

    [Fact]
    public async Task UploadStateAsync_and_SendRawAsync_use_the_persons_token()
    {
        var client = Create(req => req.Method == HttpMethod.Post
            ? Json("{\"id\": 7, \"rom_id\": 42, \"file_name\": \"s.state\", \"updated_at\": \"2026-12-08T10:00:00Z\"}")
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1 }) });

        await client.UploadStateAsync(42, "s.state", "snes9x", new byte[] { 1 }, null, Alice, TestContext.Current.CancellationToken);
        using var raw = await client.SendRawAsync("api/states/7/content", null, Alice, headOnly: false, TestContext.Current.CancellationToken);

        Assert.All(_seen, r => Assert.Equal("Bearer rmm_abc123", r.Headers.Authorization!.ToString()));
    }

    [Fact]
    public async Task The_shared_account_still_uses_basic_auth()
    {
        var client = Create(_ => Json("{\"id\": 1, \"username\": \"jellyfin\"}"));

        await client.GetMeAsync(RommCredentials.Service, TestContext.Current.CancellationToken);

        Assert.Equal("Basic", _seen.Single().Headers.Authorization!.Scheme);
    }

    [Fact]
    public async Task RevokeTokenAsync_deletes_the_token_and_reports_refusal_without_throwing()
    {
        var ok = Create(_ => Json("{}"));
        Assert.True(await ok.RevokeTokenAsync(41, Alice, TestContext.Current.CancellationToken));
        Assert.Equal((HttpMethod.Delete, "/api/client-tokens/41"), (_seen[0].Method, _seen[0].RequestUri!.AbsolutePath));

        var refused = Create(_ => Json("{\"detail\":\"Forbidden\"}", HttpStatusCode.Forbidden));
        Assert.False(await refused.RevokeTokenAsync(41, Alice, TestContext.Current.CancellationToken));
    }

    private sealed class Handler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(_respond(request));
    }

    private sealed class Factory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public Factory(HttpMessageHandler handler) => _handler = handler;

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }
}
