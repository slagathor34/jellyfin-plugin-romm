using Jellyfin.Plugin.RomM.Library;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class LibraryLocatorTests
{
    private static VirtualFolderInfo Folder(string id, params string[] locations) => new() { ItemId = id, Locations = locations };

    [Fact]
    public void Finds_the_library_that_uses_the_plugin_folder()
    {
        var folders = new[] { Folder("movies", "/media/Movies"), Folder("games", "/config/romm-library") };

        Assert.Equal("games", LibraryLocator.FindLibraryId(folders, "/config/romm-library"));
    }

    [Theory]
    [InlineData("/config/romm-library/")]
    [InlineData("/config/./romm-library")]
    public void Ignores_trailing_slashes_and_dot_segments(string configured)
    {
        Assert.Equal("games", LibraryLocator.FindLibraryId(new[] { Folder("games", "/config/romm-library") }, configured));
        Assert.Equal("games", LibraryLocator.FindLibraryId(new[] { Folder("games", configured) }, "/config/romm-library"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Returns_null_for_an_empty_library_path_or_location(string blank)
    {
        Assert.Null(LibraryLocator.FindLibraryId(new[] { Folder("games", "/config/romm-library") }, blank));
        Assert.Equal("games", LibraryLocator.FindLibraryId(new[] { Folder("odd", blank), Folder("games", "/config/romm-library") }, "/config/romm-library"));
    }

    [Fact]
    public void Returns_null_when_no_library_uses_the_folder_and_never_matches_a_prefix()
    {
        var folders = new[] { Folder("other", "/config/romm-library-old"), Folder("media", "/config") };

        Assert.Null(LibraryLocator.FindLibraryId(folders, "/config/romm-library"));
    }
}
