using System;
using Jellyfin.Plugin.RomM.Library;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class GenreNormalizerTests
{
    [Theory]
    // Pairs seen in a real RomM library (12,229 roms), one spelling per source.
    [InlineData("Sport", "Sports")]
    [InlineData("Role-playing (RPG)", "Role-Playing")]
    [InlineData("Quiz", "Quiz & Trivia")]
    [InlineData("Quiz/Trivia", "Quiz & Trivia")]
    [InlineData("Board Game", "Card & Board Game")]
    [InlineData("Hack and slash/Beat 'em up", "Beat 'em Up")]
    [InlineData("Real Time Strategy (RTS)", "Real-Time Strategy")]
    [InlineData("Turn-based strategy (TBS)", "Turn-Based Strategy")]
    public void Folds_source_specific_spellings_into_one_genre(string raw, string expected)
    {
        Assert.Equal(new[] { expected }, GenreNormalizer.Normalize(new[] { raw }));
    }

    [Fact]
    public void Never_produces_a_slash_because_jellyfin_splits_genres_on_it()
    {
        // Seen 2026-12-08: "Hack and Slash/Beat 'em Up" became two genres in Jellyfin.
        var result = GenreNormalizer.Normalize(new[] { "Hack and slash/Beat 'em up", "Quiz/Trivia", "Shoot/Run", "Beat 'em Up" });

        Assert.Equal(new[] { "Beat 'em Up", "Quiz & Trivia", "Shoot & Run" }, result);
        Assert.All(result, g => Assert.DoesNotContain('/', g));
    }

    [Fact]
    public void Matches_case_insensitively_and_trims()
    {
        Assert.Equal(new[] { "Sports" }, GenreNormalizer.Normalize(new[] { "  sPORT " }));
    }

    [Fact]
    public void Keeps_unknown_genres_as_they_are()
    {
        Assert.Equal(new[] { "Platform", "Visual Novel" }, GenreNormalizer.Normalize(new[] { "Platform", "Visual Novel" }));
    }

    [Fact]
    public void Removes_duplicates_created_by_folding_and_keeps_first_order()
    {
        var result = GenreNormalizer.Normalize(new[] { "Sport", "Platform", "Sports", "sport", "Role-Playing", "Role-playing (RPG)" });

        Assert.Equal(new[] { "Sports", "Platform", "Role-Playing" }, result);
    }

    [Fact]
    public void Ignores_null_and_blank_input()
    {
        Assert.Empty(GenreNormalizer.Normalize(null));
        Assert.Empty(GenreNormalizer.Normalize(new[] { string.Empty, "  " }));
    }
}
