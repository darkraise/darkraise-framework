using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>What every stage of one decode shares. Safe to read from several threads.</summary>
/// <param name="Limits">The caller's limits; a stage checks a declared size against them before it allocates.</param>
/// <param name="Workers">
/// The most threads a stage may use, at least 1. A stage's output never depends on it. The calling thread rents the buffers
/// of every worker before it starts them, so that the limits refuse first and a test can count what was asked for.
/// </param>
/// <param name="CancellationToken">Checked at least once per row, segment, tile or directory.</param>
internal sealed record RawDecodeContext(DecodeLimits Limits, int Workers, CancellationToken CancellationToken)
{
    public static RawDecodeContext Create(DecodeLimits limits, CancellationToken cancellationToken) =>
        new(limits, Math.Min(Environment.ProcessorCount, 8), cancellationToken);
}
