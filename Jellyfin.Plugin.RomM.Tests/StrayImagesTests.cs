using Jellyfin.Plugin.RomM.Collections;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class StrayImagesTests
{
    [Fact]
    public void Selects_the_art_jellyfin_downloaded_into_a_collection_folder()
    {
        // The "3 Ninjas [boxset]" folder on 2026-12-08.
        var stray = StrayImages.Select(new[] { "backdrop.jpg", "collection.xml", "folder.jpg", "landscape.jpg" });

        Assert.Equal(new[] { "backdrop.jpg", "folder.jpg", "landscape.jpg" }, stray);
    }

    [Theory]
    [InlineData("poster.PNG")]
    [InlineData("logo.png")]
    [InlineData("backdrop1.jpeg")]
    [InlineData("banner.webp")]
    [InlineData("thumb.gif")]
    public void Treats_every_image_extension_case_insensitively(string name)
    {
        Assert.Equal(new[] { name }, StrayImages.Select(new[] { name }));
    }

    [Theory]
    [InlineData("collection.xml")]
    [InlineData("movie.nfo")]
    [InlineData("notes.txt")]
    [InlineData("jpg")]
    [InlineData(".jpg.bak")]
    public void Never_selects_anything_that_is_not_an_image(string name)
    {
        Assert.Empty(StrayImages.Select(new[] { name }));
    }
}
