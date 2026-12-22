using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Tiff;

// D3's mapping of a page's stored rows to its delivered format, with D5's alpha: integers scaled by rounding to
// nearest, WhiteIsZero inverted on the stored value, signed samples moved by their sign bit, integers above 16 bits
// and 24-bit floats widened to Float32, palettes looked up by libtiff's rule. A stored row arrives as TiffPredictor
// leaves it: samples of 16, 24 and 32 bits little-endian, every other depth packed most significant bit first. A
// planar page's row is one stored row of each plane, back to back. The conversions of floats follow the reference
// tool's (tools/conformance/tiff_reference.c), bit for bit.
internal sealed class TiffSampleRows
{
    private readonly Kind _kind;
    private readonly int _bits;
    private readonly int _samples;
    private readonly int[] _channels;
    private readonly int _colours;
    private readonly uint _signFlip;
    private readonly bool _invert;
    private readonly ulong _inMax;
    private readonly int _outBytes;
    private readonly byte[]? _scale8;
    private readonly ushort[]? _scale16;
    private readonly byte[]? _palette;
    private readonly bool _copy;
    private readonly bool _planar;

    public TiffSampleRows(TiffPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        _bits = page.BitsPerSample;
        _samples = page.SamplesPerPixel;
        _planar = page.Planar;
        Planes = _planar ? _samples : 1;
        SegmentRowBytes = (((long)page.SegmentWidth * (_planar ? 1 : _samples) * _bits) + 7) / 8;
        _invert = page.WhiteIsZero;
        _signFlip = page.SampleFormat == 2 ? 1u << (_bits - 1) : 0;
        _inMax = _bits == 32 ? uint.MaxValue : (1UL << _bits) - 1;
        _outBytes = page.Format.SampleType switch
        {
            SampleType.UInt8 => 1,
            SampleType.Float32 => 4,
            _ => 2,
        };
        switch (page.Model)
        {
            case TiffModel.Palette:
                _kind = Kind.Palette;
                _channels = [0];
                _palette = Palette(page.ColorMap!, _bits);
                break;
            case TiffModel.Cmyk:
                _channels = [0, 1, 2, 3];
                break;
            default:
                _colours = page.Colours;
                _channels =
                    page.AlphaSample >= 0
                        ? [.. Enumerable.Range(0, _colours), page.AlphaSample]
                        : [.. Enumerable.Range(0, _colours)];
                break;
        }

        if (page.Model != TiffModel.Palette)
        {
            _kind =
                page.SampleFormat == 3
                    ? (
                        _bits == 16 ? Kind.Half
                        : _bits == 24 ? Kind.Float24
                        : Kind.Float32
                    )
                : _bits > 16 ? Kind.IntegerFloat
                : Kind.Integer;
        }

        if (_kind == Kind.Integer && _bits != _outBytes * 8)
        {
            if (_outBytes == 1)
            {
                _scale8 = new byte[_inMax + 1];
                for (uint v = 0; v <= _inMax; v++)
                {
                    _scale8[v] = (byte)Scale(v, 255);
                }
            }
            else
            {
                _scale16 = new ushort[_inMax + 1];
                for (uint v = 0; v <= _inMax; v++)
                {
                    _scale16[v] = (ushort)Scale(v, 65535);
                }
            }
        }

        bool identity = _channels.Length == _samples && _channels.Select((s, c) => s == c).All(same => same);
        _copy =
            !_planar
            && _kind == Kind.Integer
            && _bits == _outBytes * 8
            && _signFlip == 0
            && (!_invert || _colours == 0)
            && identity
            && BitConverter.IsLittleEndian;
    }

    private enum Kind
    {
        Integer,
        IntegerFloat,
        Half,
        Float24,
        Float32,
        Palette,
    }

    // A stored row of one segment, a strip's or a tile's width, of one plane on a planar page, padded to a whole byte
    // as TIFF pads rows.
    public long SegmentRowBytes { get; }

    // The stored rows a row of pixels takes: one a plane.
    public int Planes { get; }

    // Converts the first width pixels of one segment's stored row (each plane's, on a planar page).
    public void Convert(ReadOnlySpan<byte> stored, Span<byte> output, int width)
    {
        if (_copy)
        {
            stored[..(width * _samples * _outBytes)].CopyTo(output);
            return;
        }

        if (_kind == Kind.Palette)
        {
            for (int x = 0; x < width; x++)
            {
                _palette.AsSpan((int)SampleOf(stored, x, 0) * 3, 3).CopyTo(output[(x * 3)..]);
            }

            return;
        }

        int o = 0;
        for (int x = 0; x < width; x++)
        {
            for (int c = 0; c < _channels.Length; c++)
            {
                uint v = SampleOf(stored, x, _channels[c]) ^ _signFlip;
                bool invert = _invert && c < _colours;
                switch (_kind)
                {
                    case Kind.Integer:
                        if (invert)
                        {
                            v = (uint)(_inMax - v);
                        }

                        if (_outBytes == 1)
                        {
                            output[o] = _scale8 is null ? (byte)v : _scale8[v];
                        }
                        else
                        {
                            ushort wide = _scale16 is null ? (ushort)v : _scale16[v];
                            MemoryMarshal.Write(output[o..], in wide);
                        }

                        break;
                    case Kind.IntegerFloat:
                        if (invert)
                        {
                            v = (uint)(_inMax - v);
                        }

                        float scaled = (float)(v / (double)_inMax);
                        MemoryMarshal.Write(output[o..], in scaled);
                        break;
                    case Kind.Half:
                        if (invert)
                        {
                            v = SingleToHalf(1f - BitConverter.UInt32BitsToSingle(HalfToSingle(v)));
                        }

                        ushort half = (ushort)v;
                        MemoryMarshal.Write(output[o..], in half);
                        break;
                    default:
                        uint bits = _kind == Kind.Float24 ? Fp24ToSingle(v) : v;
                        if (invert)
                        {
                            bits = BitConverter.SingleToUInt32Bits(1f - BitConverter.UInt32BitsToSingle(bits));
                        }

                        MemoryMarshal.Write(output[o..], in bits);
                        break;
                }

                o += _outBytes;
            }
        }
    }

