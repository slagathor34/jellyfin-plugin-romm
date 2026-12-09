using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Controllers;

/// <summary>
/// Body of <c>POST /RomM/Account/Link</c>.
/// </summary>
public sealed class LinkRequest
{
    /// <summary>Gets or sets the pair code shown by RomM.</summary>
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;
}
