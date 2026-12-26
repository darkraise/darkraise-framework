using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Heic;

// The shared HEIF layer's decoder for hvc1 items (D6): the hvcC's parameter sets, then the item's data as one intra
// picture, cropped to its conformance window. The colour description is the SPS VUI's; without a VUI H.265 infers
// video_full_range_flag 0 and no description (D5). Each picture's planes and coding maps are charged to the call's
// budget while it decodes and refunded once its cropped planes, charged in turn, are copied out.
internal sealed class HevcCodedImageDecoder : IHeifCodedImageDecoder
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
        ArgumentNullException.ThrowIfNull(budget);
        HevcConfiguration config = Configuration(item, configuration);
        var decoder = new HevcDecoder { Limits = budget.Limits };
        decoder.AcceptParameterSets(config.Units, cancellationToken);
        HevcSps sps = decoder.ReadActiveSps(data, config.LengthSize, cancellationToken);
        int width = sps.Width - sps.CropLeft - sps.CropRight;
        int height = sps.Height - sps.CropTop - sps.CropBottom;
        budget.Limits.CheckImage(width, height);
        (CicpColour? colour, bool fullRange) = Colour(sps);
        return new YuvHeader(
            width,
            height,
            Layout(sps.ChromaFormatIdc),
            sps.BitDepthLuma,
            sps.ChromaFormatIdc == 0 ? sps.BitDepthLuma : sps.BitDepthChroma,
            colour,
            fullRange
        );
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
        ArgumentNullException.ThrowIfNull(budget);
        HevcConfiguration config = Configuration(item, configuration);
        long charged = 0;
        var decoder = new HevcDecoder
        {
            Limits = budget.Limits,
            Charge = (bytes, what) =>
            {
                budget.Charge(bytes, what);
                charged += bytes;
            },
        };
        try
        {
            decoder.AcceptParameterSets(config.Units, cancellationToken);
            HevcPicture picture = decoder.DecodeSample(data, config.LengthSize, cancellationToken);
            return Planes(picture, budget);
        }
        finally
        {
            budget.Refund(charged);
        }
    }

    // The bit depth of the luma samples the hvcC's first SPS declares, read without the item's data.
    public static int LumaDepth(HeifItem item, ReadOnlyMemory<byte> configuration)
    {
        ArgumentNullException.ThrowIfNull(item);
        foreach (ReadOnlyMemory<byte> unit in Configuration(item, configuration).Units)
        {
            HevcNalUnit nal = HevcNalUnit.Parse(unit.Span);
            if (nal.Type == HevcNalTypes.Sps && nal.LayerId == 0)
                return HevcSps.Read(nal, null).BitDepthLuma;
        }

        throw new MalformedFileException($"item {item.Id}'s box 'hvcC' holds no SPS of the base layer.");
    }

    private static HevcConfiguration Configuration(HeifItem item, ReadOnlyMemory<byte> configuration)
    {
        if (item.Type != "hvc1")
        {
            throw new UnsupportedFormatException(
                $"item {item.Id} is of type '{item.Type}'; the HEIC codec decodes 'hvc1' items."
            );
        }

        return HevcConfiguration.Parse(configuration);
    }

    private static YuvPlanes Planes(HevcPicture picture, HeifDecodeBudget budget)
    {
        int width = picture.Width - picture.CropLeft - picture.CropRight;
        int height = picture.Height - picture.CropTop - picture.CropBottom;
        ushort[] y = Crop(
            picture.Y,
            picture.Width,
            picture.CropLeft,
            picture.CropTop,
            width,
            height,
            budget,
            "an HEVC luma plane"
        );
        ushort[]? u = null;
        ushort[]? v = null;
        if (picture.ChromaFormatIdc != 0)
        {
            int chromaWidth = width / 2;
            int chromaHeight = height / 2;
            int left = picture.CropLeft / 2;
            int top = picture.CropTop / 2;
            u = Crop(picture.Cb!, picture.ChromaWidth, left, top, chromaWidth, chromaHeight, budget, "an HEVC Cb plane");
            v = Crop(picture.Cr!, picture.ChromaWidth, left, top, chromaWidth, chromaHeight, budget, "an HEVC Cr plane");
        }

        (CicpColour? colour, bool fullRange) = Colour(picture.Sps);
        return new YuvPlanes(
            width,
            height,
            Layout(picture.ChromaFormatIdc),
            picture.BitDepthLuma,
            picture.ChromaFormatIdc == 0 ? picture.BitDepthLuma : picture.BitDepthChroma,
            y,
            u,
            v,
            colour,
            fullRange
        );
    }

    private static ushort[] Crop(
        ushort[] plane,
        int stride,
        int left,
        int top,
        int width,
        int height,
        HeifDecodeBudget budget,
        string what
    )
    {
        ushort[] cropped = budget.Allocate<ushort>((long)width * height, what);
        for (int row = 0; row < height; row++)
        {
            plane.AsSpan(((top + row) * stride) + left, width).CopyTo(cropped.AsSpan(row * width, width));
        }

        return cropped;
    }

    // D2 admits 4:0:0 and 4:2:0 only; the SPS refuses every other format.
    private static YuvLayout Layout(int chromaFormatIdc) => chromaFormatIdc == 0 ? YuvLayout.Mono : YuvLayout.Y420;

    private static (CicpColour? Colour, bool FullRange) Colour(HevcSps sps)
    {
        HevcVui? vui = sps.Vui;
        bool fullRange = vui?.VideoFullRange ?? false;
        CicpColour? colour = vui is { ColourDescriptionPresent: true }
            ? new CicpColour(vui.ColourPrimaries, vui.TransferCharacteristics, vui.MatrixCoefficients, fullRange)
            : null;
        return (colour, fullRange);
    }
}
