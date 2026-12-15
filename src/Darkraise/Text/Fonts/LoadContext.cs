using Darkraise.Imaging;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts;

// What the faces of one load share: the limits, the running budget and the parsed tables, so collection members that
// point at the same table hold one copy of it.
internal sealed class LoadContext(FontLimits limits, CancellationToken cancellationToken)
{
    private readonly Dictionary<TableRecord, object> _shared = [];
    private long _unpacked;

    public FontLimits Limits => limits;

    public CancellationToken CancellationToken => cancellationToken;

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

    public T Share<T>(TableRecord record, Func<T> parse)
        where T : class
    {
        if (_shared.TryGetValue(record, out object? known))
        {
            return (T)known;
        }

        T parsed = parse();
        _shared.Add(record, parsed);
        return parsed;
    }
}
