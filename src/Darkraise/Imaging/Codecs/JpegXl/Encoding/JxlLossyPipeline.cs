// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_heuristics.cc, enc_frame.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding;

// The points at which an observer sees a lossy frame. TileCorrelated comes once per tile, in row order, at every effort.
internal enum JxlLossyStage
{
    Converted,
    Analysed,
    Sharpened,
    TileCorrelated,
    TilesSearched,
    Quantized,
}

// Sees what a stage left behind; it may read, not keep or change it.
internal delegate void JxlLossyObserver(JxlLossyStage stage, JxlVarDctState state, JxlXybImage image, JxlQuantAnalysis? analysis);

// A picture's way to the state a VarDCT frame is written from.
internal static class JxlLossyPipeline
{
    // The XYB planes of a picture, padded. alpha holds its samples in row order, null without an alpha channel: colour
    // under transparent alpha is replaced by one that costs little.
    public static JxlXybImage Convert(
        PixelBuffer pixels,
        JxlInputProfile profile,
        int[]? alpha,
        CancellationToken cancellationToken
    )
    {
        int width = pixels.Width;
        PixelFormat format = pixels.Format;
        bool wide = format.SampleType == SampleType.UInt16;
        int maxValue = wide ? ushort.MaxValue : byte.MaxValue;
        int colours = format.ColorModel == ColorModel.Gray ? 1 : 3;
        int channels = colours + (format.AlphaMode == AlphaMode.None ? 0 : 1);
        var image = new JxlXybImage(width, pixels.Height);
        ushort[][] samples = [.. Enumerable.Range(0, colours).Select(_ => new ushort[width])];
        float[][] linear = [new float[width], new float[width], new float[width]];
        for (int y = 0; y < pixels.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> row = pixels.GetRow(0, y);
            for (int c = 0; c < colours; c++)
            {
                int place = format.ChannelOrder == ChannelOrder.Bgr ? 2 - c : c;
                if (wide)
                {
                    Pick(MemoryMarshal.Cast<byte, ushort>(row)[place..], channels, samples[c]);
                }
                else
                {
                    Pick(row[place..], channels, samples[c]);
                }
            }

            profile.Linearize(samples[0], samples[colours / 2], samples[^1], maxValue, linear[0], linear[1], linear[2]);
            JxlXybConverter.ConvertRow(linear[0], linear[1], linear[2], image, y);
        }

        if (alpha is not null)
        {
            SimplifyInvisible(image, alpha, cancellationToken);
        }

        JxlXybConverter.Pad(image);
        return image;
    }

    // ComputeVarDCTEncodingData with LossyFrameHeuristics: everything but the entropy coding. The header is the frame's
    // but for its matrix scales, which the state's header has. The image is used up: its samples are changed, then dropped.
    public static JxlVarDctState Run(
        JxlXybImage image,
        JxlFrameHeader header,
        JxlFrameDimensions dimensions,
        JxlEncoderParameters parameters,
        JxlLossyObserver? observer,
        CancellationToken cancellationToken
    )
    {
        var (scaleX, scaleB) = JxlFrameQuantizer.ChooseMatrixScales(image, parameters);
        var state = new JxlVarDctState(header with { XQmScale = (uint)scaleX, BQmScale = (uint)scaleB }, dimensions);
        observer?.Invoke(JxlLossyStage.Converted, state, image, null);

        JxlQuantAnalysis analysis = JxlAdaptiveQuantization.Analyse(image, parameters, cancellationToken);
        JxlAdaptiveQuantization.SetGlobalScale(state, parameters);
        observer?.Invoke(JxlLossyStage.Analysed, state, image, analysis);

        // The sharpness is judged against the picture itself.
        JxlXybImage original = image;
        if (parameters.Gaborish)
        {
            original = Copy(image);
            JxlAdaptiveQuantization.InverseGaborish(image, cancellationToken);
        }

        observer?.Invoke(JxlLossyStage.Sharpened, state, image, analysis);
        var weights = new JxlQuantWeights(encoder: true);
        SearchTiles(state, image, analysis, weights, parameters, observer, cancellationToken);
        observer?.Invoke(JxlLossyStage.TilesSearched, state, image, analysis);

        // The contexts follow the quant field before the quantisation adjusts it.
        JxlFrameQuantizer.ChooseBlockContexts(state, parameters);
        Quantize(state, image, original, analysis, weights, parameters, cancellationToken);
        observer?.Invoke(JxlLossyStage.Quantized, state, original, analysis);
        return state;
    }

