using System;
using System.Collections.Generic;
using Jellyfin.Plugin.RomM.Collections;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class BoxSetFixupTests
{
    private const string Key = FranchiseCollectionsPostScanTask.ProviderKey;
    private static readonly string[] Posters = { "/config/romm-library/SNES/Super Metroid [romm-42]/poster.png", "/config/romm-library/GBA/Metroid Fusion [romm-7]/poster.jpg" };

    private static Dictionary<string, string> Ids(params (string Key, string Value)[] ids)
    {
        var d = new Dictionary<string, string>();
        foreach (var (k, v) in ids)
        {
            d[k] = v;
        }

        return d;
    }

    [Fact]
    public void A_correct_collection_needs_nothing()
    {
        var fix = BoxSetFixup.For(true, new[] { BoxSetFixup.Tag }, Ids((Key, "Metroid")), "Metroid", Posters[0], Posters);

        Assert.False(fix.Needed);
    }

    [Fact]
    public void A_fresh_collection_is_locked_tagged_and_gets_the_first_game_cover()
    {
        var fix = BoxSetFixup.For(false, Array.Empty<string>(), Ids((Key, "Metroid")), "Metroid", null, Posters);

        Assert.True(fix.Lock);
        Assert.Equal(new[] { BoxSetFixup.Tag }, fix.Tags);
        Assert.Null(fix.ProviderIds);
        Assert.Equal(Posters[0], fix.PosterPath);
    }

    [Fact]
    public void A_tmdb_match_is_undone_ids_and_movie_poster_replaced()
    {
        // What Jellyfin's TMDb collection provider did to "3 Ninjas" on 2026-12-08.
        var fix = BoxSetFixup.For(false, new[] { BoxSetFixup.Tag }, Ids((Key, "3 Ninjas"), ("Tmdb", "15838")), "3 Ninjas", "/config/metadata/collections/3 Ninjas/poster.jpg", Posters);

        Assert.True(fix.Lock);
        Assert.Equal(new Dictionary<string, string> { [Key] = "3 Ninjas" }, fix.ProviderIds);
        Assert.Equal(Posters[0], fix.PosterPath);
    }

    [Fact]
    public void Any_game_cover_already_in_use_is_kept()
    {
        var fix = BoxSetFixup.For(true, new[] { BoxSetFixup.Tag }, Ids((Key, "Metroid")), "Metroid", Posters[1], Posters);

        Assert.Null(fix.PosterPath);
    }

    [Fact]
    public void Other_tags_are_kept_when_the_plugin_tag_is_added()
    {
        var fix = BoxSetFixup.For(true, new[] { "kids" }, Ids((Key, "Mario")), "Mario", Posters[0], Posters);

        Assert.Equal(new[] { "kids", BoxSetFixup.Tag }, fix.Tags);
    }

    [Fact]
    public void Without_game_covers_the_poster_is_left_alone()
    {
        var fix = BoxSetFixup.For(true, new[] { BoxSetFixup.Tag }, Ids((Key, "Homebrew")), "Homebrew", null, Array.Empty<string>());

        Assert.False(fix.Needed);
    }
}
