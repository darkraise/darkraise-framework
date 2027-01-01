using Darkraise.Imaging;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts;

// What the faces of one load share: the limits, the running budget and the parsed tables, so collection members that
// point at the same table hold one copy of it.
internal sealed class LoadContext(FontLimits limits, CancellationToken cancellationToken)
{
    private readonly Dictionary<(TableRecord Record, int GlyphCount), object?> _shared = [];
    private long _unpacked;

    public FontLimits Limits => limits;

    public CancellationToken CancellationToken => cancellationToken;

    public long Unpacked => _unpacked;

    public void Charge(long bytes, string structure)
    {
        if (bytes > limits.MaxDecompressedBytes - _unpacked)
        {
            throw new ImageLimitExceededException(
                $"The {structure} unpacks to {bytes} bytes with {_unpacked} already unpacked; the limit is "
                    + $"{limits.MaxDecompressedBytes}."
            );
        }

        _unpacked += bytes;
    }

    // `glyphCount` is for a table whose reading depends on how many glyphs the face declares.
    public T Share<T>(TableRecord record, Func<T> parse, int glyphCount = 0)
        where T : class?
    {
        if (_shared.TryGetValue((record, glyphCount), out object? known))
        {
            return (T)known!;
        }

        T parsed = parse();
        _shared.Add((record, glyphCount), parsed);
        return parsed;
    }
}
