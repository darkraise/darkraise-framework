using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts;

// The work one outline may cost, charged before each step, so nested and repeated parts of a small font stay bounded.
// `metric` is the run of metric reads the outline serves, if any, which is charged the same work.
internal sealed class GlyphWork(FontLimits limits, CancellationToken cancellationToken, MetricWork? metric = null)
{
    private const int UnitsPerTokenCheck = 4_096;

    private long _nextCheck;

    public FontLimits Limits => limits;

    public long Done { get; private set; }

    public static MalformedFileException Damaged(int glyphId, MalformedFileException cause) =>
        new($"Glyph {glyphId} is damaged: {cause.Message}", cause);

    // Makes room for `more` items after the first `used`, doubling so that adding one at a time stays cheap.
    public static void Reserve<T>(ref T[] buffer, int used, int more)
        where T : unmanaged
    {
        if (more <= buffer.Length - used)
        {
            return;
        }

        T[] larger = AllocationHook.Allocate<T>(Math.Max(2L * used, (long)used + more));
        buffer.AsSpan(0, used).CopyTo(larger);
        buffer = larger;
    }

    public void Charge(int units)
    {
        if (units > limits.MaxGlyphWork - Done)
        {
            throw new ImageLimitExceededException($"The glyph takes more than {limits.MaxGlyphWork} steps to outline.");
        }

        metric?.Charge(units);
        Done += units;
        if (Done >= _nextCheck)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _nextCheck = Done + UnitsPerTokenCheck;
        }
    }

    public void CheckPoints(long count)
    {
        if (count > limits.MaxPointsPerGlyph)
        {
            throw new ImageLimitExceededException($"The glyph has {count} points; the limit is {limits.MaxPointsPerGlyph}.");
        }
    }
}
