using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.RomM.Collections;

/// <summary>What to do with one franchise collection.</summary>
/// <param name="Kind">Create, Add, Remove or Delete.</param>
/// <param name="Franchise">The franchise (collection name).</param>
/// <param name="CollectionId">The existing collection, for everything but Create.</param>
/// <param name="ItemIds">Games to add or remove, or the games of a new collection.</param>
public sealed record CollectionAction(CollectionActionKind Kind, string Franchise, Guid? CollectionId, IReadOnlyList<Guid> ItemIds);
