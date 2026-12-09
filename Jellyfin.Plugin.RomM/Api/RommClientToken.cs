using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// A RomM client API token with its secret, as <c>/api/client-tokens/exchange</c> returns it.
/// </summary>
public sealed class RommClientToken
{
    /// <summary>Gets or sets the token id.</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    /// <summary>Gets or sets the owner's RomM user id.</summary>
    [JsonPropertyName("user_id")]
    public int UserId { get; set; }

    /// <summary>Gets or sets the secret, sent as a Bearer token.</summary>
    [JsonPropertyName("raw_token")]
    public string RawToken { get; set; } = string.Empty;
}
