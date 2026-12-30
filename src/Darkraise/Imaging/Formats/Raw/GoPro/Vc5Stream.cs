// Origin: https://github.com/gopro/gpr (source/lib/vc5_decoder/decoder.c, syntax.c; vc5_common/codec.c, wavelet.c)
// Version: commit 446c736a38fb14f51343605c0780d347dc602f89, ported to C#.
// Licence: MIT, Copyright 2018 GoPro, Inc. (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.GoPro;

/// <summary>One subband of one component: where its coefficients lie and how they are stored.</summary>
/// <param name="Offset">Their first byte in the file.</param>
/// <param name="Length">Their bytes, a multiple of four.</param>
/// <param name="Quantization">What a highpass coefficient is multiplied by, at least 1. The lowpass band has none.</param>
/// <param name="Precision">The bits of a lowpass coefficient.</param>
internal readonly record struct Vc5Subband(long Offset, int Length, int Quantization, int Precision);

/// <summary>
/// The structure of a VC-5 image as GoPro's cameras write it: pairs of a 16-bit tag and a 16-bit value, big-endian, some of
/// them followed by a chunk of data. Reading it touches no coefficient, so what a stream claims is refused before anything is
/// allocated for it.
/// </summary>
internal sealed class Vc5Stream
{
    /// <summary>The components: the mean of the greens, red and blue less it, and the difference of the greens.</summary>
    public const int Components = 4;

    /// <summary>The wavelets of a component; the first one's inverse is the component.</summary>
    public const int Levels = 3;

    /// <summary>
    /// The subbands of a component: the lowpass band of the last wavelet, then the three highpass bands of each, the last
    /// wavelet's first.
    /// </summary>
    public const int Subbands = 1 + Levels * 3;

    // "VC-5".
    private const uint StartMarker = 0x5643_2D35;

    // A camera's stream has about 500.
    private const int MaxPairs = 4096;

    private const int LargeChunk = 0x2000;
    private const int AnyChunk = 0x6000;
    private const int ChunkType = 0xFF00;

    private readonly Vc5Subband[] _subbands = new Vc5Subband[Components * Subbands];
    private readonly bool[] _found = new bool[Components * Subbands];
    private readonly Dictionary<Tag, int> _header = [];
    private bool _headerIsOver;
    private bool _hasCoefficients;
    private int _component;
    private int _subband;
    private int _quantization;
    private int _precision = 16;
    private int _prescale;

    private Vc5Stream() { }

    private enum Tag
    {
        ComponentCount = 12,
        ImageWidth = 20,
        ImageHeight = 21,
        LowpassPrecision = 35,
        SubbandNumber = 48,
        Quantization = 53,
        ComponentNumber = 62,
        ImageFormat = 84,
        BitsPerComponent = 101,
        MaxBitsPerComponent = 102,
        PatternWidth = 106,
        PatternHeight = 107,
        ComponentsPerSample = 108,
        PrescaleShift = 109,
        LayerSection = 0x2600,
        Codeblock = 0x6000,
    }

    public Vc5Subband this[int component, int subband] => _subbands[component * Subbands + subband];

    /// <summary>Whether the encoder halved the wavelet's input twice, which its inverse then undoes.</summary>
    public bool IsPrescaled(int level) => Prescale(_prescale, level) != 0;

    /// <summary>Reads the structure up to the last subband; what comes after it is not looked at.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The stream's first byte.</param>
    /// <param name="length">The stream's bytes.</param>
    /// <param name="width">The picture's width, which the stream must state too.</param>
    /// <param name="height">The picture's height, likewise.</param>
    /// <param name="context">The decode; the token is checked at each pair.</param>
    /// <exception cref="MalformedFileException">The stream is damaged, lacks a subband, or is of another size.</exception>
    /// <exception cref="UnsupportedFormatException">The stream has a form GoPro's cameras do not write.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The stream is longer than MaxInputBytes, or has more pairs than any picture needs.
    /// </exception>
    public static Vc5Stream Read(IByteSource source, long offset, long length, int width, int height, RawDecodeContext context)
    {
        if (offset < 0 || length < 0 || offset > source.Length - length)
        {
            throw new MalformedFileException(
                $"The VC-5 stream, {length} bytes at {offset}, is not in the file of {source.Length} bytes."
            );
        }

        if (length > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The VC-5 stream takes {length} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        var stream = new Vc5Stream();
        long end = offset + length;
        long at = offset;
        if (Pair(source, ref at, end) != StartMarker)
            throw new MalformedFileException("The raw samples do not start as a VC-5 stream does.");

        for (int pairs = 0, left = Components * Subbands; left > 0; pairs++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (pairs == MaxPairs)
                throw new ImageLimitExceededException($"The VC-5 stream has more than {MaxPairs} tags.");

            uint pair = Pair(source, ref at, end);
            int tag = (short)(pair >> 16);
            if (stream.Apply(Math.Abs(tag), tag < 0, (int)(pair & 0xFFFF), ref at, end, width, height))
                left--;
        }

        return stream;
    }

    private static uint Pair(IByteSource source, ref long at, long end)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        if (end - at < bytes.Length || source.ReadAt(at, bytes) != bytes.Length)
            throw new MalformedFileException($"The VC-5 stream ends at {end}, before its last subband.");

        at += bytes.Length;
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }

