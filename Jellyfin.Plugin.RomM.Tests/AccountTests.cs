using System;
using System.IO;
using Jellyfin.Plugin.RomM.Accounts;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public sealed class RommAccountStoreTests : IDisposable
{
    private static readonly Guid Alice = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Kid = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "romm-accounts-" + Guid.NewGuid().ToString("N"));

    public RommAccountStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string FilePath => Path.Combine(_dir, "accounts.json");

    private RommAccountStore NewStore() => new(FilePath, NullLogger<RommAccountStore>.Instance);

    private static RommAccount Account(string name, int id = 3) => new(id, name, 40 + id, "rmm_secret_" + name, new DateTimeOffset(2026, 12, 8, 17, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Links_survive_a_new_store_instance()
    {
        NewStore().Set(Alice, Account("alice"));

        Assert.Equal(Account("alice"), NewStore().Get(Alice));
    }

    [Fact]
    public void Unknown_users_have_no_account_and_a_missing_file_is_an_empty_store()
    {
        Assert.Null(NewStore().Get(Alice));
        Assert.Empty(NewStore().List());
    }

    [Fact]
    public void Relinking_replaces_the_previous_account()
    {
        var store = NewStore();
        store.Set(Alice, Account("alice"));
        store.Set(Alice, Account("alice-new", 9));

        Assert.Equal("alice-new", NewStore().Get(Alice)!.RommUsername);
        Assert.Single(NewStore().List());
    }

    [Fact]
    public void Remove_forgets_only_that_user_and_returns_what_was_linked()
    {
        var store = NewStore();
        store.Set(Alice, Account("alice"));
        store.Set(Kid, Account("kid", 5));

        var removed = store.Remove(Alice);

        Assert.Equal("alice", removed!.RommUsername);
        Assert.Null(NewStore().Get(Alice));
        Assert.Equal("kid", NewStore().Get(Kid)!.RommUsername);
        Assert.Null(store.Remove(Alice));
    }

    [Fact]
    public void The_file_is_readable_by_its_owner_only()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Unix modes do not apply on Windows.
        }

        NewStore().Set(Alice, Account("alice"));

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
    }

    [Fact]
    public void A_leftover_temporary_file_from_a_crash_does_not_widen_the_mode()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Unix modes do not apply on Windows.
        }

        var leftover = FilePath + ".tmp";
        File.WriteAllText(leftover, "{}");
        File.SetUnixFileMode(leftover, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        NewStore().Set(Alice, Account("alice"));

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
        Assert.Equal("alice", NewStore().Get(Alice)!.RommUsername);
    }

    [Fact]
    public void A_corrupt_file_reads_as_empty_instead_of_failing_every_request()
    {
        File.WriteAllText(FilePath, "{ not json");

        Assert.Null(NewStore().Get(Alice));
        Assert.Empty(NewStore().List());
    }

    [Fact]
    public void No_temporary_file_is_left_behind()
    {
        NewStore().Set(Alice, Account("alice"));

        Assert.Equal(new[] { "accounts.json" }, Array.ConvertAll(Directory.GetFiles(_dir), Path.GetFileName));
    }
}

public class CredentialSelectorTests
{
    private static readonly RommAccount Linked = new(3, "alice", 41, "rmm_secret", DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_linked_user_always_plays_as_themselves(bool allowShared)
    {
        var credentials = CredentialSelector.Select(Linked, allowShared)!;

        Assert.False(credentials.IsService);
        Assert.Equal("rmm_secret", credentials.Token);
        Assert.Equal("alice", credentials.RommUsername);
    }

    [Fact]
    public void An_unlinked_user_plays_as_the_shared_account_when_allowed()
    {
        Assert.Same(RommCredentials.Service, CredentialSelector.Select(null, allowShared: true));
    }

    [Fact]
    public void An_unlinked_user_must_link_when_sharing_is_off()
    {
        Assert.Null(CredentialSelector.Select(null, allowShared: false));
    }
}
