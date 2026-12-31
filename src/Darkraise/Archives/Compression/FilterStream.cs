namespace Darkraise.Archives.Compression;

/// <summary>Undoes a branch filter over a stream.</summary>
internal sealed class BranchStream(Stream input, BranchFilter filter) : DecodingStream
{
    private readonly byte[] _buffer = new byte[1 << 15];
    private int _start;
    private int _ready;
    private int _end;
    private bool _isEnded;

    public override int Read(Span<byte> buffer)
    {
        while (_start == _ready)
        {
            if (_isEnded)
                return 0;
            _buffer.AsSpan(_ready, _end - _ready).CopyTo(_buffer);
            _end -= _ready;
            _start = _ready = 0;
            while (_end < _buffer.Length && !_isEnded)
            {
                int read = input.Read(_buffer.AsSpan(_end));
                _isEnded = read == 0;
                _end += read;
            }

            int done = filter.Decode(_buffer.AsSpan(0, _end));
            // The last bytes are too few to hold a jump.
            _ready = _isEnded ? _end : done;
        }

        int count = Math.Min(buffer.Length, _ready - _start);
        _buffer.AsSpan(_start, count).CopyTo(buffer);
        _start += count;
        return count;
    }
}

/// <summary>Undoes a filter that stored each byte as the difference from one some places before.</summary>
internal sealed class DeltaStream(Stream input, int distance) : DecodingStream
{
    private readonly byte[] _last = new byte[distance];
    private int _place;

    public override int Read(Span<byte> buffer)
    {
        int count = input.Read(buffer);
        for (int i = 0; i < count; i++)
        {
            buffer[i] = _last[_place] += buffer[i];
            if (++_place == _last.Length)
                _place = 0;
        }

        return count;
    }
}
