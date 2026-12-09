using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.RomM.Collections;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class CollectionPlannerTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = Guid.Parse("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid Box = Guid.Parse("00000000-0000-0000-0000-0000000000ff");

    private static Dictionary<string, IReadOnlySet<Guid>> Wanted(params (string Franchise, Guid[] Games)[] entries)
        => entries.ToDictionary(e => e.Franchise, e => (IReadOnlySet<Guid>)e.Games.ToHashSet());

    [Fact]
    public void Creates_a_collection_for_a_new_franchise_with_enough_games()
    {
        var actions = CollectionPlanner.Plan(Wanted(("Metroid", new[] { A, B })), Array.Empty<FranchiseBoxSet>());

        var create = Assert.Single(actions);
        Assert.Equal(CollectionActionKind.Create, create.Kind);
        Assert.Equal("Metroid", create.Franchise);
        Assert.Null(create.CollectionId);
        Assert.Equal(new[] { A, B }, create.ItemIds.OrderBy(g => g).ToArray());
    }

    [Fact]
    public void Skips_a_franchise_with_a_single_game()
    {
        Assert.Empty(CollectionPlanner.Plan(Wanted(("Solo", new[] { A })), Array.Empty<FranchiseBoxSet>()));
    }

    [Fact]
    public void Adds_and_removes_only_the_difference_for_an_existing_collection()
    {
        var existing = new[] { new FranchiseBoxSet(Box, "Mario", new HashSet<Guid> { A, B }) };

        var actions = CollectionPlanner.Plan(Wanted(("Mario", new[] { B, C })), existing);

        Assert.Equal(2, actions.Count);
        var add = actions.Single(a => a.Kind == CollectionActionKind.Add);
        var remove = actions.Single(a => a.Kind == CollectionActionKind.Remove);
        // Compared field by field: a tuple holding an array compares the arrays by reference.
        Assert.Equal(Box, add.CollectionId);
        Assert.Equal(new[] { C }, add.ItemIds);
        Assert.Equal(Box, remove.CollectionId);
        Assert.Equal(new[] { A }, remove.ItemIds);
    }

    [Fact]
    public void Leaves_an_up_to_date_collection_alone()
    {
        var existing = new[] { new FranchiseBoxSet(Box, "Mario", new HashSet<Guid> { A, B }) };

        Assert.Empty(CollectionPlanner.Plan(Wanted(("Mario", new[] { A, B })), existing));
    }

    [Fact]
    public void Deletes_a_plugin_collection_whose_franchise_dropped_below_two_games_or_vanished()
    {
        var existing = new[]
        {
            new FranchiseBoxSet(Box, "Shrinking", new HashSet<Guid> { A, B }),
            new FranchiseBoxSet(Guid.Parse("00000000-0000-0000-0000-0000000000ee"), "Gone", new HashSet<Guid> { C }),
        };

        var actions = CollectionPlanner.Plan(Wanted(("Shrinking", new[] { A })), existing);

        Assert.Equal(new[] { "Gone", "Shrinking" }, actions.Select(a => a.Franchise).ToArray());
        Assert.All(actions, a => Assert.Equal(CollectionActionKind.Delete, a.Kind));
    }

    [Fact]
    public void Matches_franchise_names_case_insensitively()
    {
        var existing = new[] { new FranchiseBoxSet(Box, "Mega Man", new HashSet<Guid> { A, B }) };

        Assert.Empty(CollectionPlanner.Plan(Wanted(("mega man", new[] { A, B })), existing));
    }

    [Fact]
    public void Orders_actions_by_franchise_name()
    {
        var actions = CollectionPlanner.Plan(Wanted(("Zelda", new[] { A, B }), ("Castlevania", new[] { B, C })), Array.Empty<FranchiseBoxSet>());

        Assert.Equal(new[] { "Castlevania", "Zelda" }, actions.Select(a => a.Franchise).ToArray());
    }
}
