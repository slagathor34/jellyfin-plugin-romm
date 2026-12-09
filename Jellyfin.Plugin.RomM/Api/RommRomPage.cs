using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// One page of <c>GET /api/roms</c>.
/// </summary>
public sealed class RommRomPage
{
    /// <summary>Gets or sets the roms on this page.</summary>
    [JsonPropertyName("items")]
    public IReadOnlyList<RommRom> Items { get; set; } = Array.Empty<RommRom>();

    /// <summary>Gets or sets the total number of roms, when requested.</summary>
    [JsonPropertyName("total")]
    public int? Total { get; set; }
}
