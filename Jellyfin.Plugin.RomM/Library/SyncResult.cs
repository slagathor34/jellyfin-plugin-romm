namespace Jellyfin.Plugin.RomM.Library;

/// <summary>
/// Counts of what one sync changed.
/// </summary>
/// <param name="Added">Game folders created.</param>
/// <param name="Updated">Game folders rewritten because RomM changed the game.</param>
/// <param name="Removed">Game folders deleted because the game left RomM.</param>
/// <param name="Unchanged">Game folders left alone.</param>
public sealed record SyncResult(int Added, int Updated, int Removed, int Unchanged)
{
    /// <summary>Gets a value indicating whether anything on disk changed.</summary>
    public bool Changed => Added + Updated + Removed > 0;
}
