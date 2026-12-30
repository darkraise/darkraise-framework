using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// The JPEG XL encoder's kernels. All but the modular cost always run eight lanes (JxlFloat8), so no width is forced: each
// result must have one checksum, whatever vectors the processor has. The encoder's own tests compare the values with the
// reference encoder's.
internal static partial class SimdChecks
{
    private const string JxlEncodeModule = "Imaging/Codecs/JpegXl/Encoding/VarDct";
    private const string JxlModularEncodeModule = "Imaging/Codecs/JpegXl/Encoding/Modular";
    private static readonly int[] JxlEncodeWidths = [1, 7, 8, 9, 16, 31, 264];

    private static void RegisterJpegXlEncode(List<Check> checks)
    {
        checks.Add(new(JxlEncodeModule, "simd JxlForwardTransforms.FromPixels", JxlForwardTransform));
        checks.Add(new(JxlEncodeModule, "simd JxlInputProfile.FromSrgb", JxlSrgbToLinear));
        checks.Add(new(JxlEncodeModule, "simd JxlXybConverter.BiasedCubeRoot", JxlLinearToXyb));
        checks.Add(new(JxlEncodeModule, "simd JxlAcQuantizer.Quantize", JxlQuantizeGroups));
        checks.Add(new(JxlModularEncodeModule, "simd JxlModularCost.AddVectors", JxlModularCostRows));
        checks.Add(new(JxlModularEncodeModule, "simd JxlTreeLearner.Learn", JxlLearnedTree));
    }

    private static void JxlForwardTransform(CheckContext context)
    {
        float[] pixels = JxlEncodeNoise(264 * 256);
        var transforms = new JxlForwardTransforms();
        var all = new List<float>();
        foreach (JxlAcStrategyType strategy in Enum.GetValues<JxlAcStrategyType>())
        {
            int columns = JxlAcStrategy.CoveredBlocksX(strategy);
            int rows = JxlAcStrategy.CoveredBlocksY(strategy);
            float[] coefficients = new float[64 * rows * columns];
            float[] dc = new float[rows * columns];
            transforms.FromPixels(strategy, pixels, 0, 264, coefficients);
            transforms.DcFromLowestFrequencies(strategy, coefficients, dc, 0, columns);
            all.AddRange(coefficients);
            all.AddRange(dc);
        }

        JxlRequireChecksum(context, "forward transforms", CollectionsMarshal.AsSpan(all), 0xA8564225);
    }

    private static void JxlSrgbToLinear(CheckContext context)
    {
        var profile = JxlInputProfile.Srgb(gray: false);
        ushort[] samples = [.. Enumerable.Range(0, 256).Select(i => (ushort)(i * 257))];
        var all = new List<float>();
        foreach (int width in JxlEncodeWidths.Where(width => width <= samples.Length))
        {
            float[] red = new float[width];
            float[] green = new float[width];
            float[] blue = new float[width];
            ReadOnlySpan<ushort> row = samples.AsSpan(^width);
            profile.Linearize(row, row, row, ushort.MaxValue, red, green, blue);
            all.AddRange([.. red, .. green, .. blue]);
        }

        JxlRequireChecksum(context, "sRGB to linear light", CollectionsMarshal.AsSpan(all), 0xF20BACE4);
    }

    private static void JxlLinearToXyb(CheckContext context)
    {
        float[] light = JxlEncodeNoise(3 * 264);
        var all = new List<float>();
        foreach (int width in JxlEncodeWidths)
        {
            var image = new JxlXybImage(width, 1);
            JxlXybConverter.ConvertRow(light.AsSpan(0, width), light.AsSpan(264, width), light.AsSpan(528, width), image, 0);
            JxlXybConverter.Pad(image);
            all.AddRange([.. image.Planes[0], .. image.Planes[1], .. image.Planes[2]]);
        }

        JxlRequireChecksum(context, "linear light to XYB", CollectionsMarshal.AsSpan(all), 0xBB374C34);
    }

