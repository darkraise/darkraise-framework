using Darkraise.Imaging;

namespace Darkraise.Text.Fonts;

// The glyph work one caller's run of metric reads may spend in all (shaping's MaxMetricWork), on top of each glyph's own
// MaxGlyphWork: every read charges a unit, and a read that outlines a glyph charges that glyph's work too.
internal sealed class MetricWork(long maxWork, CancellationToken cancellationToken)
{
    private const int UnitsPerTokenCheck = 4_096;

    private long _nextCheck;

    public CancellationToken CancellationToken => cancellationToken;

    public long Done { get; private set; }

    public void Charge(long units)
    {
        if (units > maxWork - Done)
        {
            throw new ImageLimitExceededException($"Reading the glyph metrics takes more than {maxWork} steps.");
        }

        Done += units;
        if (Done >= _nextCheck)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _nextCheck = Done + UnitsPerTokenCheck;
        }
    }
}
