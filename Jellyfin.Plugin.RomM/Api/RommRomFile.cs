using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// One file belonging to a rom.
/// </summary>
public sealed class RommRomFile
{
    /// <summary>Gets or sets the RomM file id.</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    /// <summary>Gets or sets the file name.</summary>
    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;
}
