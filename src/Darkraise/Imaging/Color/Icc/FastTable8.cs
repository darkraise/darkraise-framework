namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// A pipeline sampled over its source cube for 8-bit pixels: 33 points per axis for three source channels, 17 for
/// four. A pixel is then one interpolation in the table instead of a run through every stage.
/// </summary>
internal sealed class FastTable8
{
    private readonly float[] _nodes;
    private readonly IccGrid _grid;

    private FastTable8(float[] nodes, IccGrid grid)
    {
        _nodes = nodes;
        _grid = grid;
    }

    /// <summary>The pipeline's results at the grid nodes, the first source channel varying slowest.</summary>
    public ReadOnlySpan<float> Nodes => _nodes;

    public static FastTable8 Build(IccPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        int inputs = pipeline.SourceChannels;
        int outputs = pipeline.TargetChannels;
        int points = inputs switch
        {
            3 => 33,
            4 => 17,
            _ => throw new ArgumentException("A fast table covers three or four source channels.", nameof(pipeline)),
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
                    device[(last * inputs) + i] = index[i] / (float)(points - 1);
            }
            pipeline.Evaluate(device, nodes.AsSpan(row * points * outputs, points * outputs), points);
        }

        var axes = new int[inputs];
        Array.Fill(axes, points);
        return new FastTable8(nodes, new IccGrid(axes, outputs, nodes, trilinear: false));
    }

    /// <summary>Converts <paramref name="pixelCount"/> pixels of 8-bit source channels into 8-bit target channels.</summary>
    public void Transform(ReadOnlySpan<byte> source, Span<byte> destination, int pixelCount)
    {
        int inputs = _grid.InputChannels;
        int outputs = _grid.OutputChannels;
        if (source.Length < (long)pixelCount * inputs)
            throw new ArgumentException("The source holds fewer than pixelCount pixels.", nameof(source));
        if (destination.Length < (long)pixelCount * outputs)
            throw new ArgumentException("The destination holds fewer than pixelCount pixels.", nameof(destination));

        Span<float> device = stackalloc float[inputs];
        Span<float> result = stackalloc float[outputs];
        for (int pixel = 0; pixel < pixelCount; pixel++)
        {
            for (int i = 0; i < inputs; i++)
                device[i] = source[(pixel * inputs) + i] / 255f;
            _grid.Evaluate(device, result);
            for (int i = 0; i < outputs; i++)
            {
                float level = (result[i] * 255f) + 0.5f;
                destination[(pixel * outputs) + i] =
                    level <= 0f ? (byte)0
                    : level >= 255f ? (byte)255
                    : (byte)level;
            }
        }
    }
}
