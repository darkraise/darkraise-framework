using Darkraise.Imaging;

namespace Darkraise.Text.Fonts;

// The work one outline may cost, charged before each step, so nested and repeated parts of a small font stay bounded.
internal sealed class GlyphWork(FontLimits limits, CancellationToken cancellationToken)
{
    private const int UnitsPerTokenCheck = 4_096;

    private long _done;
    private long _nextCheck;

    public FontLimits Limits => limits;

    public void Charge(int units)
    {
        if (units > limits.MaxGlyphWork - _done)
        {
            throw new ImageLimitExceededException($"The glyph takes more than {limits.MaxGlyphWork} steps to outline.");
        }

        _done += units;
        if (_done >= _nextCheck)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _nextCheck = _done + UnitsPerTokenCheck;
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
