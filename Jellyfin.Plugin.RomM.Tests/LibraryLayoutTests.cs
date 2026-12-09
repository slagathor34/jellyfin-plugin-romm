using System;
using System.Linq;
using System.Xml.Linq;
using Jellyfin.Plugin.RomM.Library;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class LibraryLayoutTests
{
    [Fact]
    public void SafeSegment_turns_colon_into_spaced_dash()
    {
        Assert.Equal("The Legend of Zelda - A Link to the Past", LibraryLayout.SafeSegment("The Legend of Zelda: A Link to the Past"));
    }

    [Fact]
    public void SafeSegment_replaces_separators_and_drops_reserved_characters()
    {
        Assert.Equal("AC-DC Rock", LibraryLayout.SafeSegment("AC/DC Rock?"));
        Assert.Equal("Back-Slash Pipe-Name", LibraryLayout.SafeSegment("Back\\Slash Pipe|Name<>*\""));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("?*")]
    public void SafeSegment_never_returns_an_empty_or_dot_segment(string? input)
    {
        Assert.Equal("Unknown", LibraryLayout.SafeSegment(input));
    }

    [Fact]
    public void SafeSegment_neutralises_traversal_attempts()
    {
        var result = LibraryLayout.SafeSegment("../../etc/passwd");

        Assert.DoesNotContain('/', result);
        Assert.DoesNotContain('\\', result);
        Assert.False(result.StartsWith('.'), "a leading dot would allow '..' or hidden folders");
        Assert.Equal("-..-etc-passwd", result);
    }

    [Fact]
    public void SafeSegment_strips_control_characters_and_collapses_whitespace()
    {
        Assert.Equal("a b", LibraryLayout.SafeSegment("\u0000a\t\r\n  b\u0007"));
    }

    [Fact]
    public void SafeSegment_caps_length_at_120_characters()
    {
        var result = LibraryLayout.SafeSegment(new string('x', 300));

        Assert.Equal(120, result.Length);
    }

    [Fact]
    public void GameFolderName_includes_year_and_romm_id_tag()
    {
        Assert.Equal("Super Metroid (1994) [romm-42]", LibraryLayout.GameFolderName(TestRoms.SuperMetroid()));
    }

    [Fact]
    public void GameFolderName_omits_year_when_release_date_unknown_and_uses_file_name_when_unidentified()
    {
        Assert.Equal("Homebrew 7 [romm-7]", LibraryLayout.GameFolderName(TestRoms.Unidentified(7)));
    }

    [Fact]
    public void ParseRomId_round_trips_GameFolderName()
    {
        var name = LibraryLayout.GameFolderName(TestRoms.SuperMetroid(1234));

        Assert.Equal(1234, LibraryLayout.ParseRomId(name));
    }

    [Theory]
    [InlineData("Random Folder")]
    [InlineData("Game [romm-x]")]
    [InlineData("Game [romm-12] extra")]
    [InlineData("Game [romm-]")]
    [InlineData("[ROMM-5]")]
    public void ParseRomId_returns_null_for_folders_the_plugin_did_not_create(string folderName)
    {
        Assert.Null(LibraryLayout.ParseRomId(folderName));
    }

    [Fact]
    public void BuildNfo_describes_the_game_as_a_movie_item()
    {
        var doc = XDocument.Parse(LibraryLayout.BuildNfo(TestRoms.SuperMetroid()));
        var movie = doc.Root!;

        Assert.Equal("movie", movie.Name.LocalName);
        Assert.Equal("Super Metroid", (string?)movie.Element("title"));
        Assert.Equal("Samus returns to planet Zebes.", (string?)movie.Element("plot"));
        Assert.Equal("1994", (string?)movie.Element("year"));
        Assert.Equal("1994-03-19", (string?)movie.Element("premiered"));
        Assert.Equal(new[] { "Platform", "Adventure" }, movie.Elements("genre").Select(e => e.Value).ToArray());
        Assert.Equal(new[] { "Nintendo" }, movie.Elements("studio").Select(e => e.Value).ToArray());
    }

    [Fact]
    public void BuildNfo_carries_the_romm_id_as_unique_id_and_only_the_platform_as_tag()
    {
        var movie = XDocument.Parse(LibraryLayout.BuildNfo(TestRoms.SuperMetroid())).Root!;

        var uniqueId = movie.Elements("uniqueid").Single();
        Assert.Equal("romm", (string?)uniqueId.Attribute("type"));
        Assert.Equal("42", uniqueId.Value);

        // Tags feed Jellyfin's Tags filter, shown as "Platforms" in the Games library: per-game id tags
        // ("romm-42", 12,000 of them) and a constant "RomM" tag made that filter useless (2026-12-08).
        Assert.Equal(new[] { "Super Nintendo Entertainment System" }, movie.Elements("tag").Select(e => e.Value).ToArray());
    }

    [Theory]
    [InlineData(87.46, "8.7")]
    [InlineData(100.0, "10.0")]
    [InlineData(10.0, "1.0")]
    public void BuildNfo_turns_rommss_0_to_100_rating_into_a_0_to_10_community_rating(double romm, string expected)
    {
        var rom = TestRoms.SuperMetroid();
        rom.Metadatum!.AverageRating = romm;

        Assert.Equal(expected, (string?)XDocument.Parse(LibraryLayout.BuildNfo(rom)).Root!.Element("rating"));
    }

    [Fact]
    public void BuildNfo_omits_the_rating_when_romm_has_none()
    {
        var rom = TestRoms.SuperMetroid();
        rom.Metadatum!.AverageRating = null;

        Assert.Null(XDocument.Parse(LibraryLayout.BuildNfo(rom)).Root!.Element("rating"));
    }

    [Fact]
    public void BuildNfo_writes_normalised_genres()
    {
        var rom = TestRoms.SuperMetroid();
        rom.Metadatum!.Genres = new[] { "Sport", "Sports", "Role-playing (RPG)" };

        var genres = XDocument.Parse(LibraryLayout.BuildNfo(rom)).Root!.Elements("genre").Select(e => e.Value).ToArray();

        Assert.Equal(new[] { "Sports", "Role-Playing" }, genres);
    }

    [Fact]
    public void BuildNfo_escapes_markup_in_metadata()
    {
        var rom = TestRoms.SuperMetroid();
        rom.Summary = "Use <b>bombs</b> & missiles";

        var movie = XDocument.Parse(LibraryLayout.BuildNfo(rom)).Root!;

        Assert.Equal("Use <b>bombs</b> & missiles", (string?)movie.Element("plot"));
        Assert.Empty(movie.Element("plot")!.Elements());
    }

    [Fact]
    public void BuildNfo_leaves_out_unknown_fields()
    {
        var movie = XDocument.Parse(LibraryLayout.BuildNfo(TestRoms.Unidentified(7))).Root!;

        Assert.Equal("Homebrew 7", (string?)movie.Element("title"));
        Assert.Null(movie.Element("year"));
        Assert.Null(movie.Element("premiered"));
        Assert.Null(movie.Element("plot"));
        Assert.Empty(movie.Elements("genre"));
    }

    [Theory]
    [InlineData("http://127.0.0.1:8096")]
    [InlineData("http://127.0.0.1:8096/")]
    public void StrmContent_points_at_the_launch_endpoint(string baseUrl)
    {
        Assert.Equal("http://127.0.0.1:8096/RomM/Launch/42", LibraryLayout.StrmContent(baseUrl, 42));
    }

    [Fact]
    public void CoverUri_prefixes_relative_paths_with_romm_resources()
    {
        var uri = LibraryLayout.CoverUri("http://romm.local:8097/", "roms/3/42/cover/big.png?ts=1");

        Assert.Equal("http://romm.local:8097/assets/romm/resources/roms/3/42/cover/big.png?ts=1", uri!.ToString());
    }

    [Fact]
    public void CoverUri_keeps_rooted_paths_on_the_romm_host()
    {
        var uri = LibraryLayout.CoverUri("http://romm.local:8097", "/assets/romm/resources/roms/3/42/cover/big.png");

        Assert.Equal("http://romm.local:8097/assets/romm/resources/roms/3/42/cover/big.png", uri!.ToString());
    }

    [Theory]
    [InlineData("http://romm.local:8097", "/assets/romm/resources/roms/3/42/cover/big.png?ts=1", "assets/romm/resources/roms/3/42/cover/big.png?ts=1")]
    [InlineData("https://example.org/romm", "/assets/romm/resources/roms/3/42/cover/big.png", "assets/romm/resources/roms/3/42/cover/big.png")]
    [InlineData("https://example.org/romm/", "roms/3/42/cover/big.png", "assets/romm/resources/roms/3/42/cover/big.png")]
    public void CoverRequestPath_is_relative_to_the_romm_url_including_a_sub_path(string rommUrl, string path, string expected)
    {
        Assert.Equal(expected, LibraryLayout.CoverRequestPath(rommUrl, path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://evil.example/x.png")]
    [InlineData("/../../outside.png")]
    public void CoverRequestPath_is_null_when_the_cover_is_refused_or_outside_romm(string? path)
    {
        Assert.Null(LibraryLayout.CoverRequestPath("https://example.org/romm", path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CoverUri_is_null_without_a_cover(string? path)
    {
        Assert.Null(LibraryLayout.CoverUri("http://romm.local:8097", path));
    }

    [Theory]
    [InlineData("http://evil.example/x.png")]
    [InlineData("//evil.example/x.png")]
    [InlineData("file:///etc/passwd")]
    public void CoverUri_refuses_to_leave_the_romm_host(string path)
    {
        // RomM data is a trust boundary: the server must not be steered into fetching other hosts (SSRF).
        Assert.Null(LibraryLayout.CoverUri("http://romm.local:8097", path));
    }

    [Fact]
    public void CoverUri_keeps_backslash_tricks_on_the_romm_host()
    {
        // Expected this to be a "\\host" network-path escape; .NET actually resolves it as a path
        // on the base host (verified 2026-12-08), so it stays on RomM and simply 404s there.
        var uri = LibraryLayout.CoverUri("http://romm.local:8097", @"/\evil.example/x.png");

        Assert.Equal("romm.local", uri!.Host);
        Assert.Equal(8097, uri.Port);
    }

    [Fact]
    public void PosterFileName_detects_jpeg_png_and_webp_by_magic_bytes()
    {
        Assert.Equal("poster.jpg", LibraryLayout.PosterFileName(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00 }));
        Assert.Equal("poster.png", LibraryLayout.PosterFileName(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 }));
        Assert.Equal("poster.webp", LibraryLayout.PosterFileName("RIFF\0\0\0\0WEBPVP8 "u8));
    }

    [Fact]
    public void PosterFileName_rejects_non_images()
    {
        Assert.Null(LibraryLayout.PosterFileName("<html>not found</html>"u8));
        Assert.Null(LibraryLayout.PosterFileName(ReadOnlySpan<byte>.Empty));
        Assert.Null(LibraryLayout.PosterFileName("RIFF\0\0\0\0WAVEfmt "u8));
    }
}
