using System;

namespace Jellyfin.Plugin.RomM.Tasks;

/// <summary>
/// Maps a 0..1 fraction onto a slice of a task's 0..100 progress bar and forwards only meaningful
/// changes, so a 12,000-game sync moves the bar per game without flooding Jellyfin's dashboard.
/// </summary>
public sealed class ScaledProgress : IProgress<double>
{
    private readonly IProgress<double> _target;
    private readonly double _start;
    private readonly double _end;
    private readonly double _minStep;
    private double? _last;

    /// <summary>
    /// Initializes a new instance of the <see cref="ScaledProgress"/> class.
    /// </summary>
    /// <param name="target">The task's progress (0..100).</param>
    /// <param name="start">Percent at fraction 0.</param>
    /// <param name="end">Percent at fraction 1.</param>
    /// <param name="minStep">Smallest change in percent worth forwarding.</param>
    public ScaledProgress(IProgress<double> target, double start, double end, double minStep)
    {
        ArgumentNullException.ThrowIfNull(target);
        _target = target;
        _start = start;
        _end = end;
        _minStep = minStep;
    }

    /// <summary>Reports a fraction (0..1) of this slice.</summary>
    /// <param name="value">Fraction done.</param>
    public void Report(double value)
    {
        var fraction = Math.Clamp(value, 0, 1);
        var percent = _start + ((_end - _start) * fraction);

        // The end of the slice goes through exactly once; before it, only forward moves of at least one step
        // (a backwards move has a negative difference, so the step check drops it too).
        var isEnd = fraction >= 1;
        if (_last is double last && (isEnd ? percent <= last : percent - last < _minStep))
        {
            return;
        }

        _last = percent;
        _target.Report(percent);
    }
}
