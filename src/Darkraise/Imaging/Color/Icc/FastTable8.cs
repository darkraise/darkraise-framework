namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// A pipeline sampled over its source cube for 8-bit pixels: 33 points per axis for three source channels, 17 for
/// four, and every one of the 256 levels for a single channel. A pixel is then one interpolation in the table, or for
/// a single channel one lookup, instead of a run through every stage.
/// </summary>
internal sealed class FastTable8
{
    private static readonly int[] Packed = [0, 1, 2, 3];

    private readonly float[] _nodes;
    private readonly IccGrid? _grid;
    private readonly int _inputs;
    private readonly int _outputs;

    private FastTable8(float[] nodes, IccGrid? grid, int inputs, int outputs)
    {
        _nodes = nodes;
        _grid = grid;
        _inputs = inputs;
        _outputs = outputs;
    }

    /// <summary>The pipeline's results at the grid nodes, the first source channel varying slowest.</summary>
    public ReadOnlySpan<float> Nodes => _nodes;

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

        int rows = 1;
        for (int i = 1; i < inputs; i++)
            rows *= points;
        var nodes = new float[rows * points * outputs];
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
            Span<float> results = nodes.AsSpan(row * points * outputs, points * outputs);
            pipeline.Evaluate(device, results, points);
            if (target is null)
                continue;
            for (int i = 0; i < results.Length; i++)
                results[i] = target.FromDevice(i % outputs, results[i]);
        }

        if (inputs == 1)
            return new FastTable8(nodes, null, inputs, outputs);
        var axes = new int[inputs];
        Array.Fill(axes, points);
        return new FastTable8(nodes, new IccGrid(axes, outputs, nodes, trilinear: false), inputs, outputs);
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
        int inputs = _inputs;
        int outputs = _outputs;
        if (source.Length < (long)pixelCount * sourceStride)
            throw new ArgumentException("The source holds fewer than pixelCount pixels.", nameof(source));
        if (destination.Length < (long)pixelCount * targetStride)
            throw new ArgumentException("The destination holds fewer than pixelCount pixels.", nameof(destination));

        Span<float> device = stackalloc float[inputs];
        Span<float> result = stackalloc float[outputs];
        for (int pixel = 0; pixel < pixelCount; pixel++)
        {
            ReadOnlySpan<byte> from = source.Slice(pixel * sourceStride, sourceStride);
            ReadOnlySpan<float> values = result;
            if (_grid is null)
            {
                values = _nodes.AsSpan(from[sourceOrder[0]] * outputs, outputs);
            }
            else
            {
                for (int i = 0; i < inputs; i++)
                    device[i] = from[sourceOrder[i]] / 255f;
                _grid.Evaluate(device, result);
            }

            Span<byte> to = destination.Slice(pixel * targetStride, targetStride);
            for (int i = 0; i < outputs; i++)
            {
                float level = (values[i] * 255f) + 0.5f;
                to[targetOrder[i]] =
                    level <= 0f ? (byte)0
                    : level >= 255f ? (byte)255
                    : (byte)level;
            }
        }
    }
}
