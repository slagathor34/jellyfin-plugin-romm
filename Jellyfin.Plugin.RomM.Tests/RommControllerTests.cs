using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Accounts;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Configuration;
using Jellyfin.Plugin.RomM.Controllers;
using Jellyfin.Plugin.RomM.Emulation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

/// <summary>Drives the real controller with a real HttpContext against a fake RomM.</summary>
public sealed class RommControllerTests : IDisposable
{
    private static readonly Guid Alice = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private readonly string _accountsDir = Path.Combine(Path.GetTempPath(), "romm-ctl-" + Guid.NewGuid().ToString("N"));
    private readonly RommAccountStore _accounts;
    private bool _allowShared = true;

    private const string SuperMetroidJson = """
        {"id": 42, "name": "Super Metroid", "fs_name": "Super Metroid", "fs_name_no_ext": "Super Metroid",
         "platform_id": 3, "platform_slug": "snes", "updated_at": "2026-12-01T00:00:00Z",
         "has_nested_single_file": true, "files": [{"id": 900, "file_name": "Super Metroid (USA, Europe).sfc"}]}
        """;

    private const string SwitchGameJson = """
        {"id": 50, "name": "Odyssey", "fs_name": "odyssey.nsp", "platform_id": 9, "platform_slug": "switch", "updated_at": "x"}
        """;

    private const string HeartbeatJson = """{"EMULATION":{"DISABLE_EMULATOR_JS":false,"EJS_CORES":{"snes":["snes9x"]}}}""";

    private readonly List<HttpRequestMessage> _seen = new();
    private readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> _routes = new(StringComparer.Ordinal);

