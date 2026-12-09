using Darkraise.Jobs.Storage;

namespace Darkraise.Data.Testing.Jobs;

/// <summary>
/// What a case of <see cref="JobStorageContract"/> runs against: a store, a way to open another store on the same
/// medium and clock, the clock both read, and the smallest step of time the store keeps.
/// </summary>
/// <param name="Store">The store under test, empty when the case starts.</param>
/// <param name="OpenAnother">Opens a new store over the same jobs and the same clock.</param>
/// <param name="UtcNow">The instant on the stores' clock.</param>
/// <param name="Advance">Moves the stores' clock forward.</param>
/// <param name="Resolution">The smallest difference between two times that the store keeps.</param>
public sealed record JobStoreHarness(
    IJobStorage Store,
    Func<IJobStorage> OpenAnother,
    Func<DateTime> UtcNow,
    Action<TimeSpan> Advance,
    TimeSpan Resolution
);
