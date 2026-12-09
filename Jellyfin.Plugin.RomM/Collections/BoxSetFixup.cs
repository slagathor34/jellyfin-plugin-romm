using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.RomM.Collections;

/// <summary>
/// What has to change on one of the plugin's franchise collections so it stays a game collection: locked
/// (Jellyfin's online metadata, which matched names on TMDb and pulled in movie posters, never touches it),
/// only the plugin's provider id, the <see cref="Tag"/> the web client filters on, and a game's cover as poster.
/// </summary>
/// <param name="Lock">Set the collection locked.</param>
/// <param name="Tags">The tags to store, or null when they are right.</param>
/// <param name="ProviderIds">The provider ids to store, or null when they are right.</param>
/// <param name="PosterPath">The poster to use, or null when it is right (or no game has a cover).</param>
public sealed record BoxSetFixup(bool Lock, IReadOnlyList<string>? Tags, IReadOnlyDictionary<string, string>? ProviderIds, string? PosterPath)
{
    /// <summary>Tag on every plugin collection; the web client shows only these in the Games library and hides them elsewhere.</summary>
    public const string Tag = "RomM Games";

    /// <summary>Gets a value indicating whether anything needs changing.</summary>
    public bool Needed => Lock || Tags is not null || ProviderIds is not null || PosterPath is not null;

    /// <summary>Works out the changes for one collection.</summary>
    /// <param name="isLocked">Whether it is locked now.</param>
    /// <param name="tags">Its tags now.</param>
    /// <param name="providerIds">Its provider ids now.</param>
    /// <param name="franchise">The franchise it stands for.</param>
    /// <param name="currentPoster">Its primary image path now, if any.</param>
    /// <param name="gamePosters">Cover paths of its games, best first.</param>
    /// <returns>The changes.</returns>
    public static BoxSetFixup For(
        bool isLocked,
        IReadOnlyList<string> tags,
        IReadOnlyDictionary<string, string> providerIds,
        string franchise,
        string? currentPoster,
        IReadOnlyList<string> gamePosters)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(providerIds);
        ArgumentNullException.ThrowIfNull(gamePosters);

        var hasTag = tags.Contains(Tag, StringComparer.Ordinal);
        var onlyOurId = providerIds.Count == 1
            && providerIds.TryGetValue(FranchiseCollectionsPostScanTask.ProviderKey, out var value)
            && string.Equals(value, franchise, StringComparison.Ordinal);
        var coverIsAGame = currentPoster is not null && gamePosters.Contains(currentPoster, StringComparer.Ordinal);

        return new BoxSetFixup(
            Lock: !isLocked,
            Tags: hasTag ? null : tags.Append(Tag).ToArray(),
            ProviderIds: onlyOurId ? null : new Dictionary<string, string> { [FranchiseCollectionsPostScanTask.ProviderKey] = franchise },
            PosterPath: coverIsAGame || gamePosters.Count == 0 ? null : gamePosters[0]);
    }
}
