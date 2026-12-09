using Jellyfin.Plugin.RomM.Accounts;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

/// <summary>The link from the Jellyfin dialog to the person's RomM token page.</summary>
public class RommPagesTests
{
    [Theory]
    [InlineData("https://games.example.org", "https://games.example.org/client-api-tokens")]
    [InlineData("https://games.example.org/", "https://games.example.org/client-api-tokens")]
    [InlineData("  http://romm.local:8080  ", "http://romm.local:8080/client-api-tokens")]
    [InlineData("https://example.org/romm/", "https://example.org/romm/client-api-tokens")]
    [InlineData("https://example.org/romm", "https://example.org/romm/client-api-tokens")]
    public void ClientTokens_points_at_romms_token_page(string address, string expected)
    {
        Assert.Equal(expected, RommPages.ClientTokens(address));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("games.example.org")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://games.example.org")]
    [InlineData("/client-api-tokens")]
    [InlineData("https://user:secret@games.example.org")]
    [InlineData("https://user@games.example.org")]
    public void ClientTokens_is_null_without_a_usable_web_address(string? address)
    {
        Assert.Null(RommPages.ClientTokens(address));
    }
}
