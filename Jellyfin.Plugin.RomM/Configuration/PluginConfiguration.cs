using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.RomM.Configuration;

/// <summary>
/// Plugin settings, stored by Jellyfin in the plugin's XML file (admin-only).
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets RomM's URL as seen from the Jellyfin server, for example http://romm:8080. Empty until set.</summary>
    public string RommUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets RomM's address as people open it in a browser; Play links to its token page. Optional.</summary>
    public string RommPublicUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the one shared RomM account everybody plays as (saves and states are shared).</summary>
    public string RommUsername { get; set; } = "jellyfin";

    /// <summary>Gets or sets that account's password. Stored only in this admin-only settings file.</summary>
    public string RommPassword { get; set; } = string.Empty;

    /// <summary>Gets or sets the folder (inside the Jellyfin container) the Games library is generated in.</summary>
    public string LibraryPath { get; set; } = "/config/romm-library";

    /// <summary>Gets or sets the name of the Jellyfin library created for the games.</summary>
    public string LibraryName { get; set; } = "Games";

    /// <summary>Gets or sets Jellyfin's own URL as seen from the server, written into the .strm files.</summary>
    public string JellyfinInternalUrl { get; set; } = "http://127.0.0.1:8096";

    /// <summary>Gets or sets comma separated RomM platform slugs to leave out, for example "ps2,switch".</summary>
    public string ExcludedPlatforms { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether users without a linked RomM account play as the shared account.</summary>
    public bool AllowSharedAccount { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether only games EmulatorJS can run are synced.</summary>
    public bool OnlyPlayable { get; set; } = true;
}
