// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/codec_aom.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Container;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// The shared HEIF layer's decoder for av01 items: each item's payload is one temporal unit, decoded at the operating
// point a1op selects; the first frame it shows, or that of the layer lsel selects, is the image, with its film grain when ApplyFilmGrain is set
// (aomCodecGetNextImage takes the first frame aom_codec_get_frame returns).
internal sealed class Av1ItemDecoder(bool applyFilmGrain) : IHeifCodedImageDecoder
{
    public YuvHeader ReadHeader(
        HeifItem item,
        ReadOnlyMemory<byte> data,
        ReadOnlyMemory<byte> configuration,
        IReadOnlyList<HeifPropertyAssociation> properties,
        HeifDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(properties);
        ArgumentNullException.ThrowIfNull(budget);
        CheckItem(item, configuration);
        var decoder = new Av1Decoder(AvifReader.OperatingPoint(properties))
        {
            Limits = budget.Limits,
            Layer = AvifReader.Layer(properties),
        };
        return Av1StreamDecoder.Header(decoder, data.Span, budget.Limits);
    }

    public YuvPlanes Decode(
        HeifItem item,
        ReadOnlyMemory<byte> data,
        ReadOnlyMemory<byte> configuration,
        IReadOnlyList<HeifPropertyAssociation> properties,
        HeifDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(properties);
        ArgumentNullException.ThrowIfNull(budget);
        CheckItem(item, configuration);
        var stream = new Av1StreamDecoder(
            AvifReader.OperatingPoint(properties),
            applyFilmGrain,
            budget,
            AvifReader.Layer(properties)
        );
        try
        {
            return stream.DecodeUnit(data, cancellationToken);
        }
        finally
        {
            stream.Finish();
        }
    }

    private static void CheckItem(HeifItem item, ReadOnlyMemory<byte> configuration)
    {
        if (item.Type != "av01")
        {
            throw new UnsupportedFormatException(
                $"item {item.Id} is of type '{item.Type}'; the AVIF codec decodes 'av01' items."
            );
        }

        AvifReader.ReadAv1C(configuration.Span);
    }
}

// One AV1 stream's temporal units (an item's payload, a track's samples) decoded into planes the call's budget holds.
// Each frame's working memory is charged before it is decoded and refunded once the unit is done, while the pictures
// the reference slots keep stay charged until Finish.
internal sealed class Av1StreamDecoder
{
    private readonly bool _applyFilmGrain;
    private readonly HeifDecodeBudget _budget;
    private readonly Av1Decoder _decoder;
    private long _unitCharged;
    private long _held;

    public Av1StreamDecoder(int operatingPoint, bool applyFilmGrain, HeifDecodeBudget budget, int? layer = null)
    {
        ArgumentNullException.ThrowIfNull(budget);
        _applyFilmGrain = applyFilmGrain;
        _budget = budget;
        _decoder = new Av1Decoder(operatingPoint)
        {
            Limits = budget.Limits,
            Charge = ChargeUnit,
            Layer = layer,
        };
    }

    // The header of a unit's first shown frame, from its frame headers alone.
    public static YuvHeader Header(Av1Decoder decoder, ReadOnlySpan<byte> unit, DecodeLimits limits)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        ArgumentNullException.ThrowIfNull(limits);
        (SequenceHeader sequence, int width, int height) =
            decoder.ReadFirstShown(unit) ?? throw new MalformedFileException("The AV1 payload shows no frame.");
        limits.CheckImage(width, height);
        return new YuvHeader(
            width,
            height,
            Layout(sequence),
            sequence.BitDepth,
            sequence.BitDepth,
            Colour(sequence),
            sequence.ColorRange
        );
    }

    // The first frame the unit shows, as planes charged to the budget.
    public YuvPlanes DecodeUnit(ReadOnlyMemory<byte> unit, CancellationToken cancellationToken)
    {
        (byte[] data, int offset, int length) = Array(unit);
        try
        {
            IReadOnlyList<Av1DecodedFrame> frames = _decoder.Decode(data, offset, length, cancellationToken);
            if (frames.Count == 0)
            {
                throw new MalformedFileException("The AV1 payload shows no frame.");
            }

            Av1DecodedFrame frame = frames[0];
            Av1Picture picture = frame.Picture;
            if (_applyFilmGrain && frame.Header.FilmGrain is { ApplyGrain: true })
            {
                ChargeUnit(Av1Decoder.PictureBytes(picture), "an AV1 frame's film grain");
                picture = frame.WithFilmGrain(cancellationToken);
            }

            YuvPlanes planes = Planes(picture, frame.Sequence);
            _budget.Refund(_held);
            _held = 0;
            long held = _decoder.HeldBytes;
            _budget.Refund(_unitCharged);
            _unitCharged = 0;
            _budget.Charge(held, "the AV1 reference slots");
            _held = held;
            return planes;
        }
        finally
        {
            _budget.Refund(_unitCharged);
            _unitCharged = 0;
        }
    }

    // Refunds what the reference slots held: the stream is done.
    public void Finish()
    {
        _budget.Refund(_held);
        _held = 0;
    }

    private void ChargeUnit(long bytes, string what)
    {
        _budget.Charge(bytes, what);
        _unitCharged += bytes;
    }

    private YuvPlanes Planes(Av1Picture picture, SequenceHeader sequence)
    {
        ushort[] y = Copy(picture.Y, "an AV1 luma plane");
        ushort[]? u = picture.U is { } uPlane ? Copy(uPlane, "an AV1 U plane") : null;
        ushort[]? v = picture.V is { } vPlane ? Copy(vPlane, "an AV1 V plane") : null;
        return new YuvPlanes(
            picture.Y.Width,
            picture.Y.Height,
            Layout(sequence),
            sequence.BitDepth,
            sequence.BitDepth,
            y,
            u,
            v,
            Colour(sequence),
            sequence.ColorRange
        );
    }

    private ushort[] Copy(Av1Plane plane, string what)
    {
        ushort[] samples = _budget.Allocate<ushort>(plane.Samples.Length, what);
        plane.Samples.CopyTo(samples, 0);
        return samples;
    }

    private static YuvLayout Layout(SequenceHeader sequence) =>
        sequence.MonoChrome ? YuvLayout.Mono
        : sequence.SubsamplingY == 1 ? YuvLayout.Y420
        : sequence.SubsamplingX == 1 ? YuvLayout.Y422
        : YuvLayout.Y444;

    // The colour description the sequence header carries, null when color_description_present_flag is 0.
    private static CicpColour? Colour(SequenceHeader sequence) =>
        sequence.ColorDescriptionPresent
            ? new CicpColour(
                sequence.ColorPrimaries,
                sequence.TransferCharacteristics,
                sequence.MatrixCoefficients,
                sequence.ColorRange
            )
            : null;

    private static (byte[] Data, int Offset, int Length) Array(ReadOnlyMemory<byte> unit) =>
        MemoryMarshal.TryGetArray(unit, out ArraySegment<byte> segment)
            ? (segment.Array!, segment.Offset, segment.Count)
            : (unit.ToArray(), 0, unit.Length);
}
