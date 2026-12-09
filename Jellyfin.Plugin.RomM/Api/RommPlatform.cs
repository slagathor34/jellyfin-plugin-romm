using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// A RomM platform (console).
/// </summary>
public sealed class RommPlatform
{
    /// <summary>Gets or sets the RomM platform id.</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    /// <summary>Gets or sets the platform slug, for example "snes".</summary>
    [JsonPropertyName("slug")]
    public string Slug { get; set; } = string.Empty;

    /// <summary>Gets or sets the display name, for example "Super Nintendo Entertainment System".</summary>
    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the number of roms on the platform.</summary>
    [JsonPropertyName("rom_count")]
    public int RomCount { get; set; }
}