    // libtiff's rule: the high byte of each entry, or the entry itself when every entry is below 256.
    private static byte[] Palette(ushort[] map, int bits)
    {
        int entries = 1 << bits;
        bool wide = map.Any(entry => entry >= 256);
        byte[] rgb = new byte[entries * 3];
        for (int i = 0; i < entries; i++)
        {
            for (int c = 0; c < 3; c++)
            {
                ushort entry = map[(c * entries) + i];
                rgb[(i * 3) + c] = (byte)(wide ? entry >> 8 : entry & 0xFF);
            }
        }

        return rgb;
    }

    private uint Scale(uint v, ulong outMax) => (uint)(((v * outMax) + (_inMax / 2)) / _inMax);

    private uint SampleOf(ReadOnlySpan<byte> stored, int x, int sample) =>
        _planar ? Sample(stored[(int)(sample * SegmentRowBytes)..], x) : Sample(stored, ((long)x * _samples) + sample);

    private uint Sample(ReadOnlySpan<byte> row, long index)
    {
        switch (_bits)
        {
            case 8:
                return row[(int)index];
            case 16:
                return BinaryPrimitives.ReadUInt16LittleEndian(row[(int)(index * 2)..]);
            case 24:
                int at = (int)(index * 3);
                return row[at] | ((uint)row[at + 1] << 8) | ((uint)row[at + 2] << 16);
            case 32:
                return BinaryPrimitives.ReadUInt32LittleEndian(row[(int)(index * 4)..]);
        }

        long bit = index * _bits;
        int first = (int)(bit >> 3);
        int skip = (int)(bit & 7);
        int bytes = (skip + _bits + 7) >> 3;
        ulong window = 0;
        for (int k = 0; k < bytes; k++)
        {
            window = (window << 8) | row[first + k];
        }

        return (uint)(window >> ((bytes * 8) - skip - _bits)) & (uint)((1UL << _bits) - 1);
    }

    private static uint HalfToSingle(uint h)
    {
        uint sign = (h >> 15) & 1;
        uint exponent = (h >> 10) & 0x1F;
        uint mantissa = h & 0x3FF;
        if (exponent == 0)
        {
            if (mantissa == 0)
            {
                return sign << 31;
            }

            int e = 1;
            while ((mantissa & 0x400) == 0)
            {
                mantissa <<= 1;
                e--;
            }

            return (sign << 31) | ((uint)(e - 15 + 127) << 23) | ((mantissa & 0x3FF) << 13);
        }

        return exponent == 31
            ? (sign << 31) | 0x7F800000 | (mantissa << 13)
            : (sign << 31) | ((exponent - 15 + 127) << 23) | (mantissa << 13);
    }

    // The 24-bit float of TIFF Technical Note 3 and DNG: a sign, a 7-bit exponent of bias 63 and a 16-bit mantissa.
    private static uint Fp24ToSingle(uint v)
    {
        uint sign = (v >> 23) & 1;
        uint exponent = (v >> 16) & 0x7F;
        uint mantissa = v & 0xFFFF;
        if (exponent == 0)
        {
            if (mantissa == 0)
            {
                return sign << 31;
            }

            int e = 1;
            while ((mantissa & 0x10000) == 0)
            {
                mantissa <<= 1;
                e--;
            }

            return (sign << 31) | ((uint)(e - 63 + 127) << 23) | ((mantissa & 0xFFFF) << 7);
        }

        return exponent == 127
            ? (sign << 31) | 0x7F800000 | (mantissa << 7)
            : (sign << 31) | ((exponent - 63 + 127) << 23) | (mantissa << 7);
    }

    // Rounds to the nearest half, ties to even; a NaN keeps only its sign and the quiet bit.
    private static uint SingleToHalf(float f)
    {
        uint x = BitConverter.SingleToUInt32Bits(f);
        uint sign = (x >> 16) & 0x8000;
        int biased = (int)((x >> 23) & 0xFF);
        uint mantissa = x & 0x7FFFFF;
        if (biased == 0xFF)
        {
            return sign | 0x7C00 | (mantissa != 0 ? 0x200u : 0);
        }

        int exponent = biased - 127 + 15;
        if (exponent >= 31)
        {
            return sign | 0x7C00;
        }

        uint half;
        uint rest;
        uint middle;
        if (exponent <= 0)
        {
            if (exponent < -10)
            {
                return sign;
            }

            mantissa |= 0x800000;
            int shift = 14 - exponent;
            half = mantissa >> shift;
            rest = mantissa & ((1u << shift) - 1);
            middle = 1u << (shift - 1);
            return sign | (rest > middle || (rest == middle && (half & 1) != 0) ? half + 1 : half);
        }

        half = sign | ((uint)exponent << 10) | (mantissa >> 13);
        rest = mantissa & 0x1FFF;
        middle = 0x1000;
        return rest > middle || (rest == middle && (half & 1) != 0) ? half + 1 : half;
    }
}
