using System.Buffers;
using System.Text.Unicode;

namespace Darkraise.Git.Staging;

// Judges UTF-8 validity of a byte stream fed in chunks: a sequence split across chunks is held until its end arrives.
internal sealed class Utf8Validator
{
    private readonly byte[] _pending = new byte[3];
    private int _pendingLength;
    private bool _invalid;

    public bool Append(ReadOnlySpan<byte> chunk)
    {
        if (_invalid)
            return false;
        if (_pendingLength > 0)
        {
            // A pending sequence needs at most 3 more bytes, so its completion is judged over pending + chunk[..3].
            Span<byte> joined = stackalloc byte[6];
            _pending.AsSpan(0, _pendingLength).CopyTo(joined);
            var taken = Math.Min(chunk.Length, 3);
            chunk[..taken].CopyTo(joined[_pendingLength..]);
            var consumed = Check(joined[..(_pendingLength + taken)]);
            if (_invalid)
                return false;
            var fromChunk = consumed - _pendingLength;
            if (fromChunk < 0)
            {
                // Still incomplete: the chunk was shorter than the sequence's remainder.
                joined[..(_pendingLength + taken)].CopyTo(_pending);
                _pendingLength += taken;
                return true;
            }
            _pendingLength = 0;
            chunk = chunk[fromChunk..];
        }

        var read = Check(chunk);
        if (_invalid)
            return false;
        chunk[read..].CopyTo(_pending);
        _pendingLength = chunk.Length - read;
        return true;
    }

    public bool Complete() => !_invalid && _pendingLength == 0;

    // Returns how many bytes form complete valid sequences; the rest is an incomplete tail of at most 3 bytes.
    private int Check(ReadOnlySpan<byte> source)
    {
        Span<char> scratch = stackalloc char[256];
        var total = 0;
        while (true)
        {
            var status = Utf8.ToUtf16(
                source[total..],
                scratch,
                out var read,
                out _,
                replaceInvalidSequences: false,
                isFinalBlock: false
            );
            total += read;
            switch (status)
            {
                case OperationStatus.Done:
                case OperationStatus.NeedMoreData:
                    return total;
                case OperationStatus.InvalidData:
                    _invalid = true;
                    return total;
            }
        }
    }
}
