using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Web;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class HtmlInjectorTests
{
    private const string Tag = HtmlInjector.ScriptTag;

    [Fact]
    public void Inject_places_the_tag_right_before_the_closing_body()
    {
        var result = HtmlInjector.Inject("<html><body><div id=\"reactRoot\"></div></body></html>", Tag);

        Assert.Equal($"<html><body><div id=\"reactRoot\"></div>{Tag}</body></html>", result);
    }

    [Fact]
    public void Inject_is_idempotent()
    {
        var once = HtmlInjector.Inject("<html><body></body></html>", Tag);
        var twice = HtmlInjector.Inject(once, Tag);

        Assert.Equal(once, twice);
    }

    [Fact]
    public void Inject_handles_uppercase_body_and_uses_the_last_closing_tag()
    {
        var result = HtmlInjector.Inject("<BODY><script>var s='</body>';</script></BODY>", Tag);

        Assert.Equal($"<BODY><script>var s='</body>';</script>{Tag}</BODY>", result);
    }

    [Fact]
    public void Inject_appends_when_the_page_has_no_closing_body()
    {
        Assert.Equal("<div></div>" + Tag, HtmlInjector.Inject("<div></div>", Tag));
    }

    [Theory]
    [InlineData("/web/")]
    [InlineData("/web")]
    [InlineData("/web/index.html")]
    [InlineData("/WEB/INDEX.HTML")]
    [InlineData("/jellyfin/web/index.html")]
    public void IsIndexPath_matches_jellyfin_web_index(string path)
    {
        Assert.True(HtmlInjector.IsIndexPath(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/web/main.jellyfin.bundle.js")]
    [InlineData("/Users/Me")]
    [InlineData("/webhooks/index.html")]
    [InlineData("/web/index.html.map")]
    public void IsIndexPath_ignores_everything_else(string? path)
    {
        Assert.False(HtmlInjector.IsIndexPath(path));
    }
}

public class IndexHtmlInjectionMiddlewareTests
{
    private const string Page = "<html><head></head><body><div id=\"reactRoot\"></div></body></html>";

    private static async Task<(HttpContext Context, string Body)> RunAsync(string path, RequestDelegate next, Action<HttpRequest>? arrange = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Headers.AcceptEncoding = "gzip, br";
        context.Request.Headers.IfNoneMatch = "\"abc\"";
        arrange?.Invoke(context.Request);
        var output = new MemoryStream();
        context.Response.Body = output;

        await new IndexHtmlInjectionMiddleware(next).InvokeAsync(context);

        return (context, Encoding.UTF8.GetString(output.ToArray()));
    }

    private static RequestDelegate Serve(string body, string contentType, int status = 200) => async ctx =>
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = contentType;
        var bytes = Encoding.UTF8.GetBytes(body);
        ctx.Response.ContentLength = bytes.Length;
        await ctx.Response.Body.WriteAsync(bytes);
    };

    [Fact]
    public async Task Index_page_gets_the_client_script_and_a_correct_length()
    {
        var (context, body) = await RunAsync("/web/index.html", Serve(Page, "text/html; charset=utf-8"));

        Assert.Contains(HtmlInjector.ScriptTag + "</body>", body, StringComparison.Ordinal);
        Assert.Equal(Encoding.UTF8.GetByteCount(body), context.Response.ContentLength);
    }

    [Fact]
    public async Task Index_request_is_asked_uncompressed_and_unconditional_so_the_body_can_be_edited()
    {
        HttpRequest? seen = null;
        await RunAsync("/web/", async ctx =>
        {
            seen = ctx.Request;
            await Serve(Page, "text/html")(ctx);
        });

        Assert.False(seen!.Headers.ContainsKey("Accept-Encoding"));
        Assert.False(seen.Headers.ContainsKey("If-None-Match"));
    }

    [Fact]
    public async Task Other_paths_stream_through_untouched_with_headers_intact()
    {
        HttpRequest? seen = null;
        var (_, body) = await RunAsync("/web/main.js", async ctx =>
        {
            seen = ctx.Request;
            await Serve("console.log('</body>')", "application/javascript")(ctx);
        });

        Assert.Equal("console.log('</body>')", body);
        Assert.Equal("gzip, br", seen!.Headers.AcceptEncoding.ToString());
    }

    [Fact]
    public async Task Non_html_index_response_is_passed_through_unchanged()
    {
        var (_, body) = await RunAsync("/web/index.html", Serve("{\"error\":1}</body>", "application/json", 500));

        Assert.Equal("{\"error\":1}</body>", body);
    }
}

public class ProxyPathsTests
{
    [Theory]
    [InlineData("loader.js", "loader.js")]
    [InlineData("cores/snes9x-wasm.data", "cores/snes9x-wasm.data")]
    [InlineData("localization/en-US.json", "localization/en-US.json")]
    [InlineData("compression/extract7z.js", "compression/extract7z.js")]
    public void TryNormalizeAssetPath_accepts_emulatorjs_asset_paths(string input, string expected)
    {
        Assert.True(ProxyPaths.TryNormalizeAssetPath(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("../secret")]
    [InlineData("cores/../../api/users")]
    [InlineData("/etc/passwd")]
    [InlineData("cores\\snes9x.data")]
    [InlineData("cores//snes9x.data")]
    [InlineData("cores/%2e%2e/x")]
    [InlineData("cores/snes9x.data?x=1")]
    [InlineData("http://evil.example/x.js")]
    [InlineData(".hidden")]
    public void TryNormalizeAssetPath_rejects_anything_that_could_escape_the_asset_folder(string? input)
    {
        Assert.False(ProxyPaths.TryNormalizeAssetPath(input, out var normalized));
        Assert.Equal(string.Empty, normalized);
    }
}
