using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>The output of an LZMA stream without a header of its own.</summary>
internal sealed class LzmaStream : DecodingStream
{
    private readonly ByteFeed _feed;
    private readonly SlidingWindow _window;
    private readonly LzmaDecoder _decoder;
    private long _left;
    private bool _isEnded;

    /// <param name="input">The compressed bytes.</param>
    /// <param name="properties">The five bytes that describe the stream.</param>
    /// <param name="length">How many bytes come out; null when an end mark tells.</param>
    /// <param name="maxWindow">The most memory for the dictionary.</param>
    internal LzmaStream(Stream input, ReadOnlySpan<byte> properties, long? length, long maxWindow)
    {
        if (properties.Length < 5)
            throw new MalformedFileException("The LZMA properties are too short.");
        long dictionary = Math.Max(BitConverter.ToUInt32(properties[1..5]), 1u << 12);
        _window = new SlidingWindow(CompressionLimits.Window(Math.Min(dictionary, length ?? long.MaxValue), maxWindow));
        _decoder = new LzmaDecoder(_window);
        _decoder.SetProperties(properties[0]);
        _decoder.ResetState();
        _feed = new ByteFeed(input);
        _decoder.StartRange(_feed);
        _left = length ?? long.MaxValue;
    }

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
            return 0;
        while (_window.Pending == 0)
        {
            if (_isEnded || _left == 0)
                return 0;
            _left -= _decoder.Decode(_feed, Math.Min(_left, 1 << 16));
            _isEnded = _decoder.IsEnded;
            if (_isEnded && _left is > 0 and < (long.MaxValue >> 1))
                throw new MalformedFileException("The LZMA data ends before its declared length.");
        }

        return _window.Take(buffer);
    }
}