    // A frame of 64x64 for each transform the encoder chooses, filled with it: the coefficients, the DC, the quant field
    // and the sharpness that decoding it again chooses.
    private static void JxlQuantizeGroups(CheckContext context)
    {
        var all = new List<int>();
        var parameters = new JxlEncoderParameters(JxlFrameKind.Lossy, 2, 7);
        JxlImageMetadata metadata = JxlImageMetadata.Read(JxlFields.Defaults, out _);
        JxlFrameHeader header = JxlFrameEncoder.CreateHeader(
            new JxlCodecMetadata(64, 64, metadata, JxlCustomTransform.Default),
            parameters
        ) with
        {
            XQmScale = 3,
        };
        var image = new JxlXybImage(64, 64);
        float[] noise = JxlEncodeNoise(3 * 64 * 64);
        for (int i = 0; i < noise.Length; i++)
        {
            float value = (noise[i] - 0.25f) * (i % 64 / 512f);
            image.Planes[i / 4096][i % 4096] = i < 4096 ? value / 16 : 0.2f + value + (i % 64 / 256f);
        }

        var weights = new JxlQuantWeights(encoder: true);
        weights.EnsureComputed((1u << 21) - 1);
        var transforms = new JxlForwardTransforms();
        for (int strategy = 0; strategy <= (int)JxlAcStrategyType.Dct32X64; strategy++)
        {
            var dimensions = JxlFrameDimensions.Create(64, 64, 1, maxHShift: 0, maxVShift: 0, modular: false, upsampling: 1);
            var state = new JxlVarDctState(header, dimensions) { GlobalScale = 4096, QuantDc = 16 };
            int columns = JxlAcStrategy.CoveredBlocksX((JxlAcStrategyType)strategy);
            int rows = JxlAcStrategy.CoveredBlocksY((JxlAcStrategyType)strategy);
            for (int i = 0; i < 64; i++)
            {
                state.Strategy[i] = (byte)((strategy << 1) | (i % 8 % columns == 0 && i / 8 % rows == 0 ? 1 : 0));
                state.QuantField[i] = 5 + (i / 8 / rows) + (i % 8 / columns);
            }

            float[][] dc = [new float[64], new float[64], new float[64]];
            float[] mask = new float[64 * 64];
            Array.Fill(mask, 1);
            JxlFrameQuantizer.QuantizeGroup(state, image, weights, transforms, parameters, 0, dc, default);
            JxlFrameQuantizer.QuantizeDc(state, dc, parameters, 0, default);
            var analysis = new JxlQuantAnalysis([], [], mask);
            JxlFrameQuantizer.ChooseSharpness(state, image, weights, analysis, dc, parameters, default);
            all.AddRange([.. state.Coefficients[0].SelectMany(plane => plane), .. state.Dc.SelectMany(plane => plane)]);
            all.AddRange([.. state.QuantField, .. state.EpfSharpness.Select(sharpness => (int)sharpness)]);
        }

        JxlRequireChecksum(context, "quantised groups", CollectionsMarshal.AsSpan(all), 0xF10F4CDB);
    }

    private static void JxlModularCostRows(CheckContext context)
    {
        Random random = context.Random(3710);
        foreach (int length in JxlLengths)
        {
            int[] above = new int[length];
            int[] row = new int[length];
            for (int i = 0; i < length; i++)
            {
                above[i] = random.Next(-65535, 65536);
                row[i] = random.Next(-65535, 65536);
            }

            JxlAgree(
                context,
                $"modular cost of {length}",
                () =>
                {
                    var cost = new JxlModularCost();
                    cost.AddRow(above, row);
                    return [BitConverter.SingleToInt32Bits(JxlModularCost.Total([cost]))];
                }
            );
        }
    }

    // A ramp under noise in one half, so that the learner splits on several properties.
    private static void JxlLearnedTree(CheckContext context)
    {
        float[] noise = JxlEncodeNoise(256 * 192);
        int[] samples = new int[noise.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (i % 256 / 4) + (i / 256 / 3) + (i % 256 < 128 ? 0 : (int)(noise[i] * 64));
        }

        var image = new JxlEncodeImage(256, 192, 8) { Channels = { new JxlEncodeChannel(256, 192, 0, 0, samples) } };
        JxlTreeNode[] tree = JxlTreeBuilder.Build(
            [new JxlModularStream(JxlStreamLayout.Global, JxlModularStreamKind.Samples, image)],
            new JxlEncoderParameters(JxlFrameKind.Lossless, 0, 7),
            new JxlStreamLayout(1, 1),
            localTree: false,
            default
        );
        context.Require(tree.Length > 9, $"a tree of {tree.Length} nodes");
        int[] nodes = [.. tree.SelectMany(node => (int[])[node.Property, node.SplitValue, (int)node.Predictor])];
        JxlRequireChecksum<int>(context, "learned tree", nodes, 0x8C7235DA);
    }

    // -0.25 to 0.75, below zero as colours outside sRGB are.
    private static float[] JxlEncodeNoise(int length)
    {
        float[] values = new float[length];
        uint state = 1;
        for (int i = 0; i < values.Length; i++)
        {
            state = (state * 1664525) + 1013904223;
            values[i] = ((state >> 8) * (1.0f / (1 << 24))) - 0.25f;
        }

        return values;
    }

    private static void JxlRequireChecksum<T>(CheckContext context, string label, ReadOnlySpan<T> values, uint expected)
        where T : unmanaged
    {
        uint actual = Crc32.Compute(MemoryMarshal.AsBytes(values));
        context.Require(actual == expected, $"{label}: checksum {actual:X8}, not {expected:X8}.");
    }
}
