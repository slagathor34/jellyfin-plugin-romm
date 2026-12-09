using System;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// An emulator save state stored in RomM.
/// </summary>
public sealed class RommState
{
    /// <summary>Gets or sets the state id.</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    /// <summary>Gets or sets the rom id the state belongs to.</summary>
    [JsonPropertyName("rom_id")]
    public int RomId { get; set; }

    /// <summary>Gets or sets the state file name.</summary>
    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    /// <summary>Gets or sets when the state was last written.</summary>
    [JsonPropertyName("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}