    // The decoder must know a tag that is not optional. True when the pair was a subband.
    private bool Apply(int tag, bool isOptional, int value, ref long at, long end, int width, int height)
    {
        switch ((Tag)tag)
        {
            case Tag.ComponentCount
            or Tag.ImageWidth
            or Tag.ImageHeight
            or Tag.ImageFormat
            or Tag.PatternWidth
            or Tag.PatternHeight
            or Tag.ComponentsPerSample
            or Tag.MaxBitsPerComponent:
                if (_headerIsOver || !_header.TryAdd((Tag)tag, value))
                    throw new MalformedFileException($"The VC-5 stream states {(Tag)tag} twice or after its header.");
                return false;
        }

        _headerIsOver = true;
        switch ((Tag)tag)
        {
            case Tag.ComponentNumber:
                _component = value;
                break;
            case Tag.SubbandNumber:
                _subband = value;
                break;
            case Tag.Quantization:
                _quantization = value;
                break;
            case Tag.LowpassPrecision:
                if (value is < 8 or > 16)
                    throw new UnsupportedFormatException($"VC-5 lowpass coefficients of {value} bits are not read.");
                _precision = value;
                break;
            case Tag.BitsPerComponent:
                RequireBits(value);
                break;
            case Tag.PrescaleShift:
                SetPrescale(value);
                break;
            default:
                return ApplyChunk(tag, isOptional, value, ref at, end, width, height);
        }

        return false;
    }

    private bool ApplyChunk(int tag, bool isOptional, int value, ref long at, long end, int width, int height)
    {
        bool isLarge = (tag & LargeChunk) != 0;
        long bytes = 4L * (isLarge ? (tag & ~ChunkType) << 16 | value : value);
        if ((tag & ChunkType) == (int)Tag.Codeblock)
        {
            Skip(tag, bytes, ref at, end);
            AddSubband(at - bytes, (int)bytes, width, height);
            return true;
        }

        if (!isOptional || (tag & ChunkType) == (int)Tag.LayerSection)
            throw new UnsupportedFormatException($"VC-5 streams with the tag 0x{tag:X4} are not read.");

        // The other sections hold pairs that are read like any other; every other chunk holds what a picture does not need.
        bool isSection = (tag & AnyChunk) == LargeChunk;
        if ((tag & AnyChunk) != 0 && !isSection)
            Skip(tag, bytes, ref at, end);
        return false;
    }

    private static void Skip(int tag, long bytes, ref long at, long end)
    {
        if (bytes > end - at)
            throw new MalformedFileException($"The VC-5 chunk 0x{tag:X4} of {bytes} bytes does not fit into its stream.");
        at += bytes;
    }

    private void AddSubband(long offset, int length, int width, int height)
    {
        if (!_hasCoefficients)
            CheckHeader(width, height);
        _hasCoefficients = true;
        if (_component >= Components || _subband >= Subbands)
            throw new MalformedFileException($"The VC-5 stream has no place for subband {_subband} of component {_component}.");

        int index = _component * Subbands + _subband;
        if (_found[index])
            throw new MalformedFileException($"The VC-5 stream holds subband {_subband} of component {_component} twice.");
        if (length == 0)
            throw new MalformedFileException($"The VC-5 stream's subband {_subband} of component {_component} is empty.");
        if (_subband > 0 && _quantization is 0 or > short.MaxValue)
            throw new MalformedFileException($"A VC-5 subband cannot be quantized by {(short)_quantization}.");

        _found[index] = true;
        _subbands[index] = new Vc5Subband(offset, length, _quantization, _precision);
        if (++_subband == Subbands)
        {
            _subband = 0;
            _component++;
        }
    }

    private void CheckHeader(int width, int height)
    {
        const int RawFormat = 4;
        if (Stated(Tag.ImageWidth) != width || Stated(Tag.ImageHeight) != height)
        {
            throw new MalformedFileException(
                $"The VC-5 stream holds {Stated(Tag.ImageWidth)}x{Stated(Tag.ImageHeight)} samples, not the file's {width}x{height}."
            );
        }

        Require(Tag.ImageFormat, RawFormat);
        Require(Tag.PatternWidth, 2);
        Require(Tag.PatternHeight, 2);
        Require(Tag.ComponentsPerSample, 1);
        Require(Tag.ComponentCount, Components);
        RequireBits(Stated(Tag.MaxBitsPerComponent));
    }

    private int Stated(Tag tag) =>
        _header.TryGetValue(tag, out int value) ? value : throw new MalformedFileException($"The VC-5 stream states no {tag}.");

    private void Require(Tag tag, int expected)
    {
        if (Stated(tag) != expected)
            throw new UnsupportedFormatException($"VC-5 streams whose {tag} is {Stated(tag)} are not read, only {expected}.");
    }

    private static void RequireBits(int bits)
    {
        if (bits != Vc5Samples.ComponentBits)
            throw new UnsupportedFormatException($"VC-5 components of {bits} bits are not read, only of 12.");
    }

    private void SetPrescale(int value)
    {
        if (_hasCoefficients && value != _prescale)
            throw new UnsupportedFormatException("VC-5 components with prescales of their own are not read.");

        _prescale = value;
        for (int level = 0; level < Levels; level++)
        {
            if (Prescale(value, level) is 1 or 3)
                throw new UnsupportedFormatException($"A VC-5 prescale of {Prescale(value, level)} is not read.");
        }
    }

    private static int Prescale(int value, int level) => value >> (14 - 2 * level) & 3;
}
