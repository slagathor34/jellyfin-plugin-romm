using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.RomM.Library;

/// <summary>
/// Folds the genre spellings RomM merges from different metadata sources (IGDB, LaunchBox, ...) into one each,
/// so Jellyfin's Genres tab and filter list every genre once.
/// </summary>
public static class GenreNormalizer
{
    // Seen in a real RomM library: each pair is one genre spelled by two sources. Canonical names
    // never contain "/", because Jellyfin's NFO reader splits genres on it.
    private static readonly Dictionary<string, string> _canonical = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sport"] = "Sports",
        ["Role-playing (RPG)"] = "Role-Playing",
        ["Quiz"] = "Quiz & Trivia",
        ["Quiz/Trivia"] = "Quiz & Trivia",
        ["Board Game"] = "Card & Board Game",
        ["Hack and slash/Beat 'em up"] = "Beat 'em Up",
        ["Real Time Strategy (RTS)"] = "Real-Time Strategy",
        ["Turn-based strategy (TBS)"] = "Turn-Based Strategy",
    };

    /// <summary>Canonical genre names, in RomM's order, without duplicates.</summary>
    /// <param name="genres">Genres from RomM.</param>
    /// <returns>Normalised genres.</returns>
    public static IReadOnlyList<string> Normalize(IEnumerable<string>? genres)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in genres ?? Array.Empty<string>())
        {
            var genre = raw?.Trim();
            if (string.IsNullOrEmpty(genre))
            {
                continue;
            }

            var canonical = _canonical.TryGetValue(genre, out var mapped) ? mapped : genre.Replace("/", " & ", StringComparison.Ordinal);
            if (seen.Add(canonical))
            {
                result.Add(canonical);
            }
        }

        return result;
    }
}
