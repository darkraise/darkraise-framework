using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>The output of an LZMA2 stream: chunks that are stored, or LZMA data of a known size.</summary>
internal sealed class Lzma2Stream : DecodingStream
{
    private readonly ByteFeed _feed;
    private readonly SlidingWindow _window;
    private readonly LzmaDecoder _decoder;
    private int _left;
    private bool _isStored;
    private bool _needsDictionary = true;
    private bool _needsState = true;
    private bool _needsProperties = true;
    private bool _isEnded;

    internal Lzma2Stream(Stream input, byte property, long? length, long maxWindow)
    {
        if (property > 40)
            throw new MalformedFileException("The size of the LZMA2 dictionary is not valid.");
        long dictionary = property == 40 ? uint.MaxValue : (2L | ((uint)property & 1)) << ((property / 2) + 11);
        _window = new SlidingWindow(CompressionLimits.Window(Math.Min(dictionary, length ?? long.MaxValue), maxWindow));
        _decoder = new LzmaDecoder(_window);
        _feed = new ByteFeed(input);
    }

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
            return 0;
        while (_window.Pending == 0)
        {
            if (_left == 0 && !Start())
                return 0;
            if (_isStored)
            {
                Copy();
                continue;
            }

            _left -= _decoder.Decode(_feed, Math.Min(_left, 1 << 16));
            if (_decoder.IsEnded || (_left == 0 && !_decoder.IsClean))
                throw new MalformedFileException("A chunk of the LZMA2 data is damaged.");
        }

        return _window.Take(buffer);
    }

    private bool Start()
    {
        if (_isEnded)
            return false;
        int control = _feed.Next();
        if (control == 0)
        {
            _isEnded = true;
            return false;
        }

        _isStored = control < 0x80;
        int reset = _isStored ? 0 : (control >> 5) & 3;
        if (control == 1 || reset == 3)
        {
            _window.Reset();
            _decoder.ResetPosition();
            _needsDictionary = false;
        }

        if (_needsDictionary || (_isStored && control > 2))
            throw new MalformedFileException("The LZMA2 data starts a chunk as it must not.");
        _left = ((control & 0x1F) << 16) + (_feed.Next() << 8) + _feed.Next() + 1;
        if (_isStored)
        {
            _left = (_left - 1 & 0xFFFF) + 1;
            return true;
        }

        _feed.Next();
        _feed.Next();
        if (reset >= 2)
        {
            int properties = _feed.Next();
            if (properties >= 9 * 5 * 5 || (properties % 9) + (properties / 9 % 5) > 4)
                throw new MalformedFileException("The LZMA2 properties are not valid.");
            _decoder.SetProperties(properties);
            _needsProperties = false;
        }

        if (_needsProperties || (_needsState && reset == 0))
            throw new MalformedFileException("The LZMA2 data starts a chunk as it must not.");
        if (reset >= 1)
        {
            _decoder.ResetState();
            _needsState = false;
        }

        _decoder.StartRange(_feed);
        return true;
    }

    private void Copy()
    {
        if (_feed.IsAtEnd)
            throw ByteFeed.Truncated();
        int start = _window.Position,
            count = Math.Min(_window.LimitFor(_left) - start, Math.Min(_left, 1 << 16));
        for (int i = 0; i < count; i++)
            _window.Buffer[start + i] = _feed.Next();
        _window.Advance(start + count);
        _decoder.Skip(count);
        _left -= count;
    }
}
