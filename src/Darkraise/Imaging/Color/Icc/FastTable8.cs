using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// A pipeline sampled over its source cube for 8-bit pixels: 33 points per axis for three source channels, 17 for
/// four, and every one of the 256 levels for a single channel. A pixel is then one interpolation in the table, or for
/// a single channel one lookup, instead of a run through every stage. When the target's last stage is its tone
/// curves (a matrix RGB or a gray target), the table holds the values before that stage and each pixel runs the stage
/// after the interpolation: interpolating across a steep curve (sRGB's slope near black) costs several levels.
/// </summary>
internal sealed class FastTable8
{
    private static readonly int[] Packed = [0, 1, 2, 3];

    // A node's one to four values in one vector.
    private readonly Vector128<float>[] _nodes;
    private readonly int _nodeValues;
    private readonly int _inputs;
    private readonly int _outputs;

    // For each source channel and level, the distance to the node below it and its GridWalk key.
    private readonly int[] _origins;
    private readonly long[] _keys;

    private readonly IccStage? _curves;
    private readonly CurveLevels8[]? _levels; // the curves' levels, when they have tables
    private readonly PixelCodec? _target;

    private FastTable8(float[] nodes, int points, int inputs, int outputs, IccStage? curves, PixelCodec? target)
    {
        _inputs = inputs;
        _outputs = outputs;
        _curves = curves;
        _levels = (curves as IccToneCurveStage)?.TargetLevels();
        _target = target;
        _nodeValues = curves?.InputChannels ?? outputs;
        NodeValues = nodes.Length;
        _nodes = new Vector128<float>[nodes.Length / _nodeValues];
        Span<float> node = stackalloc float[4];
        for (int i = 0; i < _nodes.Length; i++)
        {
            nodes.AsSpan(i * _nodeValues, _nodeValues).CopyTo(node);
            _nodes[i] = Vector128.Create<float>(node);
        }

        _origins = new int[inputs * 256];
        _keys = new long[inputs * 256];
        int step = 1;
        for (int input = inputs - 1; input >= 0; input--)
        {
            for (int level = 0; level < 256; level++)
            {
                float position = level / 255f * (points - 1);
                int cell = (int)position;
                _origins[(input * 256) + level] = cell * step;
                // The last level stands on the last node, which has none after it.
                _keys[(input * 256) + level] = GridWalk.Key(
                    BitConverter.SingleToInt32Bits(position - cell),
                    level == 255 ? 0 : step
                );
            }
            step *= points;
        }
    }

    /// <summary>
    /// How many values the nodes hold: the pipeline's results, or for a target whose curves run per pixel the values
    /// before those curves.
    /// </summary>
    public int NodeValues { get; }

    public static FastTable8 Build(IccPipeline pipeline) => Build(pipeline, null, null);

    /// <summary>
    /// The table of a pipeline between two 8-bit formats: a node's source channels are the device values of the
    /// stored samples, and its results are the samples to store, so an encoding (Lab, inverted CMYK) costs a pixel
    /// nothing. A null codec stores device values as they are.
    /// </summary>
    public static FastTable8 Build(IccPipeline pipeline, PixelCodec? source, PixelCodec? target)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        int inputs = pipeline.SourceChannels;
        int outputs = pipeline.TargetChannels;
        int points = inputs switch
        {
            1 => 256,
            3 => 33,
            4 => 17,
            _ => throw new ArgumentException("A fast table covers one, three or four source channels.", nameof(pipeline)),
        };

        IccStage? curves = null;
        if (
            inputs > 1
            && pipeline.WithoutLast(out IccStage final) is { } head
            && final is IccToneCurveStage or IccGrayOutputStage
        )
        {
            curves = final;
            pipeline = head;
        }
        int tableOutputs = pipeline.TargetChannels;

        int rows = 1;
        for (int i = 1; i < inputs; i++)
            rows *= points;
        var nodes = new float[rows * points * tableOutputs];
        var device = new float[points * inputs];
        var index = new int[inputs];
        for (int row = 0; row < rows; row++)
        {
            int rest = row;
            for (int i = inputs - 2; i >= 0; i--)
            {
                index[i] = rest % points;
                rest /= points;
            }
            for (int last = 0; last < points; last++)
            {
                index[inputs - 1] = last;
                for (int i = 0; i < inputs; i++)
                {
                    float stored = index[i] / (float)(points - 1);
                    device[(last * inputs) + i] = source is null ? stored : source.ToDevice(i, stored);
                }
            }
            Span<float> results = nodes.AsSpan(row * points * tableOutputs, points * tableOutputs);
            pipeline.Evaluate(device, results, points);
            if (target is null || curves is not null)
                continue;
            for (int i = 0; i < results.Length; i++)
                results[i] = target.FromDevice(i % outputs, results[i]);
        }

