using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// A RomM user, as <c>/api/users/me</c> returns it.
/// </summary>
public sealed class RommUser
{
    /// <summary>Gets or sets the user id.</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    /// <summary>Gets or sets the user name.</summary>
    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;
}
