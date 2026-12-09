namespace Jellyfin.Plugin.RomM.Collections;

/// <summary>Collection changes.</summary>
public enum CollectionActionKind
{
    /// <summary>Make a new collection.</summary>
    Create,

    /// <summary>Put games into a collection.</summary>
    Add,

    /// <summary>Take games out of a collection.</summary>
    Remove,

    /// <summary>Delete a collection the plugin made that no longer has enough games.</summary>
    Delete,
}
