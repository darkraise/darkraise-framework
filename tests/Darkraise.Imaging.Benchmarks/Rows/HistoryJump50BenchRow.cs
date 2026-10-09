using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Benchmarks.Rows;

// FR-HIST-02: a 50-step backward history jump. AddGuideCommand is a zero-raster-cost structural
// command (touches only DocumentRevision.Guides), the cheapest way to mint N distinct, real history
// entries without paying for tile work the jump itself is not meant to measure.
public sealed class HistoryJump50BenchRow : BenchRow
{
    private readonly int _steps;

    public HistoryJump50BenchRow(int steps = 50)
    {
        _steps = steps;
    }

    public override string Id => "history.jump50";

    // Test-only proof of real work: set ONLY after Snapshot.Entries.Length was verified to equal
    // _steps, so a hard-coded-sample stub Measure() leaves this null.
    public int? EntriesBuilt { get; private set; }

    // Test-only proof the jump actually moved the cursor (not a no-op read of the already-current
    // entry): set from HistorySnapshot.CurrentIndex AFTER JumpToAsync returns.
    public int? CursorIndexAfterJump { get; private set; }

    public override BenchSample Measure()
    {
        EngineRuntime? engine = null;
        try
        {
            engine = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions());
            var doc = ReferenceDocumentFactory
                .CreateAsync(ReferenceDocumentKind.Canvas4x4Synthetic, engine)
                .GetAwaiter()
                .GetResult();

            for (int i = 0; i < _steps; i++)
            {
                var guide = new Guide(new GuideId((uint)i), GuideOrientation.Horizontal, i);
                var result = doc.ExecuteAsync(new AddGuideCommand(guide)).GetAwaiter().GetResult();
                if (!result.Succeeded)
                    throw new InvalidOperationException($"history.jump50: AddGuideCommand failed: {result.Failure?.Message}");
            }

            var entries = doc.History.Snapshot.Entries;
            if (entries.Length != _steps)
                throw new InvalidOperationException(
                    $"history.jump50: expected {_steps} history entries, built {entries.Length}."
                );
            EntriesBuilt = entries.Length;

            var targetId = entries[0].Id;
            var sw = Stopwatch.StartNew();
            var jump = doc.History.JumpToAsync(targetId).GetAwaiter().GetResult();
            sw.Stop();
            if (!jump.Succeeded)
                throw new InvalidOperationException($"history.jump50: JumpToAsync failed: {jump.Failure?.Message}");

            CursorIndexAfterJump = doc.History.Snapshot.CurrentIndex;
            return new BenchSample(sw.Elapsed.TotalMilliseconds, null, null, Samples: 1);
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
