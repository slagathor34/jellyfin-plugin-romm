using System;
using System.Collections.Generic;
using Jellyfin.Plugin.RomM.Tasks;
using Xunit;

namespace Jellyfin.Plugin.RomM.Tests;

public class ScaledProgressTests
{
    private readonly List<double> _seen = new();

    private ScaledProgress Create(double start = 20, double end = 90, double minStep = 0.1)
        => new(new Recorder(_seen), start, end, minStep);

    [Fact]
    public void Maps_the_fraction_onto_the_task_slice()
    {
        var progress = Create();

        progress.Report(0);
        progress.Report(0.5);
        progress.Report(1);

        Assert.Equal(new[] { 20.0, 55.0, 90.0 }, _seen);
    }

    [Fact]
    public void Drops_changes_smaller_than_the_minimum_step()
    {
        var progress = Create(start: 20, end: 90, minStep: 0.1);

        // 12,202 games: one game moves the bar ~0.0057 points, so most per-game reports are held back.
        for (var game = 1; game <= 100; game++)
        {
            progress.Report(game / 12202.0);
        }

        // About one forward per 18 games (0.1 / 0.0057), so 6 for the first 100 (computed, not guessed).
        Assert.Equal(6, _seen.Count);
        Assert.All(_seen, v => Assert.InRange(v, 20.0, 21.0));
        for (var i = 1; i < _seen.Count; i++)
        {
            Assert.True(_seen[i] - _seen[i - 1] >= 0.1, "forwarded values are at least one step apart");
        }
    }

    [Fact]
    public void Always_forwards_the_end_of_the_slice()
    {
        var progress = Create(minStep: 5);

        progress.Report(0.99);
        progress.Report(1);

        Assert.Equal(90.0, _seen[^1]);
    }

    [Fact]
    public void Forwards_the_end_only_once()
    {
        var progress = Create();

        progress.Report(1);
        progress.Report(1);
        progress.Report(2);

        Assert.Equal(new[] { 90.0 }, _seen);
    }

    [Fact]
    public void Never_moves_backwards_or_outside_the_slice()
    {
        var progress = Create();

        progress.Report(0.6);
        progress.Report(0.4);
        progress.Report(-1);
        progress.Report(3);

        Assert.Equal(new[] { 62.0, 90.0 }, _seen);
    }

    [Fact]
    public void Small_libraries_move_on_every_game()
    {
        var progress = Create();

        for (var game = 1; game <= 4; game++)
        {
            progress.Report(game / 4.0);
        }

        Assert.Equal(new[] { 37.5, 55.0, 72.5, 90.0 }, _seen);
    }

    private sealed class Recorder : IProgress<double>
    {
        private readonly List<double> _values;

        public Recorder(List<double> values) => _values = values;

        public void Report(double value) => _values.Add(value);
    }
}
