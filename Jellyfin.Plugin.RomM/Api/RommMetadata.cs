using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// Merged metadata RomM keeps for a rom.
/// </summary>
public sealed class RommMetadata
{
    /// <summary>Gets or sets the genres.</summary>
    [JsonPropertyName("genres")]
    public IReadOnlyList<string>? Genres { get; set; }

    /// <summary>Gets or sets the first release date as Unix time in milliseconds.</summary>
    [JsonPropertyName("first_release_date")]
    public long? FirstReleaseDate { get; set; }

    /// <summary>Gets or sets the average rating of the matched providers, 0-100.</summary>
    [JsonPropertyName("average_rating")]
    public double? AverageRating { get; set; }

    /// <summary>Gets or sets the franchises (series) the game belongs to.</summary>
    [JsonPropertyName("franchises")]
    public IReadOnlyList<string>? Franchises { get; set; }

    /// <summary>Gets or sets the publishers.</summary>
    [JsonPropertyName("publishers")]
    public IReadOnlyList<string>? Publishers { get; set; }
}
