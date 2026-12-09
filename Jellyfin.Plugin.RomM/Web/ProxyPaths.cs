using System;
using System.Buffers;

namespace Jellyfin.Plugin.RomM.Web;

/// <summary>
/// Validation for paths the plugin forwards to RomM (trust boundary: they come from the browser).
/// </summary>
public static class ProxyPaths
{
    // Allowlist, not denylist: EmulatorJS asset names only use these characters.
    private static readonly SearchValues<char> _allowed =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-/");

    /// <summary>Validates an EmulatorJS asset path such as "cores/snes9x-wasm.data".</summary>
    /// <param name="path">The path from the request.</param>
    /// <param name="normalized">The path to forward, when valid.</param>
    /// <returns>True when the path is a safe relative asset path.</returns>
    public static bool TryNormalizeAssetPath(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrEmpty(path) || path.AsSpan().ContainsAnyExcept(_allowed))
        {
            return false;
        }

        foreach (var segment in path.Split('/'))
        {
            // Empty segments mean a leading slash or "//"; dot-leading ones cover ".", ".." and hidden files.
            if (segment.Length == 0 || segment[0] == '.')
            {
                return false;
            }
        }

        normalized = path;
        return true;
    }
}