        return new FastTable8(nodes, points, inputs, outputs, curves, curves is null ? null : target);
    }

    /// <summary>Converts <paramref name="pixelCount"/> pixels of 8-bit source channels into 8-bit target channels.</summary>
    public void Transform(ReadOnlySpan<byte> source, Span<byte> destination, int pixelCount) =>
        Transform(source, _inputs, Packed, destination, _outputs, Packed, pixelCount);

    /// <summary>
    /// Converts <paramref name="pixelCount"/> pixels whose channels sit anywhere in a pixel: a stride is a pixel's
    /// bytes, and an order gives the byte within the pixel of each of the pipeline's channels. Bytes of a pixel that
    /// no channel names are left alone.
    /// </summary>
    public void Transform(
        ReadOnlySpan<byte> source,
        int sourceStride,
        ReadOnlySpan<int> sourceOrder,
        Span<byte> destination,
        int targetStride,
        ReadOnlySpan<int> targetOrder,
        int pixelCount
    )
    {
        if (source.Length < (long)pixelCount * sourceStride)
            throw new ArgumentException("The source holds fewer than pixelCount pixels.", nameof(source));
        if (destination.Length < (long)pixelCount * targetStride)
            throw new ArgumentException("The destination holds fewer than pixelCount pixels.", nameof(destination));

        for (int pixel = 0; pixel < pixelCount; pixel++)
        {
            ReadOnlySpan<byte> from = source.Slice(pixel * sourceStride, sourceStride);
            Vector128<float> values = _inputs switch
            {
                1 => _nodes[from[sourceOrder[0]]],
                3 => Cube(from[sourceOrder[0]], from[sourceOrder[1]], from[sourceOrder[2]]),
                _ => Hypercube(from[sourceOrder[0]], from[sourceOrder[1]], from[sourceOrder[2]], from[sourceOrder[3]]),
            };
            Span<byte> to = destination.Slice(pixel * targetStride, targetStride);
            if (_levels is { } levels)
            {
                (to[targetOrder[0]], to[targetOrder[1]], to[targetOrder[2]]) = CurveLevels8.At(
                    levels[0],
                    levels[1],
                    levels[2],
                    values
                );
                continue;
            }

            if (_curves is not null)
                values = Curved(values);
            // The clamps come before the conversion, so a NaN and a negative value read zero.
            Vector128<float> level = (values * 255f) + Vector128.Create(0.5f);
            level = Vector128.ConditionalSelect(
                Vector128.GreaterThan(level, Vector128<float>.Zero),
                level,
                Vector128<float>.Zero
            );
            level = Vector128.ConditionalSelect(Vector128.LessThan(level, Vector128.Create(255f)), level, Vector128.Create(255f));
            Vector128<int> rounded = Vector128.ConvertToInt32(level);
            for (int i = 0; i < _outputs; i++)
                to[targetOrder[i]] = (byte)rounded.GetElement(i);
        }
    }

    private Vector128<float> Curved(Vector128<float> values)
    {
        Span<float> before = stackalloc float[4];
        Span<float> after = stackalloc float[4];
        values.CopyTo(before);
        _curves!.Evaluate(before[.._nodeValues], after[.._outputs]);
        if (_target is not null)
        {
            for (int i = 0; i < _outputs; i++)
                after[i] = _target.FromDevice(i, after[i]);
        }
        return Vector128.Create<float>(after);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector128<float> Cube(int x, int y, int z)
    {
        GridWalk.Order(_keys[x], _keys[256 + y], _keys[512 + z], out long most, out long middle, out long least);
        return Tetrahedron(_origins[x] + _origins[256 + y] + _origins[512 + z], most, middle, least);
    }

    // Linear along the first channel between two tetrahedral results over the other three.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector128<float> Hypercube(int k, int x, int y, int z)
    {
        GridWalk.Order(_keys[256 + x], _keys[512 + y], _keys[768 + z], out long most, out long middle, out long least);
        int origin = _origins[k] + _origins[256 + x] + _origins[512 + y] + _origins[768 + z];
        Vector128<float> low = Tetrahedron(origin, most, middle, least);
        Vector128<float> high = Tetrahedron(origin + GridWalk.Step(_keys[k]), most, middle, least);
        return low + ((high - low) * Rest(_keys[k]));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector128<float> Tetrahedron(int origin, long most, long middle, long least)
    {
        Vector128<float>[] nodes = _nodes;
        Vector128<float> c0 = nodes[origin];
        origin += GridWalk.Step(most);
        Vector128<float> c1 = nodes[origin];
        origin += GridWalk.Step(middle);
        Vector128<float> c2 = nodes[origin];
        Vector128<float> c3 = nodes[origin + GridWalk.Step(least)];
        return c0 + ((c1 - c0) * Rest(most)) + ((c2 - c1) * Rest(middle)) + ((c3 - c2) * Rest(least));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Rest(long key) => BitConverter.Int32BitsToSingle(GridWalk.Rest(key));
}
