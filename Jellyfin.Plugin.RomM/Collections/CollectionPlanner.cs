using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.RomM.Collections;

/// <summary>
/// Works out how to bring Jellyfin's franchise collections in line with the games' franchises.
/// Only collections the plugin made are ever changed.
/// </summary>
public static class CollectionPlanner
{
    /// <summary>The smallest franchise that gets a collection (Jellyfin's own rule for movie collections).</summary>
    public const int MinimumGames = 2;

    /// <summary>Plans the changes.</summary>
    /// <param name="wanted">Franchise to the Jellyfin ids of its games.</param>
    /// <param name="existing">The plugin's collections now.</param>
    /// <returns>Actions, in a stable order (by franchise name).</returns>
    public static IReadOnlyList<CollectionAction> Plan(IReadOnlyDictionary<string, IReadOnlySet<Guid>> wanted, IReadOnlyList<FranchiseBoxSet> existing)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(existing);
        var current = existing.ToDictionary(e => e.Franchise, StringComparer.OrdinalIgnoreCase);
        var target = wanted.Where(w => w.Value.Count >= MinimumGames).ToDictionary(w => w.Key, w => w.Value, StringComparer.OrdinalIgnoreCase);
        var actions = new List<CollectionAction>();

        foreach (var (franchise, games) in target)
        {
            if (!current.TryGetValue(franchise, out var box))
            {
                actions.Add(new CollectionAction(CollectionActionKind.Create, franchise, null, Sorted(games)));
                continue;
            }

            var toAdd = games.Except(box.ItemIds).ToList();
            if (toAdd.Count > 0)
            {
                actions.Add(new CollectionAction(CollectionActionKind.Add, box.Franchise, box.CollectionId, Sorted(toAdd)));
            }

            var toRemove = box.ItemIds.Except(games).ToList();
            if (toRemove.Count > 0)
            {
                actions.Add(new CollectionAction(CollectionActionKind.Remove, box.Franchise, box.CollectionId, Sorted(toRemove)));
            }
        }

        foreach (var box in existing.Where(e => !target.ContainsKey(e.Franchise)))
        {
            actions.Add(new CollectionAction(CollectionActionKind.Delete, box.Franchise, box.CollectionId, Array.Empty<Guid>()));
        }

        return actions.OrderBy(a => a.Franchise, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Kind).ToList();
    }

    private static Guid[] Sorted(IEnumerable<Guid> ids) => ids.OrderBy(g => g).ToArray();
}
