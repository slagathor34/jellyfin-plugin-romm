using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.RomM.Api;

namespace Jellyfin.Plugin.RomM.Emulation;

/// <summary>
/// Chooses how EmulatorJS runs a rom, mirroring RomM 5.5's own player
/// (frontend EmulatorJSPlayer / utils: EJS_CORES lookup, threaded cores, game URL).
/// </summary>
public static class EmulatorSelector
{
    // RomM 5.5.2 utils: cores that need EJS_threads (SharedArrayBuffer).
    private static readonly HashSet<string> _threadedCores = new(StringComparer.Ordinal) { "dosbox_pure", "ppsspp", "azahar" };

    /// <summary>The preferred EmulatorJS core for a platform, from RomM's EJS_CORES.</summary>
    /// <param name="platformSlug">RomM platform slug.</param>
    /// <param name="cores">EJS_CORES from RomM's heartbeat.</param>
    /// <returns>The core name, or null when the platform cannot run in the browser.</returns>
    public static string? SelectCore(string platformSlug, IReadOnlyDictionary<string, IReadOnlyList<string>> cores)
    {
        ArgumentNullException.ThrowIfNull(cores);
        if (string.IsNullOrEmpty(platformSlug))
        {
            return null;
        }

        // RomM looks the slug up lower-cased.
        return cores.TryGetValue(platformSlug.ToLowerInvariant(), out var list) && list.Count > 0 ? list[0] : null;
    }

    /// <summary>Whether a core needs threads (SharedArrayBuffer, so COOP/COEP headers).</summary>
    /// <param name="core">The core name.</param>
    /// <returns>True for threaded cores.</returns>
    public static bool RequiresThreads(string core) => _threadedCores.Contains(core);

    /// <summary>The file name to request from RomM's content endpoint, as RomM's player does.</summary>
    /// <param name="rom">The rom.</param>
    /// <returns>The file name.</returns>
    public static string GameFileName(RommRom rom)
    {
        ArgumentNullException.ThrowIfNull(rom);

        // RomM frontend: a folder holding exactly one file is played through that inner file;
        // anything else is requested by the rom's own name (RomM zips multi-file roms).
        return rom.HasNestedSingleFile && rom.Files is { Count: 1 } files ? files[0].FileName : rom.FsName;
    }

    /// <summary>The BIOS to hand EmulatorJS: a verified file first, then the lowest id.</summary>
    /// <param name="firmware">The platform's firmware.</param>
    /// <returns>The firmware, or null when the platform has none.</returns>
    public static RommFirmware? SelectBios(IReadOnlyList<RommFirmware> firmware)
    {
        ArgumentNullException.ThrowIfNull(firmware);
        return firmware.OrderByDescending(f => f.IsVerified).ThenBy(f => f.Id).FirstOrDefault();
    }

    /// <summary>Whether a rom can be played in the browser.</summary>
    /// <param name="rom">The rom.</param>
    /// <param name="cores">EJS_CORES from RomM's heartbeat.</param>
    /// <returns>True when a core exists and the files are on disk.</returns>
    public static bool IsPlayable(RommRom rom, IReadOnlyDictionary<string, IReadOnlyList<string>> cores)
    {
        ArgumentNullException.ThrowIfNull(rom);
        return !rom.MissingFromFs && SelectCore(rom.PlatformSlug, cores) is not null;
    }
}
