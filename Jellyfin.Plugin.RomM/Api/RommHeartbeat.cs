using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// RomM's <c>/api/heartbeat</c> (public, no auth).
/// </summary>
public sealed class RommHeartbeat
{
    /// <summary>Gets or sets the emulation settings.</summary>
    [JsonPropertyName("EMULATION")]
    public RommEmulationConfig Emulation { get; set; } = new();
}
