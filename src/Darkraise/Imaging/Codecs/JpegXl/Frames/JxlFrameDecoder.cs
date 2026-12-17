// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_frame.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Render;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// A decoded frame before rendering: its colour planes (one for gray) and its extra channels' planes as float samples,
// Width x Height each.
internal sealed record JxlDecodedFrame(int Width, int Height, float[][] Color, float[][] Extra);

// FrameDecoder: a frame's sections in the order their contents need (the LF global section, the LF groups, the HF
// global section, then each group with every pass of it), each read within its TOC size. A VarDCT frame's sections hold
// its VarDCT data before the modular streams of the same section.
internal static class JxlFrameDecoder
{
    // dc_frames: the LF frames of levels 1 to 4 decoded so far, as X, Y and B planes before the colour transform.
    public const int DcLevels = 4;

    // The frame's pixels, or null for an LF frame, whose XYB planes are kept in dcFrames[level - 1] for the frames that
    // use them.
    public static JxlDecodedFrame? Decode(
        JxlCodestream codestream,
        JxlFrame frame,
        JxlCodecMetadata codec,
        JxlDecodeBudget budget,
        float[][]?[] dcFrames,
        CancellationToken cancellationToken
    )
    {
        var header = frame.Header;
        var dimensions = frame.Dimensions;
        RefuseWhatIsNotBuilt(header, codec.Image);
        var sections = new Sections(codestream, frame);
        var modular = new JxlModularFrame(header, dimensions, codec.Image, budget);
        JxlVarDctFrame? vardct = null;
        if (header.Encoding == JxlFrameEncoding.VarDct)
        {
            float[][]? dcFrame = null;
            if ((header.Flags & JxlFrameHeader.UseDcFrame) != 0)
            {
                // InitializePassesSharedState: the DC is the LF frame one level down's.
                dcFrame = header.DcLevel + 1 <= DcLevels ? dcFrames[header.DcLevel] : null;
                if (dcFrame is null)
                {
                    throw new MalformedFileException(
                        $"A JPEG XL frame takes its DC from an LF frame of level {header.DcLevel + 1} that precedes none."
                    );
                }
            }

            vardct = new JxlVarDctFrame(header, dimensions, codec.Image, modular, dcFrame, budget);
        }

        // ProcessDCGlobal.
        var reader = sections.Reader(0);
        var matrices = vardct?.Matrices ?? new JxlQuantWeights();
        if (vardct is not null)
        {
            vardct.ReadDcGlobal(reader);
        }
        else
        {
            matrices.DecodeDc(reader);
        }

        modular.DecodeGlobalInfo(reader, cancellationToken);

        // ProcessDCGroup: each LF group's VarDCT DC (none when an LF frame gives it), modular DC streams and AC metadata.
        for (long group = 0; group < dimensions.NumDcGroups; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            reader = sections.Reader(1 + group);
            if (vardct is { UsesDcFrame: false })
            {
                vardct.DecodeDc(reader, group, cancellationToken);
            }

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
            vardct?.DecodeAcMetadata(reader, group, cancellationToken);
        }

        // FinalizeDC and ProcessACGlobal, which read nothing for a modular frame; ProcessACGroup decodes every pass of
        // each group, the VarDCT coefficients of all passes first.
        JxlGroupDecoder? groups = null;
        if (vardct is not null)
        {
            vardct.FinishDc();
            vardct.ReadAcGlobal(sections.Reader(1 + dimensions.NumDcGroups), cancellationToken);
            groups = new JxlGroupDecoder(vardct, codec.Transform.QuantBiases, header.XQmScale, header.BQmScale);
        }

        int passes = header.Passes.NumPasses;
        var brackets = new (int Min, int Max)[passes];
        for (int pass = 0; pass < passes; pass++)
        {
            brackets[pass] = DownsamplingBracket(header.Passes, pass);
        }

        var readers = new JxlBitReader[passes];
        for (long group = 0; group < dimensions.NumGroups; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int pass = 0; pass < passes; pass++)
            {
                readers[pass] = sections.Reader(2 + dimensions.NumDcGroups + (pass * dimensions.NumGroups) + group);
            }

            vardct?.DecodeAcGroup(readers, group, groups!, cancellationToken);
            long gx = group % dimensions.XSizeGroups;
            long gy = group / dimensions.XSizeGroups;
            int dim = dimensions.GroupDim;
            for (int pass = 0; pass < passes; pass++)
            {
                modular.DecodeGroup(
                    readers[pass],
                    gx * dim,
                    gy * dim,
                    dim,
                    brackets[pass].Min,
                    brackets[pass].Max,
                    JxlModularFrame.ModularAcStream(dimensions, group, pass),
                    cancellationToken
                );
            }
        }

