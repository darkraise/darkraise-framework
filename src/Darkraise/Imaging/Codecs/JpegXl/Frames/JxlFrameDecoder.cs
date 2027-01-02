// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_frame.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;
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
    // dc_frames: the LF frames of levels 1 to 4 decoded so far, as three planes before the colour transform; a gray
    // frame without XYB decodes one, copied into all three before its first stage as ModularImageToDecodedRect's
    // rgb_from_gray does.
    public const int DcLevels = 4;

    // kMaxNumReferenceFrames: the slots a frame may be saved into for later frames' patches and blending.
    public const int ReferenceSlots = 4;

    // The frame's pixels, or null for a frame that is not shown: an LF frame, whose planes are kept in the state's
    // DcFrames[level - 1] for the frames that use them, and a reference-only frame, kept in its reference slot. With
    // jpeg, the frame fills its components and quantisation tables instead and is not rendered (null).
    // Once the frame is decoded the budget holds what it held before besides the kept planes, plus the planes that
    // survive the frame (those returned and those kept for later frames). With jpeg nothing is settled: the components
    // it filled stay charged for the rebuild. A caller that charged the frame's DecodedBytes itself says so (charged).
    public static JxlDecodedFrame? Decode(
        JxlCodestream codestream,
        JxlFrame frame,
        JxlCodecMetadata codec,
        JxlDecodeBudget budget,
        JxlDecoderState state,
        CancellationToken cancellationToken,
        JxlJpegData? jpeg = null,
        bool charged = false
    )
    {
        RefuseWhatIsNotBuilt(frame.Header, codec.Image);
        if (!charged)
        {
            budget.ChargeFrame(DecodedBytes(frame, codec));
        }

        long carried = budget.Charged - state.KeptBytes(null);
        var decoded = DecodeFrame(codestream, frame, codec, budget, state, jpeg, cancellationToken);
        if (jpeg is null)
        {
            budget.Settle(Math.Max(0, carried) + state.KeptBytes(decoded));
        }

        return decoded;
    }

    // What decoding the frame costs, in bytes: the larger of two counts. The first is its planes in whole bytes per
    // sample of the file's bit depth: its colour (one plane for a gray image) and every extra channel, at its upsampled
    // size or, when it is blended, at the image's if that is larger, since a blended frame comes out the image's size
    // however small its crop. The second is two bytes for each sample it works on, at the largest of those sizes and
    // the padded one, three colour planes unless a gray image is coded modular, and one more for each pass past the
    // third, each of which may code every coefficient again. long.MaxValue when that passes a long, as limits raised
    // far past their defaults allow.
    public static long DecodedBytes(JxlFrame frame, JxlCodecMetadata codec)
    {
        static long SampleBytes(JxlBitDepth depth) => (depth.BitsPerSample + 7) / 8;

        var image = codec.Image;
        long pixels = frame.Dimensions.XSizeUpsampled * frame.Dimensions.YSizeUpsampled;
        long worked = Math.Max(pixels, frame.Dimensions.XSizePadded * frame.Dimensions.YSizePadded);
        if (JxlBlendingStage.Needed(frame.Header))
        {
            var (width, height) = JxlFrameHeader.DefaultSize(codec, frame.Header.IsPreview);
            pixels = Math.Max(pixels, width * height);
            worked = Math.Max(worked, pixels);
        }

        long colors = image.ColorEncoding.ColorSpace == JxlColorSpace.Gray ? 1 : 3;
        long sampleBytes = colors * SampleBytes(image.BitDepth);
        foreach (var extra in image.ExtraChannels)
        {
            sampleBytes += SampleBytes(extra.BitDepth);
        }

        long planes = (colors == 1 && frame.Header.Encoding == JxlFrameEncoding.Modular ? 1 : 3) + image.ExtraChannels.Count;
        Int128 work = (Int128)worked * planes * (2 + Math.Max(0, (long)frame.Header.Passes.NumPasses - 3));
        Int128 bytes = Int128.Max((Int128)pixels * sampleBytes, work);
        return bytes > long.MaxValue ? long.MaxValue : (long)bytes;
    }

    private static JxlDecodedFrame? DecodeFrame(
        JxlCodestream codestream,
        JxlFrame frame,
        JxlCodecMetadata codec,
        JxlDecodeBudget budget,
        JxlDecoderState state,
        JxlJpegData? jpeg,
        CancellationToken cancellationToken
    )
    {
        var header = frame.Header;
        var dimensions = frame.Dimensions;
        if (jpeg is not null)
        {
            JxlJpegFrame.InitOutput(jpeg, header, dimensions, codec.Image, budget);
        }

        state.Index = state.Index.Next(header);
        float[][]?[] dcFrames = state.DcFrames;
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

            vardct = new JxlVarDctFrame(header, dimensions, codec.Image, modular, dcFrame, budget, jpeg is not null);
        }

        // ProcessDCGlobal.
        var reader = sections.Reader(0);
        JxlPatches? patches =
            (header.Flags & JxlFrameHeader.Patches) != 0
                ? JxlPatches.Read(
                    reader,
                    dimensions.XSizePadded,
                    dimensions.YSizePadded,
                    codec.Image.ExtraChannels.Count,
                    state.References,
                    budget,
                    cancellationToken
                )
                : null;
        if (
            patches is { UsesExtraChannels: true }
            && header.ExtraChannelUpsampling.Any(factor => factor != header.Upsampling)
            && header.Upsampling != 1
        )
        {
            throw new MalformedFileException(
                "A JPEG XL frame blends extra channels in patches but upsamples them differently from its colour."
            );
        }

        JxlSplines? splines =
            (header.Flags & JxlFrameHeader.Splines) != 0
                ? JxlSplines.Read(reader, dimensions.XSize * dimensions.YSize, budget, cancellationToken)
                : null;
        JxlNoise? noise = (header.Flags & JxlFrameHeader.Noise) != 0 ? JxlNoise.Read(reader) : null;
        var matrices = vardct?.Matrices ?? new JxlQuantWeights();
        if (vardct is not null)
        {
            vardct.ReadDcGlobal(reader);
            if (jpeg is not null)
            {
                // DecodeGlobalDCInfo: the DC is not dequantised.
                vardct.Quantizer.ClearDcMul();
            }
        }
        else
        {
            matrices.DecodeDc(reader);
        }

        // InitializeDrawCache, once the colour correlation is read (a default one for a modular frame).
        var correlation = vardct?.Correlation ?? new JxlColorCorrelation();
        splines?.Prepare(
            dimensions.XSizeUpsampled,
            dimensions.YSizeUpsampled,
            correlation.YToXRatio(0),
            correlation.YToBRatio(0),
            budget,
            cancellationToken
        );
        modular.DecodeGlobalInfo(reader, cancellationToken);

        // ProcessDCGroup: each LF group's VarDCT DC (none when an LF frame gives it), modular DC streams and AC metadata.
        for (long group = 0; group < dimensions.NumDcGroups; group++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.LfGroup, group, cancellationToken);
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
            if (jpeg is not null)
            {
                JxlJpegFrame.SetQuantTables(jpeg, header, vardct.Matrices);
            }

            groups = new JxlGroupDecoder(
                vardct,
                codec.Transform.QuantBiases,
                header.XQmScale,
                header.BQmScale,
                header.ColorTransform,
                jpeg
            );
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
            JxlCheckpoints.Check(JxlCheckpoint.Group, group, cancellationToken);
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

        // FinalizeFrame: a frame rebuilt as a JPEG has nothing more to do.
        if (jpeg is not null)
        {
            return null;
        }

        var planes = modular.Finish(matrices.DcQuant, cancellationToken);
        float[][] color = vardct is not null
            ? vardct.Render(cancellationToken)
            : UpsampleChroma(header, planes.Color, dimensions, budget, cancellationToken);
        if (header.FrameType == JxlFrameType.Dc && color.Length == 1)
        {
            // rgb_from_gray: the pipeline of a gray LF frame carries its plane as three channels from the start, so
            // each stage (noise, splines, custom Gaborish weights) acts on each channel as libjxl's does.
            color = [color[0], GrayCopy(color[0], budget), GrayCopy(color[0], budget)];
        }

        if (vardct is null && (header.LoopFilter.Gaborish || header.LoopFilter.EpfIterations > 0))
        {
            color = FilterModular(header.LoopFilter, color, dimensions, budget, cancellationToken);
        }
        float[][] extra = planes.Extra;
        bool lateExtra = header.Upsampling != 1 && header.ExtraChannelUpsampling.All(factor => factor == header.Upsampling);
        if (!lateExtra)
        {
            Upsample(extra, header.ExtraChannelUpsampling, dimensions, codec.Transform, budget, cancellationToken);
        }

        if (patches is not null)
        {
            int patchWidth = (int)dimensions.XSize;
            int[] extraWidths =
            [
                .. extra.Select(_ => lateExtra || header.Upsampling == 1 ? patchWidth : (int)dimensions.XSizeUpsampled),
            ];
            patches.Apply(
                color,
                patchWidth,
                (int)dimensions.YSize,
                extra,
                extraWidths,
                codec.Image.ExtraChannels,
                state.References,
                cancellationToken
            );
        }

        splines?.AddTo(color, (int)dimensions.XSize, (int)dimensions.YSize, cancellationToken);
        if (header.Upsampling != 1)
        {
            Upsample(color, [.. color.Select(_ => header.Upsampling)], dimensions, codec.Transform, budget, cancellationToken);
            if (lateExtra)
            {
                Upsample(extra, header.ExtraChannelUpsampling, dimensions, codec.Transform, budget, cancellationToken);
            }
        }

        if (noise is { HasAny: true })
        {
            AddNoise(noise, state.Index, dimensions, correlation, color, budget, cancellationToken);
        }
        if (header.FrameType == JxlFrameType.Dc)
        {
            // The render pipeline's WriteToImage3FStage: an LF frame keeps its planes before the colour transform.
            foreach (float[] plane in extra)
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

        bool saveReference = header.CanBeReferenced;
        if (saveReference && header.SaveBeforeColorTransform)
        {
            // WriteToImageBundleStage before the colour transform.
            bool keep = header.FrameType == JxlFrameType.ReferenceOnly;
            Save(
                state,
                header.SaveAsReference,
                (int)dimensions.XSizeUpsampled,
                (int)dimensions.YSizeUpsampled,
                keep ? color : Copies(color, budget),
                keep ? extra : Copies(extra, budget),
                true,
                budget
            );
            if (keep)
            {
                return null;
            }
        }

        if (header.ColorTransform == JxlColorTransform.YCbCr)
        {
            JxlYCbCrStage.Apply(color, (int)(dimensions.XSizeUpsampled * dimensions.YSizeUpsampled), cancellationToken);
        }
        if (
            header.ColorTransform != JxlColorTransform.Xyb
            && codec.Image.ColorEncoding.ColorSpace == JxlColorSpace.Gray
            && color.Length == 3
        )
        {
            // A gray image's output is the first channel (stage_write.cc's num_color_), whether the VarDCT frame was
            // YCbCr or untransformed.
            budget.Release(color[1]);
            budget.Release(color[2]);
            color = [color[0]];
        }
        // The output encoding while an XYB frame's samples are still linear: FromLinearStage runs before the frame is
        // saved after its colour transform, else after the spot colours.
        JxlOutputEncoding? linear = null;
        int count = (int)(dimensions.XSizeUpsampled * dimensions.YSizeUpsampled);
        if (header.ColorTransform == JxlColorTransform.Xyb)
        {
            linear = JxlOutputEncoding.Create(codec);
            new JxlXybStage(codec.Transform, linear).Apply(color, count, cancellationToken);
        }

        // BlendingStage, in the output encoding: from here on the frame is the image's size.
        int width = (int)dimensions.XSizeUpsampled;
        int height = (int)dimensions.YSizeUpsampled;
        if (JxlBlendingStage.Needed(header))
        {
            FromLinear(ref linear, ref color, count, budget, cancellationToken);
            var (imageWidth, imageHeight) = JxlFrameHeader.DefaultSize(codec, header.IsPreview);
            (color, extra) = JxlBlendingStage.Apply(
                header,
                codec.Image,
                color,
                extra,
                width,
                height,
                (int)imageWidth,
                (int)imageHeight,
                state.References,
                budget,
                cancellationToken
            );
            width = (int)imageWidth;
            height = (int)imageHeight;
            count = width * height;
        }

        if (saveReference && !header.SaveBeforeColorTransform)
        {
            FromLinear(ref linear, ref color, count, budget, cancellationToken);
            // WriteToImageBundleStage after the colour transform and the blending.
            bool keep = header.FrameType == JxlFrameType.ReferenceOnly;
            Save(
                state,
                header.SaveAsReference,
                width,
                height,
                keep ? color : Copies(color, budget),
                keep ? extra : Copies(extra, budget),
                false,
                budget
            );
            if (keep)
            {
                return null;
            }
        }

        if (header.FrameType == JxlFrameType.ReferenceOnly)
        {
            // A reference-only frame that cannot be referenced (the last one) is decoded and dropped, as libjxl does.
            Release(color, budget);
            Release(extra, budget);
            return null;
        }

        // SpotColorStage for each spot colour channel, in channel order (render_spotcolors, libjxl's default).
        var extraChannels = codec.Image.ExtraChannels;
        for (int ec = 0; ec < extraChannels.Count; ec++)
        {
            if (extraChannels[ec].Type == JxlExtraChannelType.SpotColor)
            {
                JxlSpotStage.Apply(color, extra[ec], extraChannels[ec].SpotColor, cancellationToken);
            }
        }

        FromLinear(ref linear, ref color, count, budget, cancellationToken);

        return new JxlDecodedFrame(width, height, color, extra);
    }

    private static float[] GrayCopy(float[] plane, JxlDecodeBudget budget)
    {
        float[] copy = budget.Allocate<float>(plane.Length, "LF frame plane");
        plane.CopyTo(copy, 0);
        return copy;
    }

    // The Gaborish and EPF stages over a modular frame, EPF with ProcessDCGroup's constant sigma. A gray frame's
    // pipeline carries its plane as all three channels (EPF's distances add the three) and outputs the first.
    private static float[][] FilterModular(
        JxlLoopFilter filter,
        float[][] color,
        JxlFrameDimensions dimensions,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        int width = (int)dimensions.XSize;
        int height = (int)dimensions.YSize;
        float[][] planes = color.Length == 3 ? color : [color[0], Copy(color[0]), Copy(color[0])];
        if (filter.Gaborish)
        {
            JxlGaborishStage.Apply(filter, planes, width, height, budget, cancellationToken);
        }

        if (filter.EpfIterations > 0)
        {
            float[] sigma = budget.Allocate<float>(dimensions.XSizeBlocks * dimensions.YSizeBlocks, "EPF sigma");
            Array.Fill(sigma, JxlEpfSigma.InvSigmaNum / filter.EpfSigmaForModular);
            JxlEpfStage.Apply(filter, sigma, (int)dimensions.XSizeBlocks, planes, width, height, budget, cancellationToken);
            budget.Release(sigma);
        }

        if (color.Length == 3)
        {
            return planes;
        }

        budget.Release(planes[1]);
        budget.Release(planes[2]);
        return [planes[0]];

        float[] Copy(float[] plane)
        {
            float[] copy = budget.Allocate<float>(plane.Length, "filter plane");
            plane.CopyTo(copy, 0);
            return copy;
        }
    }

    // FromLinearStage, once, then a gray output keeps its first plane.
    private static void FromLinear(
        ref JxlOutputEncoding? linear,
        ref float[][] color,
        int count,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        if (linear is null)
        {
            return;
        }

        JxlFromLinearStage.Apply(linear, color, count, cancellationToken);
        if (linear.Color.ColorSpace == JxlColorSpace.Gray)
        {
            budget.Release(color[1]);
            budget.Release(color[2]);
            color = [color[0]];
        }

        linear = null;
    }

    // FinalizeFrame's reference_frames[slot]: the frame's planes replace the slot's.
    private static void Save(
        JxlDecoderState state,
        uint slot,
        int width,
        int height,
        float[][] color,
        float[][] extra,
        bool inXyb,
        JxlDecodeBudget budget
    )
    {
        ref JxlReferenceFrame? saved = ref state.References[slot];
        if (saved is not null)
        {
            Release(saved.Color, budget);
            Release(saved.Extra, budget);
        }

        saved = new JxlReferenceFrame(width, height, color, extra, inXyb);
    }

    private static float[][] Copies(float[][] planes, JxlDecodeBudget budget)
    {
        float[][] copies = new float[planes.Length][];
        for (int c = 0; c < planes.Length; c++)
        {
            copies[c] = budget.Allocate<float>(planes[c].Length, "reference frame");
            planes[c].CopyTo(copies[c], 0);
        }

        return copies;
    }

    private static void Release(float[][] planes, JxlDecodeBudget budget)
    {
        foreach (float[] plane in planes)
        {
            budget.Release(plane);
        }
    }

    // PrepareNoiseInput, then the noise stages over the upsampled X, Y and B planes, with the base colour correlation.
    private static void AddNoise(
        JxlNoise noise,
        JxlFrameIndex index,
        JxlFrameDimensions dimensions,
        JxlColorCorrelation correlation,
        float[][] color,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        int width = (int)dimensions.XSizeUpsampled;
        int height = (int)dimensions.YSizeUpsampled;
        float[][] planes = color;
        if (color.Length == 1)
        {
            // A gray frame's pipeline carries its plane as all three channels and outputs the first.
            planes =
            [
                color[0],
                budget.Allocate<float>(color[0].Length, "noise plane"),
                budget.Allocate<float>(color[0].Length, "noise plane"),
            ];
            color[0].CopyTo(planes[1], 0);
            color[0].CopyTo(planes[2], 0);
        }

        float[][] random = JxlNoise.RandomPlanes(width, height, dimensions.GroupDim, index, budget, cancellationToken);
        JxlNoiseStage.Apply(
            noise,
            correlation.YToXRatio(0),
            correlation.YToBRatio(0),
            planes,
            random,
            width,
            height,
            budget,
            cancellationToken
        );
        foreach (float[] plane in random)
        {
            budget.Release(plane);
        }

        if (planes != color)
        {
            budget.Release(planes[1]);
            budget.Release(planes[2]);
        }
    }

    // PreparePipeline's upsampling stages: an extra channel whose factor differs from the frame's is upsampled before
    // the patches and splines, the others with the colour planes after them; each ends at the upsampled frame size.
    private static void Upsample(
        float[][] planes,
        int[] factors,
        JxlFrameDimensions dimensions,
        JxlCustomTransform transform,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        int width = (int)dimensions.XSizeUpsampled;
        int height = (int)dimensions.YSizeUpsampled;
        for (int c = 0; c < planes.Length; c++)
        {
            if (factors[c] != 1)
            {
                planes[c] = Upsampled(planes[c], factors[c], width, height, transform, budget, cancellationToken);
            }
        }
    }

    private static float[] Upsampled(
        float[] plane,
        int factor,
        int width,
        int height,
        JxlCustomTransform transform,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    ) =>
        JxlUpsamplingStage.Apply(
            plane,
            (int)JxlFrameDimensions.DivCeil(width, factor),
            (int)JxlFrameDimensions.DivCeil(height, factor),
            JxlBitReader.CeilLog2Nonzero((uint)factor),
            width,
            height,
            transform,
            budget,
            cancellationToken
        );

    // What the port refuses: an XYB frame whose output encoding (OutputEncoding) is neither RGB nor gray.
    public static void RefuseWhatIsNotBuilt(JxlFrameHeader header, JxlImageMetadata image)
    {
        if (header.ColorTransform == JxlColorTransform.Xyb && !JxlOutputEncoding.CanDeliver(image.OutputEncoding))
        {
            throw new UnsupportedFormatException("JPEG XL XYB images in this colour encoding are not available yet.");
        }
    }

    // The render pipeline's chroma upsampling stages, its first, for a modular YCbCr frame (VarDCT upsamples in Render).
    private static float[][] UpsampleChroma(
        JxlFrameHeader header,
        float[][] color,
        JxlFrameDimensions dimensions,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        if (header.ColorTransform != JxlColorTransform.YCbCr)
        {
            return color;
        }

        int width = (int)dimensions.XSize;
        int height = (int)dimensions.YSize;
        for (int c = 0; c < color.Length; c++)
        {
            int hshift = header.ChromaSubsampling.HShift(c);
            int vshift = header.ChromaSubsampling.VShift(c);
            color[c] = JxlChromaUpsamplingStage.Apply(
                color[c],
                (int)JxlFrameDimensions.DivCeil(width, 1 << hshift),
                (int)JxlFrameDimensions.DivCeil(height, 1 << vshift),
                hshift,
                vshift,
                width,
                height,
                budget,
                cancellationToken
            );
        }

        return color;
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
            new(size, (at, destination) => _codestream.Fetch(start + at, destination), _codestream.Length - start);
    }
}

