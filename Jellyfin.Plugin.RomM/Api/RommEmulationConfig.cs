using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.RomM.Api;

/// <summary>
/// The emulation part of RomM's <c>/api/heartbeat</c>.
/// </summary>
public sealed class RommEmulationConfig
{
    /// <summary>Gets or sets a value indicating whether RomM has EmulatorJS turned off.</summary>
    [JsonPropertyName("DISABLE_EMULATOR_JS")]
    public bool DisableEmulatorJs { get; set; }

    /// <summary>Gets or sets the EmulatorJS cores per platform slug, preferred core first.</summary>
    [JsonPropertyName("EJS_CORES")]
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Cores { get; set; } = new Dictionary<string, IReadOnlyList<string>>();
}
