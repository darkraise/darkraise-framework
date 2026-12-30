// Origin: https://www.libraw.org LibRaw/src/decoders/fuji_compressed.cpp (parse_fuji_compressed_header, fuji_compressed_load_raw)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2016-2019 Alexey Danilchenko and 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// A compressed RAF stream: a header, the sizes of its stripes and, when it is lossy, a step for each stripe and group of six
/// rows. A stripe is <see cref="StripeWidth"/> columns of the whole height and is coded on its own.
/// </summary>
internal sealed class FujifilmCompressed
{
    /// <summary>The columns of a stripe; the last one may be narrower.</summary>
    public const int StripeWidth = 768;

    /// <summary>The rows coded together.</summary>
    public const int RowsPerGroup = 6;

    private const int HeaderBytes = 16;
    private const int Unit = 16;

    private readonly (long Start, long Length)[] _stripes;
    private readonly byte[] _steps;
    private readonly int _stepsPerStripe;

    private FujifilmCompressed(
        bool isLossless,
        bool isXTrans,
        int bits,
        int groups,
        (long Start, long Length)[] stripes,
        byte[] steps
    )
    {
        IsLossless = isLossless;
        IsXTrans = isXTrans;
        Bits = bits;
        Groups = groups;
        _stripes = stripes;
        _steps = steps;
        _stepsPerStripe = steps.Length / stripes.Length;
    }

    public bool IsLossless { get; }

    public bool IsXTrans { get; }

    /// <summary>The bits of a sample: 12, 14 or 16.</summary>
    public int Bits { get; }

    /// <summary>The groups of <see cref="RowsPerGroup"/> rows.</summary>
    public int Groups { get; }

    /// <summary>Fills the frame, its stripes on the context's workers.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The stream, from its header on.</param>
    /// <param name="mosaic">The pattern from the frame's corner.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The stream is damaged or not that of the frame.</exception>
    /// <exception cref="ImageLimitExceededException">The stream or the memory of the decode passes a limit.</exception>
    public static void Decode(IByteSource source, RawStream stream, RawMosaic mosaic, RawFrame frame, RawDecodeContext context)
    {
        FujifilmCompressed file = Read(source, stream, frame, context);
        int period = file.IsXTrans ? 6 : 2;
        if ((mosaic.Columns, mosaic.Rows) != (period, period))
            throw new MalformedFileException("The compressed RAF stream is of another sensor than its file states.");

        long each = FujifilmCompressedStripe.HeldBytes(file);
        int workers = context.WorkersBeside(frame, file._steps.Length, each, file._stripes.Length);
        var stripes = new FujifilmCompressedStripe[workers];
        try
        {
            for (int i = 0; i < stripes.Length; i++)
                stripes[i] = new FujifilmCompressedStripe(file, source, mosaic, frame);

            var runner = new BandRunner(file._stripes.Length, context.CancellationToken);
            runner.Run(stripes, (stripe, index) => stripe.Decode(index, runner), (_, _) => { });
        }
        finally
        {
            foreach (FujifilmCompressedStripe? stripe in stripes)
                stripe?.Dispose();
        }
    }

    /// <summary>The bytes of a stripe, inside the file.</summary>
    public (long Start, long Length) Stripe(int index) => _stripes[index];

    /// <summary>Half the distance of the levels a group of a stripe is coded in, 0 when it is lossless.</summary>
    public int Step(int stripe, int group) => IsLossless ? 0 : _steps[stripe * _stepsPerStripe + group];

    private static FujifilmCompressed Read(IByteSource source, RawStream stream, RawFrame frame, RawDecodeContext context)
    {
        const int Signature = 0x4953;
        const int XTrans = 16;
        if (stream.Length > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The raw samples take {stream.Length} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        Span<byte> header = stackalloc byte[HeaderBytes];
        ReadExactly(source, stream, 0, header);
        int type = header[3];
        int bits = header[4];
        int height = BinaryPrimitives.ReadUInt16BigEndian(header[5..]);
        int roundedWidth = BinaryPrimitives.ReadUInt16BigEndian(header[7..]);
        int width = BinaryPrimitives.ReadUInt16BigEndian(header[9..]);
        int stripeWidth = BinaryPrimitives.ReadUInt16BigEndian(header[11..]);
        int count = header[13];
        int groups = BinaryPrimitives.ReadUInt16BigEndian(header[14..]);
        if (
            BinaryPrimitives.ReadUInt16BigEndian(header) != Signature
            || header[2] > 1
            || type is not (0 or XTrans)
            || bits is not (12 or 14 or 16)
            || stripeWidth != StripeWidth
        )
        {
            throw new MalformedFileException("The RAF's samples do not start with the header of a compressed stream.");
        }

        if (
            count is 0 or > 16
            || roundedWidth != count * StripeWidth
            || width % 24 != 0
            || roundedWidth - width is < 0 or >= StripeWidth
            || groups == 0
            || height != groups * RowsPerGroup
        )
        {
            throw new MalformedFileException($"The compressed RAF stream states {width}x{height} samples in {count} stripes.");
        }

        if ((width, height) != (frame.Width, frame.Height))
        {
            throw new MalformedFileException(
                $"The compressed RAF stream holds {width}x{height} samples, its file states {frame.Width}x{frame.Height}."
            );
        }

        bool isLossless = header[2] == 1;
        Span<byte> sizes = stackalloc byte[count * sizeof(uint)];
        ReadExactly(source, stream, HeaderBytes, sizes);
        long place = HeaderBytes + Rounded(sizes.Length);
        byte[] steps = isLossless ? [] : CodecBuffers.Allocate(count * Rounded(groups));
        ReadExactly(source, stream, place, steps);
        place += steps.Length;

        var stripes = new (long Start, long Length)[count];
        for (int i = 0; i < count; i++)
        {
            long length = BinaryPrimitives.ReadUInt32BigEndian(sizes[(i * sizeof(uint))..]);
            if (length == 0 || place >= stream.Length)
                throw new MalformedFileException($"Stripe {i} of the compressed RAF stream is not in the file.");

            stripes[i] = (stream.Offset + place, Math.Min(length, stream.Length - place));
            place += length;
        }

        return new FujifilmCompressed(isLossless, type == XTrans, bits, groups, stripes, steps);
    }

    private static int Rounded(int bytes) => (bytes + Unit - 1) / Unit * Unit;

    private static void ReadExactly(IByteSource source, RawStream stream, long place, Span<byte> bytes)
    {
        if (place + bytes.Length > stream.Length || source.ReadAt(stream.Offset + place, bytes) != bytes.Length)
            throw new MalformedFileException("The compressed RAF stream ends inside its tables.");
    }
}