// The state a codestream's frames share (PassesSharedState's dc_frames and reference_frames, and the decoder's frame
// counters).
internal sealed class JxlDecoderState
{
    public float[][]?[] DcFrames { get; } = new float[JxlFrameDecoder.DcLevels][][];

    public JxlReferenceFrame?[] References { get; } = new JxlReferenceFrame?[JxlFrameDecoder.ReferenceSlots];

    public JxlFrameIndex Index { get; set; }

    // The bytes of the distinct planes the state keeps, with a decoded frame's own.
    public long KeptBytes(JxlDecodedFrame? decoded)
    {
        var planes = new HashSet<float[]>(ReferenceEqualityComparer.Instance);
        foreach (var slot in References)
        {
            if (slot is not null)
            {
                planes.UnionWith(slot.Color);
                planes.UnionWith(slot.Extra);
            }
        }

        foreach (var dc in DcFrames)
        {
            if (dc is not null)
            {
                planes.UnionWith(dc);
            }
        }

        if (decoded is not null)
        {
            planes.UnionWith(decoded.Color);
            planes.UnionWith(decoded.Extra);
        }

        long bytes = 0;
        foreach (float[] plane in planes)
        {
            bytes += (long)plane.Length * sizeof(float);
        }

        return bytes;
    }
}
