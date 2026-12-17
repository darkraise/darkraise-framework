// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_frame.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// A decoded frame before rendering: its colour planes (one for gray) and its extra channels' planes as float samples,
// Width x Height each.
internal sealed record JxlDecodedFrame(int Width, int Height, float[][] Color, float[][] Extra);

// FrameDecoder: a frame's sections in the order their contents need (the LF global section, the LF groups, the HF
// global section, then each pass of each group), each read within its TOC size.
internal static class JxlFrameDecoder
{
    private const float AlmostZero = 1e-8f;

    public static JxlDecodedFrame Decode(
        JxlCodestream codestream,
        JxlFrame frame,
        JxlCodecMetadata codec,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var header = frame.Header;
        var dimensions = frame.Dimensions;
        RefuseWhatIsNotBuilt(header, codec.Image);
        var sections = new Sections(codestream, frame);
        var modular = new JxlModularFrame(header, dimensions, codec.Image, budget);

        // ProcessDCGlobal.
        var reader = sections.Reader(0);
        ReadDcQuant(reader);
        modular.DecodeGlobalInfo(reader, cancellationToken);

        // ProcessDCGroup: the modular DC streams of each LF group.
        for (long group = 0; group < dimensions.NumDcGroups; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            reader = sections.Reader(1 + group);
            long gx = group % dimensions.XSizeDcGroups;
            long gy = group / dimensions.XSizeDcGroups;
            int dim = dimensions.DcGroupDim;
            modular.DecodeGroup(
                reader,
                gx * dim,
                gy * dim,
                dim,
                3,
                1000,
                JxlModularFrame.ModularDcStream(dimensions, group),
                cancellationToken
            );
        }

        // ProcessACGlobal reads nothing for a modular frame; ProcessACGroup decodes each pass of each group.
        int passes = header.Passes.NumPasses;
        for (int pass = 0; pass < passes; pass++)
        {
            var (minShift, maxShift) = DownsamplingBracket(header.Passes, pass);
            for (long group = 0; group < dimensions.NumGroups; group++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                reader = sections.Reader(2 + dimensions.NumDcGroups + (pass * dimensions.NumGroups) + group);
                long gx = group % dimensions.XSizeGroups;
                long gy = group / dimensions.XSizeGroups;
                int dim = dimensions.GroupDim;
                modular.DecodeGroup(
                    reader,
                    gx * dim,
                    gy * dim,
                    dim,
                    minShift,
                    maxShift,
                    JxlModularFrame.ModularAcStream(dimensions, group, pass),
                    cancellationToken
                );
            }
        }

        var planes = modular.Finish(cancellationToken);
        return new JxlDecodedFrame((int)dimensions.XSize, (int)dimensions.YSize, planes.Color, planes.Extra);
    }

    // The frames this phase of the port decodes: one modular frame without a colour transform, filters, features,
    // upsampling (its extra channels' included), passes, crop or blending, in an image without spot colours.
    private static void RefuseWhatIsNotBuilt(JxlFrameHeader header, JxlImageMetadata image)
    {
        string? missing =
            header.Encoding != JxlFrameEncoding.Modular ? "VarDCT frames"
            : header.ColorTransform != JxlColorTransform.None ? "XYB and YCbCr frames"
            : header.FrameType != JxlFrameType.Regular ? "LF and reference frames"
            : (
                header.Flags
                & (JxlFrameHeader.Noise | JxlFrameHeader.Patches | JxlFrameHeader.Splines | JxlFrameHeader.UseDcFrame)
            ) != 0
                ? "noise, patches, splines and LF frames"
            : header.Upsampling != 1 ? "upsampled frames"
            : header.LoopFilter.Gaborish || header.LoopFilter.EpfIterations > 0 ? "restoration filters"
            : header.Passes.NumPasses != 1 ? "progressive passes"
            : header.CustomSizeOrOrigin || header.Blending.Mode != JxlBlendMode.Replace ? "cropped and blended frames"
            : header.ExtraChannelUpsampling.Any(upsampling => upsampling != 1) ? "upsampled extra channels"
            : image.Find(JxlExtraChannelType.SpotColor) is not null ? "spot colours"
            : null;
        if (missing is not null)
        {
            throw new UnsupportedFormatException($"JPEG XL {missing} are not available yet.");
        }
    }

    // DequantMatrices::DecodeDC: the DC quantisation factors, read for every frame.
    private static void ReadDcQuant(JxlBitReader reader)
    {
        var fields = JxlFields.Reading(reader);
        if (reader.ReadBool())
        {
            return;
        }

        for (int c = 0; c < 3; c++)
        {
            float quant = fields.F16(0) * (1.0f / 128.0f);
            if (quant < AlmostZero)
            {
                throw new MalformedFileException("A JPEG XL frame's DC quantisation factor is too small.");
            }
        }
    }

    // Passes::GetDownsamplingBracket: the smaller shifts pass `pass` holds.
    internal static (int Min, int Max) DownsamplingBracket(JxlPasses passes, int pass)
    {
        int max = 2;
        int min = 3;
        for (int i = 0; ; i++)
        {
            for (int j = 0; j < passes.NumDownsample; j++)
            {
                if (i == passes.LastPass[j])
                {
                    min = passes.Downsample[j] switch
                    {
                        8 => 3,
                        4 => 2,
                        2 => 1,
                        1 => 0,
                        _ => min,
                    };
                }
            }

            if (i == passes.NumPasses - 1)
            {
                min = 0;
            }

            if (i == pass)
            {
                return (min, max);
            }

            max = min - 1;
        }
    }

    // The frame's sections by id; a frame of one group and one pass keeps them all in its one section.
    private sealed class Sections
    {
        private readonly JxlCodestream _codestream;
        private readonly long[] _offsets;
        private readonly long[] _sizes;
        private readonly JxlBitReader? _single;

        public Sections(JxlCodestream codestream, JxlFrame frame)
        {
            _codestream = codestream;
            var toc = frame.Toc;
            int count = toc.Sizes.Length;
            _offsets = new long[count];
            _sizes = new long[count];
            long offset = frame.SectionsOffset;
            for (int k = 0; k < count; k++)
            {
                _offsets[toc.Ids[k]] = offset;
                _sizes[toc.Ids[k]] = toc.Sizes[k];
                offset += toc.Sizes[k];
            }

            if (count == 1)
            {
                _single = Bounded(_offsets[0], _sizes[0]);
            }
        }

        public JxlBitReader Reader(long id) => _single ?? Bounded(_offsets[id], _sizes[id]);

        private JxlBitReader Bounded(long start, long size) =>
            new(size, (at, destination) => _codestream.Fetch(start + at, destination));
    }
}
