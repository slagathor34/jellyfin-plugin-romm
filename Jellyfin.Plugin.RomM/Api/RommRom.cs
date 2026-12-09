using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// A rom (game) in RomM.
/// </summary>
public sealed class RommRom
{
    private static readonly long MaxUnixMilliseconds = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    /// <summary>Gets or sets the RomM rom id.</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    /// <summary>Gets or sets the matched game name; empty when RomM could not identify the rom.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets the file or folder name on disk.</summary>
    [JsonPropertyName("fs_name")]
    public string FsName { get; set; } = string.Empty;

    /// <summary>Gets or sets the file name without region/revision tags.</summary>
    [JsonPropertyName("fs_name_no_tags")]
    public string? FsNameNoTags { get; set; }

    /// <summary>Gets or sets the file name without its extension.</summary>
    [JsonPropertyName("fs_name_no_ext")]
    public string? FsNameNoExt { get; set; }

    /// <summary>Gets or sets the RomM platform id.</summary>
    [JsonPropertyName("platform_id")]
    public int PlatformId { get; set; }

    /// <summary>Gets or sets the platform slug.</summary>
    [JsonPropertyName("platform_slug")]
    public string PlatformSlug { get; set; } = string.Empty;

    /// <summary>Gets or sets the platform display name.</summary>
    [JsonPropertyName("platform_display_name")]
    public string? PlatformDisplayName { get; set; }

    /// <summary>Gets or sets the game summary.</summary>
    [JsonPropertyName("summary")]
    public string? Summary { get; set; }

    /// <summary>Gets or sets the last-change timestamp RomM reports.</summary>
    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    /// <summary>Gets or sets the path of the large cover, relative to RomM's resources, with a cache-busting query.</summary>
    [JsonPropertyName("path_cover_large")]
    public string? PathCoverLarge { get; set; }

    /// <summary>Gets or sets a value indicating whether the rom is a folder holding exactly one file.</summary>
    [JsonPropertyName("has_nested_single_file")]
    public bool HasNestedSingleFile { get; set; }

    /// <summary>Gets or sets a value indicating whether the rom's files are missing on disk.</summary>
    [JsonPropertyName("missing_from_fs")]
    public bool MissingFromFs { get; set; }

    /// <summary>Gets or sets the rom's files.</summary>
    [JsonPropertyName("files")]
    public IReadOnlyList<RommRomFile>? Files { get; set; }

    /// <summary>Gets or sets the merged metadata.</summary>
    [JsonPropertyName("metadatum")]
    public RommMetadata? Metadatum { get; set; }

    /// <summary>Gets the name to show: the matched name, else the tag-free file name.</summary>
    [JsonIgnore]
    public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name : (FsNameNoTags ?? FsName);

    /// <summary>Gets the release year, when RomM knows the release date.</summary>
    [JsonIgnore]
    public int? Year => ReleaseDate?.Year;

    /// <summary>Gets the release date (UTC), or null when RomM has none or one outside what a date can hold.</summary>
    [JsonIgnore]
    public DateTime? ReleaseDate => Metadatum?.FirstReleaseDate is long ms && ms > 0 && ms <= MaxUnixMilliseconds
        ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime
        : null;
}
