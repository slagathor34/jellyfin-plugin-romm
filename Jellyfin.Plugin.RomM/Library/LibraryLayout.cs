using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Jellyfin.Plugin.RomM.Api;

namespace Jellyfin.Plugin.RomM.Library;

/// <summary>
/// Pure naming and file-content rules for the generated Games library.
/// </summary>
public static partial class LibraryLayout
{
    /// <summary>Longest path segment written; keeps full paths well under filesystem limits.</summary>
    internal const int MaxSegmentLength = 120;

    private const string Fallback = "Unknown";

    /// <summary>Makes a string safe to use as one path segment.</summary>
    /// <param name="name">The raw name.</param>
    /// <returns>A non-empty, single path segment.</returns>
    public static string SafeSegment(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Fallback;
        }

        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            switch (c)
            {
                case ':':
                    builder.Append(" - ");
                    break;
                case '/' or '\\' or '|':
                    builder.Append('-');
                    break;
                case '*' or '?' or '"' or '<' or '>':
                    break;
                default:
                    if (char.IsWhiteSpace(c))
                    {
                        builder.Append(' ');
                    }
                    else if (!char.IsControl(c))
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        var cleaned = WhitespaceRun().Replace(builder.ToString(), " ").Trim(' ', '.');
        if (cleaned.Length > MaxSegmentLength)
        {
            cleaned = cleaned[..MaxSegmentLength].TrimEnd(' ', '.');
        }

        return cleaned.Length == 0 ? Fallback : cleaned;
    }

    /// <summary>The folder name for a game: name, year when known, and the RomM id tag.</summary>
    /// <param name="rom">The rom.</param>
    /// <returns>The folder name.</returns>
    public static string GameFolderName(RommRom rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        var tag = string.Create(CultureInfo.InvariantCulture, $" [romm-{rom.Id}]");
        var year = rom.Year is int y ? string.Create(CultureInfo.InvariantCulture, $" ({y})") : string.Empty;

        // Trim the title, never the id tag: the tag is how the sync recognises its own folders.
        var title = SafeSegment(rom.DisplayName);
        var room = MaxSegmentLength - tag.Length - year.Length;
        if (title.Length > room)
        {
            title = title[..room].TrimEnd(' ', '.');
        }

        return title + year + tag;
    }

    /// <summary>Reads the RomM id back out of a folder name made by <see cref="GameFolderName"/>.</summary>
    /// <param name="folderName">The folder name.</param>
    /// <returns>The rom id, or null when the folder is not a generated game folder.</returns>
    public static int? ParseRomId(string folderName)
    {
        var match = RomIdTag().Match(folderName ?? string.Empty);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;
    }