    private static void SearchTiles(
        JxlVarDctState state,
        JxlXybImage image,
        JxlQuantAnalysis analysis,
        JxlQuantWeights weights,
        JxlEncoderParameters parameters,
        JxlLossyObserver? observer,
        CancellationToken cancellationToken
    )
    {
        var search = new JxlTileSearch(state, image, analysis, weights, parameters);
        for (int y = 0; y < state.TilesY; y++)
        {
            for (int x = 0; x < state.TilesX; x++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                search.ChooseCorrelation(x, y, final: false);
                observer?.Invoke(JxlLossyStage.TileCorrelated, state, image, analysis);
                search.ChooseStrategies(x, y);
                JxlAdaptiveQuantization.FinishTile(state, analysis, parameters, x, y);
                search.ChooseCorrelation(x, y, final: true);
            }
        }
    }

    private static void Quantize(
        JxlVarDctState state,
        JxlXybImage image,
        JxlXybImage original,
        JxlQuantAnalysis analysis,
        JxlQuantWeights weights,
        JxlEncoderParameters parameters,
        CancellationToken cancellationToken
    )
    {
        int blocks = state.XBlocks * state.YBlocks;
        float[][] dc = [new float[blocks], new float[blocks], new float[blocks]];
        var transforms = new JxlForwardTransforms();
        for (int group = 0; group < state.Dimensions.NumGroups; group++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            JxlFrameQuantizer.QuantizeGroup(state, image, weights, transforms, parameters, group, dc, cancellationToken);
        }

        for (int group = 0; group < state.Dimensions.NumDcGroups; group++)
        {
            JxlFrameQuantizer.QuantizeDc(state, dc, parameters, group, cancellationToken);
        }

        // The search holds the most memory of a frame, two pictures of its own, and has no use for the sharpened one.
        if (image != original)
        {
            Array.Clear(image.Planes);
        }

        JxlFrameQuantizer.ChooseSharpness(state, original, weights, analysis, dc, parameters, cancellationToken);
    }

    private static JxlXybImage Copy(JxlXybImage image)
    {
        var copy = new JxlXybImage(image.Width, image.Height);
        for (int c = 0; c < copy.Planes.Length; c++)
        {
            image.Planes[c].CopyTo(copy.Planes[c], 0);
        }

        return copy;
    }

    private static void Pick<T>(ReadOnlySpan<T> pixels, int step, ushort[] samples)
        where T : unmanaged, IBinaryInteger<T>
    {
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = ushort.CreateTruncating(pixels[i * step]);
        }
    }

    // SimplifyInvisible of a lossy frame, after its conversion: an invisible sample becomes a mean of its neighbours, the
    // visible ones counted more. The rows and the samples before it are already settled.
    private static void SimplifyInvisible(JxlXybImage image, int[] alpha, CancellationToken cancellationToken)
    {
        int width = image.Width;
        foreach (float[] plane in image.Planes)
        {
            for (int y = 0; y < image.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadOnlySpan<int> visible = alpha.AsSpan(y * width, width);
                Span<float> row = plane.AsSpan(y * image.Stride, width);
                bool hasPrevious = y > 0;
                bool hasNext = y + 1 < image.Height;
                ReadOnlySpan<int> previousVisible = hasPrevious ? alpha.AsSpan((y - 1) * width, width) : default;
                ReadOnlySpan<int> nextVisible = hasNext ? alpha.AsSpan((y + 1) * width, width) : default;
                ReadOnlySpan<float> previous = hasPrevious ? plane.AsSpan((y - 1) * image.Stride, width) : default;
                ReadOnlySpan<float> next = hasNext ? plane.AsSpan((y + 1) * image.Stride, width) : default;
                for (int x = 0; x < width; x++)
                {
                    if (visible[x] != 0)
                    {
                        continue;
                    }

                    float weight = 0;
                    float sum = 0;
                    if (x > 0)
                    {
                        sum += row[x - 1];
                        weight++;
                        if (visible[x - 1] != 0)
                        {
                            sum += row[x - 1];
                            weight++;
                        }
                    }

                    if (x + 1 < width)
                    {
                        if (hasPrevious)
                        {
                            sum += previous[x + 1];
                            weight++;
                        }

                        if (visible[x + 1] != 0)
                        {
                            sum += 2 * row[x + 1];
                            weight += 2;
                        }

                        if (hasPrevious && previousVisible[x + 1] != 0)
                        {
                            sum += 2 * previous[x + 1];
                            weight += 2;
                        }

                        if (hasNext && nextVisible[x + 1] != 0)
                        {
                            sum += 2 * next[x + 1];
                            weight += 2;
                        }
                    }

                    if (hasPrevious && previousVisible[x] != 0)
                    {
                        sum += 2 * previous[x];
                        weight += 2;
                    }

                    if (hasNext && nextVisible[x] != 0)
                    {
                        sum += 2 * next[x];
                        weight += 2;
                    }

                    row[x] = weight > 1 ? sum / weight : sum;
                }
            }
        }
    }
}
