using System;
using System.Collections.Generic;
using Jellyfin.Plugin.RomM.Api;

namespace Jellyfin.Plugin.RomM.Tests;

/// <summary>Builders for RomM roms shaped like RomM 5.5's API output.</summary>
internal static class TestRoms
{
    /// <summary>19 March 1994 (Super Metroid, NA) as RomM's millisecond timestamp.</summary>
    public const long SuperMetroidRelease = 764035200000;

    public static RommRom SuperMetroid(int id = 42, string updatedAt = "2026-12-01T10:00:00Z") => new()
    {
        Id = id,
        Name = "Super Metroid",
        FsName = "Super Metroid (USA, Europe).sfc",
        FsNameNoTags = "Super Metroid",
        FsNameNoExt = "Super Metroid (USA, Europe)",
        PlatformId = 3,
        PlatformSlug = "snes",
        PlatformDisplayName = "Super Nintendo Entertainment System",
        Summary = "Samus returns to planet Zebes.",
        UpdatedAt = updatedAt,
        PathCoverLarge = "roms/3/42/cover/big.png?ts=1733000000",
        Files = new List<RommRomFile> { new() { Id = 900, FileName = "Super Metroid (USA, Europe).sfc" } },
        Metadatum = new RommMetadata
        {
            Genres = new[] { "Platform", "Adventure" },
            FirstReleaseDate = SuperMetroidRelease,
            Publishers = new[] { "Nintendo" },
            AverageRating = 87.46,
            Franchises = new[] { "Metroid" },
        },
    };

    public static RommRom Unidentified(int id, string platformSlug = "nes", string platformName = "Nintendo Entertainment System") => new()
    {
        Id = id,
        Name = null,
        FsName = $"Homebrew {id} (World).nes",
        FsNameNoTags = $"Homebrew {id}",
        FsNameNoExt = $"Homebrew {id} (World)",
        PlatformId = 1,
        PlatformSlug = platformSlug,
        PlatformDisplayName = platformName,
        UpdatedAt = "2026-11-01T00:00:00Z",
        Files = Array.Empty<RommRomFile>(),
    };

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Cores() => new Dictionary<string, IReadOnlyList<string>>
    {
        // Values copied from RomM 5.5.2's /api/heartbeat EMULATION.EJS_CORES on games.home (2026-12-08).
        ["nes"] = new[] { "fceumm", "nestopia" },
        ["snes"] = new[] { "snes9x" },
        ["psp"] = new[] { "ppsspp" },
        ["broken"] = Array.Empty<string>(),
    };
}
