using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Library;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

/// <summary>Runs the synchronizer against a real temporary folder.</summary>
public sealed class LibrarySynchronizerTests : IDisposable
{
    private const string BaseUrl = "http://127.0.0.1:8096";
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

    private readonly string _root;
    private readonly LibrarySynchronizer _sync = new(NullLogger<LibrarySynchronizer>.Instance);
    private int _coverFetches;

    public LibrarySynchronizerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "romm-sync-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private Task<byte[]?> FetchPng(RommRom rom, CancellationToken ct)
    {
        Interlocked.Increment(ref _coverFetches);
        return Task.FromResult<byte[]?>(Png);
    }

    private Task<SyncResult> Sync(params RommRom[] roms) => Sync(FetchPng, roms);

    private Task<SyncResult> Sync(Func<RommRom, CancellationToken, Task<byte[]?>> fetch, params RommRom[] roms)
        => _sync.SyncAsync(_root, roms, BaseUrl, fetch, null, TestContext.Current.CancellationToken);

    private string GameDir(string platform, string folder) => Path.Combine(_root, platform, folder);

    [Fact]
    public async Task First_sync_writes_strm_nfo_and_poster_per_game()
    {
        var result = await Sync(TestRoms.SuperMetroid(), TestRoms.Unidentified(7));

        Assert.Equal(new SyncResult(2, 0, 0, 0), result);
        var dir = GameDir("Super Nintendo Entertainment System", "Super Metroid (1994) [romm-42]");
        Assert.Equal("http://127.0.0.1:8096/RomM/Launch/42", (await File.ReadAllTextAsync(Path.Combine(dir, "Super Metroid.strm"), TestContext.Current.CancellationToken)).Trim());
        Assert.Contains("<title>Super Metroid</title>", await File.ReadAllTextAsync(Path.Combine(dir, "movie.nfo"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(Png, await File.ReadAllBytesAsync(Path.Combine(dir, "poster.png"), TestContext.Current.CancellationToken));
        Assert.True(Directory.Exists(GameDir("Nintendo Entertainment System", "Homebrew 7 [romm-7]")));
    }

    [Fact]
    public async Task Second_identical_sync_changes_nothing_on_disk()
    {
        await Sync(TestRoms.SuperMetroid());
        var dir = GameDir("Super Nintendo Entertainment System", "Super Metroid (1994) [romm-42]");
        var before = Directory.GetFiles(dir).ToDictionary(f => f, File.GetLastWriteTimeUtc);
        var fetchesBefore = _coverFetches;

        var result = await Sync(TestRoms.SuperMetroid());

        Assert.Equal(new SyncResult(0, 0, 0, 1), result);
        Assert.False(result.Changed);
        Assert.Equal(fetchesBefore, _coverFetches);
        Assert.Equal(before, Directory.GetFiles(dir).ToDictionary(f => f, File.GetLastWriteTimeUtc));
    }

    [Fact]
    public async Task Changed_game_in_romm_rewrites_its_folder()
    {
        await Sync(TestRoms.SuperMetroid());
        var renamed = TestRoms.SuperMetroid(updatedAt: "2026-12-08T09:00:00Z");
        renamed.Name = "Super Metroid (Redux)";

        var result = await Sync(renamed);

        Assert.Equal(new SyncResult(0, 1, 0, 0), result);
        var platformDir = Path.Combine(_root, "Super Nintendo Entertainment System");
        var only = Assert.Single(Directory.GetDirectories(platformDir));
        Assert.Equal("Super Metroid (Redux) (1994) [romm-42]", Path.GetFileName(only));
        Assert.Contains("<title>Super Metroid (Redux)</title>", await File.ReadAllTextAsync(Path.Combine(only, "movie.nfo"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Game_removed_from_romm_is_deleted_and_its_empty_platform_folder_too()
    {
        await Sync(TestRoms.SuperMetroid(), TestRoms.Unidentified(7));

        var result = await Sync(TestRoms.Unidentified(7));

        Assert.Equal(new SyncResult(0, 0, 1, 1), result);
        Assert.False(Directory.Exists(Path.Combine(_root, "Super Nintendo Entertainment System")));
        Assert.True(Directory.Exists(GameDir("Nintendo Entertainment System", "Homebrew 7 [romm-7]")));
    }

    [Fact]
    public async Task Folders_the_plugin_did_not_create_are_never_deleted()
    {
        var foreign = Path.Combine(_root, "Super Nintendo Entertainment System", "My Notes");
        Directory.CreateDirectory(foreign);
        await File.WriteAllTextAsync(Path.Combine(foreign, "keep.txt"), "mine", TestContext.Current.CancellationToken);
        var foreignTop = Path.Combine(_root, "Extras");
        Directory.CreateDirectory(foreignTop);

        await Sync(TestRoms.SuperMetroid());
        var result = await Sync();

        Assert.Equal(1, result.Removed);
        Assert.Equal("mine", await File.ReadAllTextAsync(Path.Combine(foreign, "keep.txt"), TestContext.Current.CancellationToken));
        Assert.True(Directory.Exists(foreignTop));
    }

    [Fact]
    public async Task Game_moved_to_another_platform_is_an_update_not_a_duplicate()
    {
        await Sync(TestRoms.SuperMetroid());
        var moved = TestRoms.SuperMetroid(updatedAt: "2026-12-09T00:00:00Z");
        moved.PlatformDisplayName = "Super Famicom";

        var result = await Sync(moved);

        Assert.Equal(new SyncResult(0, 1, 0, 0), result);
        Assert.False(Directory.Exists(Path.Combine(_root, "Super Nintendo Entertainment System")));
        Assert.True(Directory.Exists(GameDir("Super Famicom", "Super Metroid (1994) [romm-42]")));
    }

    [Fact]
    public async Task A_blank_platform_name_falls_back_to_the_slug_and_an_absurd_release_date_does_not_stop_the_sync()
    {
        var rom = TestRoms.SuperMetroid();
        rom.PlatformDisplayName = "  ";
        rom.Metadatum!.FirstReleaseDate = long.MaxValue;

        var result = await Sync(rom);

        Assert.Equal(1, result.Added);
        Assert.True(Directory.Exists(GameDir("snes", "Super Metroid [romm-42]")));
    }

    [Fact]
    public async Task Missing_or_non_image_cover_writes_no_poster_but_still_adds_the_game()
    {
        var noCover = await Sync((_, _) => Task.FromResult<byte[]?>(null), TestRoms.Unidentified(7));
        var html = await Sync((_, _) => Task.FromResult<byte[]?>("<html>404</html>"u8.ToArray()), TestRoms.SuperMetroid());

        Assert.Equal(1, noCover.Added);
        Assert.Equal(1, html.Added);
        var files = Directory.GetFiles(_root, "poster.*", SearchOption.AllDirectories);
        Assert.Empty(files);
    }

    [Fact]
    public async Task Cover_download_failure_does_not_abort_the_sync()
    {
        var result = await Sync((_, _) => throw new HttpRequestException("RomM down"), TestRoms.SuperMetroid(), TestRoms.Unidentified(7));

        Assert.Equal(2, result.Added);
        Assert.Equal(2, Directory.GetFiles(_root, "*.strm", SearchOption.AllDirectories).Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/path")]
    [InlineData("/")]
    public async Task Unsafe_library_roots_are_refused(string root)
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _sync.SyncAsync(root, new[] { TestRoms.SuperMetroid() }, BaseUrl, FetchPng, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cancellation_stops_the_sync()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _sync.SyncAsync(_root, new[] { TestRoms.SuperMetroid() }, BaseUrl, FetchPng, null, cts.Token));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public async Task Progress_is_reported_after_every_game_and_ends_at_one()
    {
        var seen = new RecordingProgress();
        var roms = new[] { TestRoms.SuperMetroid(1), TestRoms.SuperMetroid(2), TestRoms.Unidentified(3), TestRoms.Unidentified(4) };

        await _sync.SyncAsync(_root, roms, BaseUrl, FetchPng, seen, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 0.25, 0.5, 0.75, 1.0 }, seen.Values);
    }

    [Fact]
    public async Task Progress_counts_unchanged_games_too()
    {
        await Sync(TestRoms.SuperMetroid(1), TestRoms.SuperMetroid(2));
        var seen = new RecordingProgress();

        // A second sync skips both games; the bar must still move, not jump from 0 to the end.
        await _sync.SyncAsync(_root, new[] { TestRoms.SuperMetroid(1), TestRoms.SuperMetroid(2) }, BaseUrl, FetchPng, seen, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 0.5, 1.0 }, seen.Values);
    }

    [Fact]
    public async Task Progress_reaches_one_even_when_romm_lists_no_games()
    {
        var seen = new RecordingProgress();

        await _sync.SyncAsync(_root, Array.Empty<RommRom>(), BaseUrl, FetchPng, seen, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 1.0 }, seen.Values);
    }

    /// <summary>Records reports synchronously (Progress&lt;T&gt; would post them to a context later).</summary>
    private sealed class RecordingProgress : IProgress<double>
    {
        public List<double> Values { get; } = new();

        public void Report(double value) => Values.Add(value);
    }

    [Fact]
    public async Task Layout_upgrade_rewrites_the_nfo_but_keeps_the_poster_without_downloading_it_again()
    {
        var rom = TestRoms.SuperMetroid();
        await Sync(rom);
        var dir = GameDir("Super Nintendo Entertainment System", "Super Metroid (1994) [romm-42]");
        // What an older plugin version left: an old-layout marker for the same RomM change, an older NFO.
        await File.WriteAllTextAsync(Path.Combine(dir, LibrarySynchronizer.MarkerFileName), "v1\n" + rom.UpdatedAt, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(dir, "movie.nfo"), "<movie><title>old</title></movie>", TestContext.Current.CancellationToken);
        var fetchesBefore = _coverFetches;

        var result = await Sync(rom);

        Assert.Equal(new SyncResult(0, 1, 0, 0), result);
        Assert.Equal(fetchesBefore, _coverFetches);
        Assert.Equal(Png, await File.ReadAllBytesAsync(Path.Combine(dir, "poster.png"), TestContext.Current.CancellationToken));
        Assert.Contains("<rating>8.7</rating>", await File.ReadAllTextAsync(Path.Combine(dir, "movie.nfo"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_change_in_romm_downloads_the_cover_again()
    {
        await Sync(TestRoms.SuperMetroid());
        var fetchesBefore = _coverFetches;

        await Sync(TestRoms.SuperMetroid(updatedAt: "2026-12-09T00:00:00Z"));

        Assert.Equal(fetchesBefore + 1, _coverFetches);
    }

    [Fact]
    public async Task Writes_a_franchise_index_for_the_collections_task()
    {
        var metroid = TestRoms.SuperMetroid(42);
        var mario = TestRoms.SuperMetroid(43);
        mario.Metadatum!.Franchises = new[] { "Mario", "Mario Kart" };

        await Sync(metroid, mario, TestRoms.Unidentified(7));
        var index = await LibrarySynchronizer.ReadFranchiseIndexAsync(_root, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 42, 43 }, index.Keys.OrderBy(k => k).ToArray());
        Assert.Equal(new[] { "Metroid" }, index[42]);
        Assert.Equal(new[] { "Mario", "Mario Kart" }, index[43]);
    }

    [Fact]
    public async Task Franchise_index_follows_the_current_sync()
    {
        await Sync(TestRoms.SuperMetroid(42));
        await Sync(TestRoms.Unidentified(7));

        Assert.Empty(await LibrarySynchronizer.ReadFranchiseIndexAsync(_root, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Franchise_index_is_empty_before_any_sync()
    {
        Assert.Empty(await LibrarySynchronizer.ReadFranchiseIndexAsync(_root, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Two_roms_with_the_same_name_get_separate_folders()
    {
        var usa = TestRoms.SuperMetroid(42);
        var jpn = TestRoms.SuperMetroid(43);

        var result = await Sync(usa, jpn);

        Assert.Equal(2, result.Added);
        Assert.Equal(2, Directory.GetDirectories(Path.Combine(_root, "Super Nintendo Entertainment System")).Length);
    }
}
