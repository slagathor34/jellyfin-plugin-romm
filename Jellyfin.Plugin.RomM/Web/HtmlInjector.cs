using System;

namespace Jellyfin.Plugin.RomM.Web;

/// <summary>
/// Adds the plugin's client script to Jellyfin Web's index.html.
/// </summary>
public static class HtmlInjector
{
    /// <summary>The script tag added to index.html (relative, so Jellyfin's base URL keeps working).</summary>
    public const string ScriptTag = "<script defer src=\"../RomM/client.js\"></script>";

    private const string BodyClose = "</body>";

    /// <summary>Inserts <paramref name="tag"/> before the closing body tag, once.</summary>
    /// <param name="html">The page.</param>
    /// <param name="tag">The tag to insert.</param>
    /// <returns>The page with the tag.</returns>
    public static string Inject(string html, string tag)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentException.ThrowIfNullOrEmpty(tag);
        if (html.Contains(tag, StringComparison.Ordinal))
        {
            return html;
        }

        // The last closing tag is the real one; an earlier "</body>" can sit inside a script string.
        var at = html.LastIndexOf(BodyClose, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? html + tag : string.Concat(html.AsSpan(0, at), tag, html.AsSpan(at));
    }

    /// <summary>Whether a request path is Jellyfin Web's index page.</summary>
    /// <param name="path">Request path (without query).</param>
    /// <returns>True for /web/, /web/index.html (any base URL in front).</returns>
    public static bool IsIndexPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.EndsWith("/web", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase);
    }
}
