using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Accounts;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Configuration;
using Jellyfin.Plugin.RomM.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

/// <summary>Linking a Jellyfin user to their RomM account with a pair code, against a fake RomM.</summary>
public sealed class RommAccountControllerTests : IDisposable
{
    private static readonly Guid Alice = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Kid = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "romm-link-" + Guid.NewGuid().ToString("N"));
    private readonly RommAccountStore _store;
    private readonly List<HttpRequestMessage> _seen = new();
    private Func<HttpRequestMessage, HttpResponseMessage> _romm = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

    public RommAccountControllerTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new RommAccountStore(Path.Combine(_dir, "accounts.json"), NullLogger<RommAccountStore>.Instance);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private RommAccountController Create(Guid? signedIn)
    {
        var config = new PluginConfiguration { RommUrl = "http://romm.test:8097", RommUsername = "jellyfin", RommPassword = "pw" };
        var client = new RommClient(new Factory(req => { _seen.Add(req); return _romm(req); }), NullLogger<RommClient>.Instance, () => config);
        var http = new DefaultHttpContext();
        if (signedIn is Guid id)
        {
            http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("Jellyfin-UserId", id.ToString()) }, "test"));
        }

        return new RommAccountController(client, _store, NullLogger<RommAccountController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }

    private void RommAcceptsCode(string username = "alice") => _romm = req => req.RequestUri!.AbsolutePath switch
    {
        "/api/client-tokens/exchange" => Json("{\"id\": 41, \"user_id\": 3, \"raw_token\": \"rmm_alice\"}"),
        "/api/users/me" => Json("{\"id\": 3, \"username\": \"" + username + "\"}"),
        _ => new HttpResponseMessage(HttpStatusCode.NotFound),
    };

    [Fact]
    public async Task Linking_with_a_valid_code_stores_the_persons_account()
    {
        RommAcceptsCode();

        var result = await Create(Alice).Link(new LinkRequest { Code = "ABCD-1234" });

        Assert.Contains("alice", JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value), StringComparison.Ordinal);
        Assert.Equal(new RommAccount(3, "alice", 41, "rmm_alice", _store.Get(Alice)!.LinkedAt), _store.Get(Alice));
        Assert.Equal("Bearer rmm_alice", _seen.Single(r => r.RequestUri!.AbsolutePath == "/api/users/me").Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task A_rejected_code_is_a_bad_request_and_links_nothing()
    {
        _romm = _ => Json("{\"detail\":\"Invalid or expired code\"}", HttpStatusCode.BadRequest);

        var result = await Create(Alice).Link(new LinkRequest { Code = "WRONG" });

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Null(_store.Get(Alice));
    }

    [Fact]
    public async Task An_empty_code_is_a_bad_request_without_calling_romm()
    {
        var result = await Create(Alice).Link(new LinkRequest { Code = "  " });

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(_seen);
    }

    [Fact]
    public async Task Requests_without_a_jellyfin_user_are_refused()
    {
        RommAcceptsCode();

        Assert.IsType<UnauthorizedResult>(await Create(null).Link(new LinkRequest { Code = "ABCD" }));
        Assert.IsType<UnauthorizedResult>(Create(null).Account());
    }

    [Fact]
    public void Account_reports_the_link_but_never_the_token()
    {
        _store.Set(Alice, new RommAccount(3, "alice", 41, "rmm_alice", DateTimeOffset.UnixEpoch));

        var linked = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(Create(Alice).Account()).Value);
        var unlinked = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(Create(Kid).Account()).Value);

        Assert.Contains("\"linked\":true", linked, StringComparison.Ordinal);
        Assert.Contains("\"rommUsername\":\"alice\"", linked, StringComparison.Ordinal);
        Assert.DoesNotContain("rmm_", linked, StringComparison.Ordinal);
        Assert.Contains("\"linked\":false", unlinked, StringComparison.Ordinal);
        Assert.Contains("\"allowShared\":", unlinked, StringComparison.Ordinal);
        Assert.Contains("\"rommTokensUrl\":", unlinked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unlink_forgets_the_account_and_asks_romm_to_delete_the_token()
    {
        _store.Set(Alice, new RommAccount(3, "alice", 41, "rmm_alice", DateTimeOffset.UnixEpoch));
        _romm = _ => Json("{}");

        Assert.IsType<NoContentResult>(await Create(Alice).Unlink());

        Assert.Null(_store.Get(Alice));
        var delete = _seen.Single();
        Assert.Equal((HttpMethod.Delete, "/api/client-tokens/41", "Bearer rmm_alice"), (delete.Method, delete.RequestUri!.AbsolutePath, delete.Headers.Authorization!.ToString()));
    }

    [Fact]
    public async Task Unlink_succeeds_even_when_romm_refuses_to_delete_the_token()
    {
        _store.Set(Alice, new RommAccount(3, "alice", 41, "rmm_alice", DateTimeOffset.UnixEpoch));
        _romm = _ => Json("{}", HttpStatusCode.Forbidden);

        Assert.IsType<NoContentResult>(await Create(Alice).Unlink());
        Assert.Null(_store.Get(Alice));
    }

    [Fact]
    public async Task Unlink_succeeds_even_when_romm_cannot_be_reached()
    {
        _store.Set(Alice, new RommAccount(3, "alice", 41, "rmm_alice", DateTimeOffset.UnixEpoch));
        _romm = _ => throw new HttpRequestException("connection refused");

        Assert.IsType<NoContentResult>(await Create(Alice).Unlink());
        Assert.Null(_store.Get(Alice));
    }

    [Fact]
    public void The_admin_list_shows_who_is_linked_without_tokens()
    {
        _store.Set(Alice, new RommAccount(3, "alice", 41, "rmm_alice", DateTimeOffset.UnixEpoch));
        _store.Set(Kid, new RommAccount(5, "kid", 42, "rmm_kid", DateTimeOffset.UnixEpoch));

        var json = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(Create(Alice).Accounts()).Value);

        Assert.Contains("alice", json, StringComparison.Ordinal);
        Assert.Contains("kid", json, StringComparison.Ordinal);
        Assert.Contains(Kid.ToString("N"), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rmm_", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_admin_can_unlink_another_user()
    {
        _store.Set(Kid, new RommAccount(5, "kid", 42, "rmm_kid", DateTimeOffset.UnixEpoch));
        _romm = _ => Json("{}");

        Assert.IsType<NoContentResult>(await Create(Alice).UnlinkUser(Kid));
        Assert.Null(_store.Get(Kid));
        Assert.IsType<NotFoundResult>(await Create(Alice).UnlinkUser(Kid));
    }

    private sealed class Factory : IHttpClientFactory
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public Factory(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        public HttpClient CreateClient(string name) => new(new Handler(_respond), disposeHandler: true);

        private sealed class Handler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

            public Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(_respond(request));
        }
    }
}
