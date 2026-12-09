using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Emulation;

namespace Jellyfin.Plugin.RomM.Library;

/// <summary>
/// Decides which RomM roms go into the Games library.
/// </summary>
public static class RomFilter
{
    /// <summary>Parses the comma separated excluded-platform setting.</summary>
    /// <param name="setting">For example "ps2, Switch".</param>
    /// <returns>Lower-case platform slugs.</returns>
    public static IReadOnlySet<string> ParseExcluded(string? setting)
    {
        return (setting ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The roms to publish.</summary>
    /// <param name="roms">All roms from RomM.</param>
    /// <param name="excluded">Platform slugs to leave out.</param>
    /// <param name="onlyPlayable">Whether to keep only browser-playable roms.</param>
    /// <param name="cores">EJS_CORES from RomM's heartbeat.</param>
    /// <returns>The roms to sync.</returns>
    public static IReadOnlyList<RommRom> Select(
        IReadOnlyList<RommRom> roms,
        IReadOnlySet<string> excluded,
        bool onlyPlayable,
        IReadOnlyDictionary<string, IReadOnlyList<string>> cores)
    {
        ArgumentNullException.ThrowIfNull(roms);
        ArgumentNullException.ThrowIfNull(excluded);
        return roms
            .Where(r => !r.MissingFromFs)
            .Where(r => !excluded.Contains(r.PlatformSlug.ToLowerInvariant()))
            .Where(r => !onlyPlayable || EmulatorSelector.IsPlayable(r, cores))
            .ToList();
    }
}
