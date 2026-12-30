namespace Bit.Seeder.Progress;

/// <summary>
/// Batches <see cref="PhaseAdvancedEvent"/> for a sequential loop. Not thread-safe: a parallel loop counts per
/// thread and reports the event itself.
/// </summary>
internal sealed class ProgressTicker
{
    private readonly IProgress<ProgressEvent>? _progress;
    private readonly string _phase;
    private readonly int _batchSize;
    private int _pending;

    internal ProgressTicker(IProgress<ProgressEvent>? progress, string phase, int total)
    {
        _progress = progress;
        _phase = phase;
        _batchSize = Math.Max(1, total / 100);
    }

    internal void Tick()
    {
        if (_progress is null)
        {
            return;
        }

        _pending++;
        if (_pending >= _batchSize)
        {
            _progress.Report(new PhaseAdvancedEvent(_phase, _pending));
            _pending = 0;
        }
    }

    internal void Flush()
    {
        if (_progress is null || _pending <= 0)
        {
            return;
        }

        _progress.Report(new PhaseAdvancedEvent(_phase, _pending));
        _pending = 0;
    }
}