    /// <summary>The Kodi/Jellyfin movie NFO describing the game.</summary>
    /// <param name="rom">The rom.</param>
    /// <returns>The NFO XML.</returns>
    public static string BuildNfo(RommRom rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        var movie = new XElement("movie", new XElement("title", rom.DisplayName));

        if (!string.IsNullOrWhiteSpace(rom.Summary))
        {
            movie.Add(new XElement("plot", rom.Summary));
        }

        if (rom.ReleaseDate is DateTime date)
        {
            movie.Add(new XElement("year", date.Year.ToString(CultureInfo.InvariantCulture)));
            movie.Add(new XElement("premiered", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        if (rom.Metadatum?.AverageRating is double rating && rating > 0)
        {
            // RomM averages its sources on 0-100; Jellyfin's community rating is 0-10.
            movie.Add(new XElement("rating", Math.Round(rating / 10, 1).ToString("0.0", CultureInfo.InvariantCulture)));
        }

        foreach (var genre in GenreNormalizer.Normalize(rom.Metadatum?.Genres))
        {
            movie.Add(new XElement("genre", genre));
        }

        foreach (var publisher in rom.Metadatum?.Publishers ?? Array.Empty<string>())
        {
            movie.Add(new XElement("studio", publisher));
        }

        // The platform is the only tag: the Games library shows Jellyfin's Tags filter as "Platforms".
        var id = rom.Id.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(rom.PlatformDisplayName))
        {
            movie.Add(new XElement("tag", rom.PlatformDisplayName));
        }

        movie.Add(new XElement("uniqueid", new XAttribute("type", "romm"), new XAttribute("default", "false"), id));

        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false };
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        using (var xml = XmlWriter.Create(writer, settings))
        {
            new XDocument(movie).Save(xml);
        }

        return writer.ToString();
    }

    /// <summary>The .strm content pointing at the plugin's launch endpoint.</summary>
    /// <param name="jellyfinBaseUrl">Jellyfin's own URL as seen from the server.</param>
    /// <param name="romId">The rom id.</param>
    /// <returns>The single-line .strm content.</returns>
    public static string StrmContent(string jellyfinBaseUrl, int romId)
    {
        ArgumentNullException.ThrowIfNull(jellyfinBaseUrl);
        return jellyfinBaseUrl.TrimEnd('/') + "/RomM/Launch/" + romId.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The absolute URL of a rom's large cover on RomM.</summary>
    /// <param name="rommUrl">RomM base URL.</param>
    /// <param name="pathCoverLarge">The rom's <c>path_cover_large</c>.</param>
    /// <returns>The cover URL, or null when the rom has no cover or the path would leave the RomM host.</returns>
    public static Uri? CoverUri(string rommUrl, string? pathCoverLarge)
    {
        if (string.IsNullOrWhiteSpace(pathCoverLarge)
            || pathCoverLarge.StartsWith("//", StringComparison.Ordinal)
            || pathCoverLarge.Contains("://", StringComparison.Ordinal)
            || !Uri.TryCreate(rommUrl.TrimEnd('/') + "/", UriKind.Absolute, out var root))
        {
            return null;
        }

        var relative = pathCoverLarge.StartsWith('/')
            ? pathCoverLarge.TrimStart('/')
            : "assets/romm/resources/" + pathCoverLarge;

        // Defence in depth: the result must stay on RomM's scheme, host and port. The string checks
        // above already stop every escape we know of (mutation-tested 2026-12-08), so this is the
        // backstop for one we don't.
        var staysOnRomm = Uri.TryCreate(root, relative, out var cover)
            && Uri.Compare(cover, root, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
        return staysOnRomm ? cover : null;
    }

    /// <summary>
    /// The cover's address relative to RomM's base address, for <c>RommClient.SendRawAsync</c>. Relative to the
    /// configured RomM URL, not the host, so a RomM served under a sub-path (https://host/romm) keeps it once.
    /// </summary>
    /// <param name="rommUrl">The configured RomM URL.</param>
    /// <param name="pathCoverLarge">RomM's path_cover_large.</param>
    /// <returns>The relative address, or null when <see cref="CoverUri"/> refuses the cover.</returns>
    public static string? CoverRequestPath(string rommUrl, string? pathCoverLarge)
    {
        if (CoverUri(rommUrl, pathCoverLarge) is not Uri cover
            || !Uri.TryCreate(rommUrl.TrimEnd('/') + "/", UriKind.Absolute, out var root))
        {
            return null;
        }

        var relative = root.MakeRelativeUri(cover).OriginalString;
        return relative.Length == 0 || relative.StartsWith("../", StringComparison.Ordinal) ? null : relative;
    }

    /// <summary>The poster file name for image bytes, chosen by magic bytes (never by URL extension).</summary>
    /// <param name="image">The image bytes.</param>
    /// <returns>"poster.jpg", "poster.png" or "poster.webp", or null for anything else.</returns>
    public static string? PosterFileName(ReadOnlySpan<byte> image)
    {
        if (image.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
        {
            return "poster.jpg";
        }

        if (image.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "poster.png";
        }

        if (image.Length >= 12 && image[..4].SequenceEqual("RIFF"u8) && image[8..12].SequenceEqual("WEBP"u8))
        {
            return "poster.webp";
        }

        return null;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();

    [GeneratedRegex(@" \[romm-([0-9]{1,9})\]$")]
    private static partial Regex RomIdTag();
}
