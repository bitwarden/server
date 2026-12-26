namespace Bit.Seeder.Progress;

/// <summary>
/// Progress of one named phase of a seeding run, reported through <see cref="IProgress{T}"/>.
/// </summary>
public abstract record ProgressEvent(string Phase);

/// <summary>
/// A phase began. A null <paramref name="Total"/> means the amount of work is unknown.
/// </summary>
public sealed record PhaseStartedEvent(string Phase, int? Total) : ProgressEvent(Phase);

/// <summary>
/// More items finished. <paramref name="Delta"/> is an increment, not a running total.
/// </summary>
public sealed record PhaseAdvancedEvent(string Phase, int Delta) : ProgressEvent(Phase);

/// <summary>
/// The last event of a phase.
/// </summary>
public sealed record PhaseCompletedEvent(string Phase) : ProgressEvent(Phase);
