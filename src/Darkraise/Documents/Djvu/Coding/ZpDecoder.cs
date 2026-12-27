// Ported from djvu-rs 0.43.0 (crate djvu-zp), MIT License, Copyright (c) 2026 Lev Matyushkin.

using System.Numerics;

namespace Darkraise.Documents.Djvu.Coding;

/// <summary>
/// The ZP coder, the arithmetic coder that everything packed in DjVu files goes through. Behind the end of the data it reads
/// ones, as every encoder leaves them out.
/// </summary>
internal ref struct ZpDecoder
{
    // How many bytes may be made up; the end of the real data needs a few.
    private const int MaxMissing = 16;

    private readonly ReadOnlySpan<byte> _data;
    private int _next;
    private uint _width;
    private uint _code;
    private uint _fence;
    private uint _buffer;
    private int _buffered;

    internal ZpDecoder(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
            throw DjvuFile.Damaged("a part of it is too short");
        _data = data;
        _code = (uint)((data[0] << 8) | data[1]);
        _next = 2;
        Refill();
        _fence = Math.Min(_code, 0x7FFF);
    }

    /// <summary>Whether far more was read than there is, so that the rest is not worth reading.</summary>
    internal readonly bool IsPastEnd => _next - _data.Length > MaxMissing;

    /// <summary>Reads a bit whose state is kept, and changes the state.</summary>
    internal bool Read(scoped ref byte state)
    {
        int old = state;
        uint z = _width + ZpTables.Step[old];
        if (z <= _fence)
        {
            _width = z;
            return (old & 1) != 0;
        }

        z = Math.Min(z, 0x6000 + ((_width + z) >> 2));
        if (z > _code)
        {
            state = ZpTables.AfterUnlikely[old];
            TakeUnlikely(z);
            return (old & 1) == 0;
        }

        if (_width >= ZpTables.Limit[old])
            state = ZpTables.AfterLikely[old];
        TakeLikely(z);
        return (old & 1) != 0;
    }

    /// <summary>Reads a bit that is as likely as the other.</summary>
    internal bool ReadEven() => Pass(0x8000 + (_width >> 1));

    /// <summary>Reads a bit of the wavelet pictures, which split the width at another place.</summary>
    internal bool ReadEvenOfWavelets() => Pass(0x8000 + (3 * _width / 8));

    private bool Pass(uint z)
    {
        if (z > _code)
        {
            TakeUnlikely(z);
            return true;
        }

        TakeLikely(z);
        return false;
    }

    private void TakeLikely(uint z)
    {
        _buffered--;
        _width = (z << 1) & 0xFFFF;
        _code = ((_code << 1) | ((_buffer >> _buffered) & 1)) & 0xFFFF;
        if (_buffered < 16)
            Refill();
        _fence = Math.Min(_code, 0x7FFF);
    }

    private void TakeUnlikely(uint z)
    {
        uint rest = 0x10000 - z;
        _width = (_width + rest) & 0xFFFF;
        _code = (_code + rest) & 0xFFFF;
        int shift = BitOperations.LeadingZeroCount(~(_width << 16));
        _buffered -= shift;
        _width = (_width << shift) & 0xFFFF;
        _code = ((_code << shift) | ((_buffer >> _buffered) & ((1u << shift) - 1))) & 0xFFFF;
        if (_buffered < 16)
            Refill();
        _fence = Math.Min(_code, 0x7FFF);
    }

    private void Refill()
    {
        while (_buffered <= 24)
        {
            _buffer = (_buffer << 8) | (_next < _data.Length ? _data[_next] : 0xFFu);
            _next++;
            _buffered += 8;
        }
    }
}
