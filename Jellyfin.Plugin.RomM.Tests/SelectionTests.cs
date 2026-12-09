using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Emulation;
using Jellyfin.Plugin.RomM.Library;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class RomFilterTests
{
    [Fact]
    public void ParseExcluded_trims_lowercases_and_drops_empty_entries()
    {
        var excluded = RomFilter.ParseExcluded(" ps2, Switch ,,  ");

        Assert.Equal(new[] { "ps2", "switch" }, excluded.OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    public void ParseExcluded_is_empty_when_nothing_is_set(string? setting)
    {
        Assert.Empty(RomFilter.ParseExcluded(setting));
    }

    [Fact]
    public void Select_leaves_out_excluded_platforms_case_insensitively()
    {
        var snes = TestRoms.SuperMetroid();
        var nes = TestRoms.Unidentified(7);

        var selected = RomFilter.Select(new[] { snes, nes }, RomFilter.ParseExcluded("SNES"), onlyPlayable: false, TestRoms.Cores());

        Assert.Equal(new[] { 7 }, selected.Select(r => r.Id).ToArray());
    }

    [Fact]
    public void Select_keeps_only_playable_roms_when_asked()
    {
        var playable = TestRoms.SuperMetroid(1);
        var noCore = TestRoms.SuperMetroid(2);
        noCore.PlatformSlug = "switch";
        var missing = TestRoms.SuperMetroid(3);
        missing.MissingFromFs = true;
        var all = new[] { playable, noCore, missing };

        Assert.Equal(new[] { 1 }, RomFilter.Select(all, new HashSet<string>(), onlyPlayable: true, TestRoms.Cores()).Select(r => r.Id).ToArray());
        Assert.Equal(new[] { 1, 2 }, RomFilter.Select(all, new HashSet<string>(), onlyPlayable: false, TestRoms.Cores()).Select(r => r.Id).ToArray());
    }

    [Fact]
    public void Select_always_drops_roms_whose_files_are_missing()
    {
        // A game whose files are gone cannot be played anywhere, so it never belongs in the library.
        var missing = TestRoms.SuperMetroid();
        missing.MissingFromFs = true;

        Assert.Empty(RomFilter.Select(new[] { missing }, new HashSet<string>(), onlyPlayable: false, TestRoms.Cores()));
    }
}

public class GameLaunchInfoTests
{
    [Fact]
    public void For_builds_core_file_and_name_for_a_playable_rom()
    {
        var info = GameLaunchInfo.For(TestRoms.SuperMetroid(), TestRoms.Cores(), Array.Empty<RommFirmware>());

        Assert.Equal(new GameLaunchInfo("Super Metroid", "snes9x", false, "Super Metroid (USA, Europe).sfc", null), info);
    }

    [Fact]
    public void For_includes_the_selected_bios()
    {
        var rom = TestRoms.SuperMetroid();
        rom.PlatformSlug = "psp";
        var firmware = new[] { new RommFirmware { Id = 3, FileName = "ppge_atlas.zim", IsVerified = true } };

        var info = GameLaunchInfo.For(rom, TestRoms.Cores(), firmware)!;

        Assert.Equal("ppsspp", info.Core);
        Assert.True(info.Threads);
        Assert.Equal("ppge_atlas.zim", info.BiosFileName);
    }

    [Fact]
    public void For_returns_null_when_the_rom_cannot_run_in_the_browser()
    {
        var rom = TestRoms.SuperMetroid();
        rom.PlatformSlug = "switch";

        Assert.Null(GameLaunchInfo.For(rom, TestRoms.Cores(), Array.Empty<RommFirmware>()));
    }

    [Fact]
    public void Launch_info_json_uses_the_names_the_player_page_reads()
    {
        var json = JsonSerializer.Serialize(new GameLaunchInfo("Super Metroid", "snes9x", false, "sm.sfc", "bios.bin"));

        Assert.Equal("{\"name\":\"Super Metroid\",\"core\":\"snes9x\",\"threads\":false,\"fileName\":\"sm.sfc\",\"biosFileName\":\"bios.bin\"}", json);
    }

    [Fact]
    public void StateFileName_is_unique_per_save_and_safe_for_romm()
    {
        var at = new DateTimeOffset(2026, 12, 8, 9, 15, 0, TimeSpan.Zero);

        Assert.Equal("Super Metroid (USA, Europe) [jellyfin 20261208-091500].state", GameLaunchInfo.StateFileName(TestRoms.SuperMetroid(), at));
    }

    [Fact]
    public void StateFileName_strips_path_characters_from_the_rom_name()
    {
        var rom = TestRoms.SuperMetroid();
        rom.FsNameNoExt = "../AC/DC: Live";

        var name = GameLaunchInfo.StateFileName(rom, new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

        Assert.Equal("-AC-DC - Live [jellyfin 20260102-030405].state", name);
        Assert.DoesNotContain('/', name);
    }

    [Fact]
    public void StateFileName_uses_utc_time()
    {
        var pacific = new DateTimeOffset(2026, 12, 8, 1, 15, 0, TimeSpan.FromHours(-8));

        Assert.EndsWith("[jellyfin 20261208-091500].state", GameLaunchInfo.StateFileName(TestRoms.SuperMetroid(), pacific), StringComparison.Ordinal);
    }
}
