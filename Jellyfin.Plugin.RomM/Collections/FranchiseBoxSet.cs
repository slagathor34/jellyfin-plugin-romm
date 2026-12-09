using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.RomM.Collections;

/// <summary>A franchise collection the plugin made earlier, as Jellyfin has it now.</summary>
/// <param name="CollectionId">The collection's item id.</param>
/// <param name="Franchise">The franchise it stands for.</param>
/// <param name="ItemIds">Games in it.</param>
public sealed record FranchiseBoxSet(Guid CollectionId, string Franchise, IReadOnlySet<Guid> ItemIds);
