using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Library;

namespace Jellyfin.Plugin.RomM.Emulation;

/// <summary>
/// What the player page needs to start a game. Contains no RomM URLs or credentials:
/// the page fetches everything through the plugin.
/// </summary>
/// <param name="Name">Game name shown by EmulatorJS.</param>
/// <param name="Core">EmulatorJS core.</param>
/// <param name="Threads">Whether the core wants threads.</param>
/// <param name="FileName">ROM file name (gives EmulatorJS the extension).</param>
/// <param name="BiosFileName">BIOS file name, when the platform has one.</param>
public sealed record GameLaunchInfo(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("core")] string Core,
    [property: JsonPropertyName("threads")] bool Threads,
    [property: JsonPropertyName("fileName")] string FileName,
    [property: JsonPropertyName("biosFileName")] string? BiosFileName)
{
    /// <summary>Builds the launch info for a rom.</summary>
    /// <param name="rom">The rom.</param>
    /// <param name="cores">EJS_CORES from RomM's heartbeat.</param>
    /// <param name="firmware">The platform's firmware.</param>
    /// <returns>The launch info, or null when the rom cannot run in the browser.</returns>
    public static GameLaunchInfo? For(RommRom rom, IReadOnlyDictionary<string, IReadOnlyList<string>> cores, IReadOnlyList<RommFirmware> firmware)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (!EmulatorSelector.IsPlayable(rom, cores) || EmulatorSelector.SelectCore(rom.PlatformSlug, cores) is not string core)
        {
            return null;
        }

        return new GameLaunchInfo(
            rom.DisplayName,
            core,
            EmulatorSelector.RequiresThreads(core),
            EmulatorSelector.GameFileName(rom),
            EmulatorSelector.SelectBios(firmware)?.FileName);
    }

    /// <summary>The file name a save state is stored under in RomM.</summary>
    /// <param name="rom">The rom.</param>
    /// <param name="savedAt">When it was saved.</param>
    /// <returns>For example "Super Metroid (USA, Europe) [jellyfin 20261208-091500].state".</returns>
    public static string StateFileName(RommRom rom, DateTimeOffset savedAt)
    {
        ArgumentNullException.ThrowIfNull(rom);
        var name = LibraryLayout.SafeSegment(rom.FsNameNoExt ?? rom.DisplayName);
        var stamp = savedAt.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return name + " [jellyfin " + stamp + "].state";
    }
}
