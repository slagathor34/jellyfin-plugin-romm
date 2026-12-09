using System;
using System.Collections.Generic;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Emulation;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class EmulatorSelectorTests
{
    [Fact]
    public void SelectCore_returns_the_preferred_core_first_in_rommss_list()
    {
        Assert.Equal("fceumm", EmulatorSelector.SelectCore("nes", TestRoms.Cores()));
        Assert.Equal("snes9x", EmulatorSelector.SelectCore("snes", TestRoms.Cores()));
    }

    [Fact]
    public void SelectCore_matches_platform_slug_case_insensitively()
    {
        Assert.Equal("snes9x", EmulatorSelector.SelectCore("SNES", TestRoms.Cores()));
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("broken")]
    [InlineData("")]
    public void SelectCore_returns_null_when_no_browser_core_exists(string slug)
    {
        Assert.Null(EmulatorSelector.SelectCore(slug, TestRoms.Cores()));
    }

    [Theory]
    [InlineData("ppsspp", true)]
    [InlineData("dosbox_pure", true)]
    [InlineData("azahar", true)]
    [InlineData("snes9x", false)]
    [InlineData("fceumm", false)]
    public void RequiresThreads_matches_rommss_threaded_core_list(string core, bool expected)
    {
        Assert.Equal(expected, EmulatorSelector.RequiresThreads(core));
    }

    [Fact]
    public void GameFileName_uses_the_inner_file_for_a_folder_with_one_file()
    {
        var rom = TestRoms.SuperMetroid();
        rom.FsName = "Super Metroid";
        rom.HasNestedSingleFile = true;

        Assert.Equal("Super Metroid (USA, Europe).sfc", EmulatorSelector.GameFileName(rom));
    }

    [Fact]
    public void GameFileName_uses_the_rom_name_for_single_files_and_multi_file_roms()
    {
        var single = TestRoms.SuperMetroid();
        Assert.Equal("Super Metroid (USA, Europe).sfc", EmulatorSelector.GameFileName(single));

        var multi = TestRoms.SuperMetroid();
        multi.FsName = "Final Fantasy VII (USA)";
        multi.HasNestedSingleFile = false;
        multi.Files = new List<RommRomFile> { new() { Id = 1, FileName = "Disc 1.chd" }, new() { Id = 2, FileName = "Disc 2.chd" } };
        Assert.Equal("Final Fantasy VII (USA)", EmulatorSelector.GameFileName(multi));
    }

    [Fact]
    public void SelectBios_prefers_a_verified_file_over_a_lower_id()
    {
        var bios = EmulatorSelector.SelectBios(new[]
        {
            new RommFirmware { Id = 1, FileName = "unknown.bin", IsVerified = false },
            new RommFirmware { Id = 9, FileName = "scph5501.bin", IsVerified = true },
        });

        Assert.Equal("scph5501.bin", bios!.FileName);
    }

    [Fact]
    public void SelectBios_falls_back_to_the_lowest_id_when_none_verified()
    {
        var bios = EmulatorSelector.SelectBios(new[]
        {
            new RommFirmware { Id = 5, FileName = "b.bin" },
            new RommFirmware { Id = 2, FileName = "a.bin" },
        });

        Assert.Equal(2, bios!.Id);
    }

    [Fact]
    public void SelectBios_returns_null_without_firmware()
    {
        Assert.Null(EmulatorSelector.SelectBios(Array.Empty<RommFirmware>()));
    }

    [Fact]
    public void IsPlayable_requires_a_core_and_files_on_disk()
    {
        var cores = TestRoms.Cores();

        Assert.True(EmulatorSelector.IsPlayable(TestRoms.SuperMetroid(), cores));

        var missing = TestRoms.SuperMetroid();
        missing.MissingFromFs = true;
        Assert.False(EmulatorSelector.IsPlayable(missing, cores));

        var switchGame = TestRoms.SuperMetroid();
        switchGame.PlatformSlug = "switch";
        Assert.False(EmulatorSelector.IsPlayable(switchGame, cores));
    }
}
