using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// A BIOS / firmware file RomM holds for a platform.
/// </summary>
public sealed class RommFirmware
{
    /// <summary>Gets or sets the firmware id.</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    /// <summary>Gets or sets the file name.</summary>
    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether RomM verified the file's hash.</summary>
    [JsonPropertyName("is_verified")]
    public bool IsVerified { get; set; }
}