    public RommControllerTests()
    {
        Directory.CreateDirectory(_accountsDir);
        _accounts = new RommAccountStore(Path.Combine(_accountsDir, "accounts.json"), NullLogger<RommAccountStore>.Instance);
        _routes["/api/heartbeat"] = _ => Json(HeartbeatJson);
        _routes["/api/roms/42"] = _ => Json(SuperMetroidJson);
        _routes["/api/roms/50"] = _ => Json(SwitchGameJson);
        _routes["/api/firmware"] = _ => Json("[]");
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public void Dispose() => Directory.Delete(_accountsDir, recursive: true);

    private (RommController Controller, DefaultHttpContext Http, MemoryStream Body) Create(Guid? signedIn = null)
    {
        var handler = new RouteHandler(_routes, _seen);
        var config = new PluginConfiguration { RommUrl = "http://romm.test:8097", RommUsername = "jellyfin", RommPassword = "pw" };
        var client = new RommClient(new FactoryFor(handler), NullLogger<RommClient>.Instance, () => config);
        var http = new DefaultHttpContext();
        if (signedIn is Guid userId)
        {
            http.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim("Jellyfin-UserId", userId.ToString()) }, "test"));
        }

        var body = new MemoryStream();
        http.Response.Body = body;
        var controller = new RommController(client, _accounts, NullLogger<RommController>.Instance, () => _allowShared)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
        return (controller, http, body);
    }

    private HttpRequestMessage SeenAt(string path) => _seen.Single(r => r.RequestUri!.AbsolutePath == path);

    [Theory]
    [InlineData("../../api/users")]
    [InlineData("cores/../../api/roms")]
    [InlineData("/etc/passwd")]
    public async Task EmulatorAsset_rejects_paths_that_could_reach_other_romm_endpoints(string path)
    {
        var (controller, _, _) = Create();

        var result = await controller.EmulatorAsset(path);

        Assert.IsType<BadRequestResult>(result);
        Assert.Empty(_seen);
    }

    [Fact]
    public async Task EmulatorAsset_streams_from_romm_without_credentials_and_caches_for_a_week()
    {
        _routes["/assets/emulatorjs/data/cores/snes9x-wasm.data"] = _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[] { 1, 2, 3 }),
        };
        var (controller, http, body) = Create();

        await controller.EmulatorAsset("cores/snes9x-wasm.data");

        Assert.Equal(200, http.Response.StatusCode);
        Assert.Equal(new byte[] { 1, 2, 3 }, body.ToArray());
        Assert.Equal("public, max-age=604800", http.Response.Headers.CacheControl.ToString());
        Assert.Equal("same-origin", http.Response.Headers["Cross-Origin-Resource-Policy"].ToString());
        Assert.Null(SeenAt("/assets/emulatorjs/data/cores/snes9x-wasm.data").Headers.Authorization);
    }

    // Uri.EscapeDataString encodes "(", "," and ")" too (%28 %2C %29); RomM's server decodes them back.
    [Fact]
    public async Task Rom_streams_the_file_romm_would_play_with_service_auth_and_range()
    {
        _routes["/api/roms/42/content/Super%20Metroid%20%28USA%2C%20Europe%29.sfc"] = _ => new HttpResponseMessage(HttpStatusCode.PartialContent)
        {
            Content = new ByteArrayContent(new byte[] { 0xAA }),
        };
        var (controller, http, body) = Create();
        http.Request.Headers.Range = "bytes=0-0";

        // The browser-supplied file name is ignored: the server decides which file to fetch.
        await controller.Rom(42, "../../anything.zip");

        Assert.Equal(206, http.Response.StatusCode);
        Assert.Equal(new byte[] { 0xAA }, body.ToArray());
        Assert.Equal("private, no-store", http.Response.Headers.CacheControl.ToString());
        var upstream = SeenAt("/api/roms/42/content/Super%20Metroid%20%28USA%2C%20Europe%29.sfc");
        Assert.Equal("?purpose=play", upstream.RequestUri!.Query);
        Assert.Equal("Basic", upstream.Headers.Authorization!.Scheme);
        Assert.Equal("bytes=0-0", upstream.Headers.GetValues("Range").Single());
    }

    [Fact]
    public async Task Head_request_for_a_rom_returns_romm_size_headers_without_a_body()
    {
        // EmulatorJS sends HEAD first to size its progress bar; a 405 here leaves it stuck loading (seen live 2026-12-08).
        _routes["/api/roms/42/content/Super%20Metroid%20%28USA%2C%20Europe%29.sfc"] = req =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Array.Empty<byte>()) };
            response.Content.Headers.ContentLength = 3145728;
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            return response;
        };
        var (controller, http, body) = Create();
        http.Request.Method = "HEAD";

        await controller.Rom(42, "x.sfc");

        Assert.Equal(200, http.Response.StatusCode);
        Assert.Equal(3145728, http.Response.ContentLength);
        Assert.Equal(0, body.Length);
        Assert.Equal(HttpMethod.Head, SeenAt("/api/roms/42/content/Super%20Metroid%20%28USA%2C%20Europe%29.sfc").Method);
    }

    [Fact]
    public void Proxied_file_endpoints_accept_head_as_well_as_get()
    {
        foreach (var name in new[] { nameof(RommController.Rom), nameof(RommController.Bios), nameof(RommController.EmulatorAsset) })
        {
            var method = typeof(RommController).GetMethod(name)!;
            var verbs = method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), inherit: true)
                .Cast<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>()
                .SelectMany(a => a.HttpMethods)
                .ToHashSet(StringComparer.Ordinal);
            Assert.True(verbs.SetEquals(new[] { "GET", "HEAD" }), $"{name} accepts {string.Join(",", verbs)}");
        }
    }

    [Fact]
    public async Task Romm_auth_failure_is_reported_as_bad_gateway_not_as_a_jellyfin_login_failure()
    {
        _routes["/api/roms/42/content/Super%20Metroid%20%28USA%2C%20Europe%29.sfc"] = _ => Json("{\"detail\":\"Forbidden\"}", HttpStatusCode.Unauthorized);
        var (controller, http, body) = Create();

        await controller.Rom(42, "x.sfc");

        Assert.Equal(502, http.Response.StatusCode);
        Assert.Equal(0, body.Length);
    }

    [Fact]
    public async Task Romm_not_found_stays_not_found()
    {
        _routes["/api/roms/42/content/Super%20Metroid%20%28USA%2C%20Europe%29.sfc"] = _ => Json("{}", HttpStatusCode.NotFound);
        var (controller, http, _) = Create();

        await controller.Rom(42, "x.sfc");

        Assert.Equal(404, http.Response.StatusCode);
    }

    [Fact]
    public async Task Rom_for_an_unknown_rom_is_not_found()
    {
        _routes["/api/roms/7"] = _ => Json("{\"detail\":\"not found\"}", HttpStatusCode.NotFound);
        var (controller, _, _) = Create();

        Assert.IsType<NotFoundResult>(await controller.Rom(7, "x"));
    }

    [Fact]
    public async Task Game_returns_launch_info_for_a_playable_rom()
    {
        var (controller, _, _) = Create();

        var result = await controller.Game(42);

        Assert.Equal(new GameLaunchInfo("Super Metroid", "snes9x", false, "Super Metroid (USA, Europe).sfc", null), result.Value);
        Assert.Equal("?platform_id=3", SeenAt("/api/firmware").RequestUri!.Query);
    }

    [Fact]
    public async Task Game_is_a_conflict_when_the_browser_cannot_run_the_rom()
    {
        var (controller, _, _) = Create();

        var result = await controller.Game(50);

        Assert.IsType<ConflictResult>(result.Result);
    }

    [Fact]
    public async Task PostState_without_a_state_file_is_a_bad_request_and_never_calls_romm()
    {
        var (controller, _, _) = Create();

        var result = await controller.PostState(42, null, null);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(_seen);
    }

    [Fact]
    public async Task PostState_uploads_to_romm_under_a_timestamped_name_with_the_core()
    {
        string? uploadedBody = null;
        _routes["/api/states"] = req =>
        {
            uploadedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return Json("{\"id\": 77, \"rom_id\": 42, \"file_name\": \"s.state\", \"updated_at\": \"2026-12-08T10:00:00Z\"}");
        };
        var (controller, _, _) = Create();
        using var stateStream = new MemoryStream(new byte[] { 5, 6, 7 });
        var state = new FormFile(stateStream, 0, 3, "state", "game.state");

        var result = await controller.PostState(42, state, null);

        Assert.IsType<OkObjectResult>(result);
        var upload = SeenAt("/api/states");
        Assert.Equal(HttpMethod.Post, upload.Method);
        Assert.Equal("?rom_id=42&emulator=emulatorjs&core=snes9x", upload.RequestUri!.Query);
        Assert.Matches("filename=\"Super Metroid \\[jellyfin [0-9]{8}-[0-9]{6}\\]\\.state\"", uploadedBody);
    }

    [Fact]
    public void Play_page_sets_isolation_and_framing_headers()
    {
        var (controller, http, _) = Create();

        var result = Assert.IsType<FileContentResult>(controller.Play(42));

        Assert.Equal("text/html; charset=utf-8", result.ContentType);
        Assert.Contains("<script src=\"../player.js\"></script>", Encoding.UTF8.GetString(result.FileContents), StringComparison.Ordinal);
        Assert.Equal("same-origin", http.Response.Headers["Cross-Origin-Opener-Policy"].ToString());
        Assert.Equal("require-corp", http.Response.Headers["Cross-Origin-Embedder-Policy"].ToString());
        Assert.Equal("frame-ancestors 'self'", http.Response.Headers.ContentSecurityPolicy.ToString());

        // The page URL carries the viewer's Jellyfin token (?api_key=); never leak it in Referer.
        Assert.Equal("no-referrer", http.Response.Headers["Referrer-Policy"].ToString());
    }

    [Fact]
    public void Play_page_never_contains_romm_credentials_or_addresses()
    {
        var (controller, _, _) = Create();

        var html = Encoding.UTF8.GetString(Assert.IsType<FileContentResult>(controller.Play(42)).FileContents);

        Assert.DoesNotContain("romm.test", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Basic ", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ClientScript_is_the_embedded_overlay_script()
    {
        var (controller, _, _) = Create();

        var result = Assert.IsType<FileContentResult>(controller.ClientScript());

        Assert.Equal("application/javascript; charset=utf-8", result.ContentType);
        Assert.Contains("romm-exit", Encoding.UTF8.GetString(result.FileContents), StringComparison.Ordinal);
    }

    [Fact]
    public void PlayerScript_is_the_embedded_player_with_the_controller_exit()
    {
        var (controller, _, _) = Create();

        var result = Assert.IsType<FileContentResult>(controller.PlayerScript());
        var js = Encoding.UTF8.GetString(result.FileContents);

        Assert.Equal("application/javascript; charset=utf-8", result.ContentType);
        Assert.Contains("EJS_pathtodata", js, StringComparison.Ordinal);
        Assert.Contains("romm-request-exit", js, StringComparison.Ordinal);
        Assert.DoesNotContain("romm.test", js, StringComparison.Ordinal);
    }

    [Fact]
    public void Launch_gives_native_tv_apps_a_video_that_says_where_games_play()
    {
        // The Android TV app hands the .strm to its video player; it gets a 12 s slate instead of an error.
        var (controller, _, _) = Create();

        var result = Assert.IsType<FileContentResult>(controller.Launch(42));

        Assert.Equal("video/mp4", result.ContentType);
        Assert.True(result.EnableRangeProcessing);
        Assert.True(result.FileContents.Length > 10_000, "the slate video is embedded");
        Assert.Equal("ftyp", Encoding.ASCII.GetString(result.FileContents, 4, 4));
    }

    [Fact]
    public void Launch_answers_head_for_players_that_probe_first()
    {
        var verbs = typeof(RommController).GetMethod(nameof(RommController.Launch))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().SelectMany(a => a.HttpMethods).ToHashSet(StringComparer.Ordinal);

        Assert.True(verbs.SetEquals(new[] { "GET", "HEAD" }));
    }

    [Fact]
    public async Task A_linked_user_plays_with_their_own_romm_token()
    {
        _accounts.Set(Alice, new RommAccount(3, "alice", 41, "rmm_alice", DateTimeOffset.UnixEpoch));
        _routes["/api/roms/42/content/Super%20Metroid%20%28USA%2C%20Europe%29.sfc"] = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1 }) };
        var (controller, _, _) = Create(Alice);

        await controller.Rom(42, "x.sfc");

        Assert.All(_seen, r => Assert.Equal("Bearer rmm_alice", r.Headers.Authorization!.ToString()));
    }

    [Fact]
    public async Task A_linked_users_save_goes_to_their_romm_account()
    {
        _accounts.Set(Alice, new RommAccount(3, "alice", 41, "rmm_alice", DateTimeOffset.UnixEpoch));
        _routes["/api/states"] = _ => Json("{\"id\": 9, \"rom_id\": 42, \"file_name\": \"s.state\", \"updated_at\": \"2026-12-08T10:00:00Z\"}");
        var (controller, _, _) = Create(Alice);
        using var stream = new MemoryStream(new byte[] { 5 });

        await controller.PostState(42, new FormFile(stream, 0, 1, "state", "game.state"), null);

        Assert.Equal("Bearer rmm_alice", SeenAt("/api/states").Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task An_unlinked_user_plays_as_the_shared_account_when_allowed()
    {
        var (controller, _, _) = Create(Alice);

        await controller.Game(42);

        Assert.Equal("Basic", SeenAt("/api/roms/42").Headers.Authorization!.Scheme);
    }

    [Fact]
    public async Task An_unlinked_user_is_told_to_link_when_sharing_is_off_and_romm_is_never_called()
    {
        _allowShared = false;
        var (controller, _, _) = Create(Alice);
        using var stream = new MemoryStream(new byte[] { 5 });

        var results = new ActionResult[]
        {
            (await controller.Game(42)).Result!,
            await controller.Rom(42, "x"),
            await controller.Bios(42, "x"),
            await controller.GetState(42),
            await controller.PostState(42, new FormFile(stream, 0, 1, "state", "game.state"), null),
        };

        Assert.All(results, r =>
        {
            var forbidden = Assert.IsType<ObjectResult>(r);
            Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
            Assert.Contains("linkRequired", System.Text.Json.JsonSerializer.Serialize(forbidden.Value), StringComparison.Ordinal);
        });
        Assert.DoesNotContain(_seen, r => r.RequestUri!.AbsolutePath.StartsWith("/api/roms", StringComparison.Ordinal));
    }

    private sealed class RouteHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> _routes;
        private readonly List<HttpRequestMessage> _seen;

        public RouteHandler(Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> routes, List<HttpRequestMessage> seen)
        {
            _routes = routes;
            _seen = seen;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _seen.Add(request);
            var path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(_routes.TryGetValue(path, out var respond)
                ? respond(request)
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("no route for " + path) });
        }
    }

    private sealed class FactoryFor : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public FactoryFor(HttpMessageHandler handler) => _handler = handler;

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }
}