        var planes = modular.Finish(matrices.DcQuant, cancellationToken);
        float[][] color = vardct is not null ? vardct.Render(cancellationToken) : planes.Color;
        if (header.FrameType == JxlFrameType.Dc)
        {
            // The render pipeline's WriteToImage3FStage: an LF frame keeps its planes before the colour transform.
            foreach (float[] plane in planes.Extra)
            {
                budget.Release(plane);
            }

            ref float[][]? saved = ref dcFrames[header.DcLevel - 1];
            if (saved is not null)
            {
                foreach (float[] plane in saved)
                {
                    budget.Release(plane);
                }
            }

            saved = color;
            return null;
        }

        if (header.ColorTransform == JxlColorTransform.YCbCr)
        {
            JxlYCbCrStage.Apply(color, (int)(dimensions.XSize * dimensions.YSize), cancellationToken);
            budget.Release(color[1]);
            budget.Release(color[2]);
            color = [color[0]];
        }
        else if (header.ColorTransform == JxlColorTransform.Xyb)
        {
            var output = codec.Image.OutputEncoding;
            int count = (int)(dimensions.XSize * dimensions.YSize);
            new JxlXybStage(codec).Apply(color, count, cancellationToken);
            JxlFromLinearStage.Apply(output.Transfer, color, count, cancellationToken);
            if (output.ColorSpace == JxlColorSpace.Gray)
            {
                budget.Release(color[1]);
                budget.Release(color[2]);
                color = [color[0]];
            }
        }

        return new JxlDecodedFrame((int)dimensions.XSize, (int)dimensions.YSize, color, planes.Extra);
    }

    // The frames this phase of the port decodes: modular frames without a colour transform or with XYB, without
    // restoration filters; 4:4:4 XYB VarDCT frames, of any number of passes, their DC their own or an LF frame's; LF
    // frames of XYB images; 4:4:4 YCbCr VarDCT frames of gray images (recompressed gray JPEGs), whose gray is the R the
    // YCbCr stage gives. An XYB frame's output encoding (OutputEncoding) is sRGB-primaries or gray with a D65 white
    // point and an sRGB or linear transfer. Every one without noise, patches, splines, upsampling (its extra channels'
    // included), crop or blending, in an image without spot colours.
    public static void RefuseWhatIsNotBuilt(JxlFrameHeader header, JxlImageMetadata image)
    {
        var output = image.OutputEncoding;
        string? missing =
            header.ColorTransform == JxlColorTransform.YCbCr
            && (
                header.Encoding != JxlFrameEncoding.VarDct
                || !header.ChromaSubsampling.Is444
                || image.ColorEncoding.ColorSpace != JxlColorSpace.Gray
            )
                ? "YCbCr frames of colour images"
            : header.Encoding == JxlFrameEncoding.VarDct && header.ColorTransform == JxlColorTransform.None
                ? "non-XYB VarDCT frames"
            : header.ColorTransform == JxlColorTransform.Xyb
            && (
                output.ColorSpace is not (JxlColorSpace.Rgb or JxlColorSpace.Gray)
                || (output.ColorSpace == JxlColorSpace.Rgb && output.Primaries != JxlPrimaries.Srgb)
                || output.WhitePoint != JxlWhitePoint.D65
                || !JxlFromLinearStage.IsPorted(output.Transfer)
            )
                ? "XYB images in this colour encoding"
            : header.FrameType == JxlFrameType.ReferenceOnly ? "reference frames"
            : header.FrameType == JxlFrameType.Dc && header.ColorTransform != JxlColorTransform.Xyb
                ? "LF frames of non-XYB images"
            : (header.Flags & (JxlFrameHeader.Noise | JxlFrameHeader.Patches | JxlFrameHeader.Splines)) != 0
                ? "noise, patches and splines"
            : header.Upsampling != 1 ? "upsampled frames"
            : header.Encoding == JxlFrameEncoding.Modular && (header.LoopFilter.Gaborish || header.LoopFilter.EpfIterations > 0)
                ? "restoration filters on modular frames"
            : header.CustomSizeOrOrigin || header.Blending.Mode != JxlBlendMode.Replace ? "cropped and blended frames"
            : header.ExtraChannelUpsampling.Any(upsampling => upsampling != 1) ? "upsampled extra channels"
            : image.Find(JxlExtraChannelType.SpotColor) is not null ? "spot colours"
            : null;
        if (missing is not null)
        {
            throw new UnsupportedFormatException($"JPEG XL {missing} are not available yet.");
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
