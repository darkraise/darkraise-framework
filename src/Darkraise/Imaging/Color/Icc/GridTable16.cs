using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// The conversion from a table profile to a matrix RGB one, compiled: the source's input curves as one table of words,
/// its grid with a node's three words in one vector, its output curves, every matrix between the two profiles as one,
/// and the target's curves as <see cref="CurveValues"/>. The grid is LittleCMS's fixed point as <see cref="IccGrid"/>
/// evaluates it; only the matrices are joined, in single precision.
/// </summary>
internal sealed class GridTable16
{
    private const int Words = 65536;

    // 1 MiB of nodes: with the curve tables of both sides a transform stays under the 2 MiB a sink reserves for one.
    private const int MaxNodes = 65536;

    private readonly ushort[]?[] _inputs; // a word through each input curve; null for one that changes nothing
    private readonly ushort[]?[] _outputs;
    private readonly Vector128<int>[] _nodes;
    private readonly int[] _last; // the last node of each axis
    private readonly int[] _steps;
    private readonly Vector128<float> _fromRed;
    private readonly Vector128<float> _fromGreen;
    private readonly Vector128<float> _fromBlue;
    private readonly Vector128<float> _offset;
    private readonly CurveValues[] _curves;

    private GridTable16(
        ushort[]?[] inputs,
        IccGrid grid,
        ushort[]?[] outputs,
        double[] matrix,
        double[] offset,
        CurveValues[] curves
    )
    {
        _inputs = inputs;
        _outputs = outputs;
        _curves = curves;
        ReadOnlySpan<int> points = grid.Points;
        ReadOnlySpan<ushort> words = grid.Words;
        _last = [points[0] - 1, points[1] - 1, points[2] - 1];
        _steps = [points[1] * points[2], points[2], 1];
        _nodes = new Vector128<int>[points[0] * points[1] * points[2]];
        for (int i = 0; i < _nodes.Length; i++)
            _nodes[i] = Vector128.Create(words[i * 3], words[(i * 3) + 1], words[(i * 3) + 2], 0);

        // The curves hand over words; the matrices were written for values in 0..1.
        Vector128<float> Column(int i) =>
            Vector128.Create(
                (float)(matrix[i] / 65535.0),
                (float)(matrix[3 + i] / 65535.0),
                (float)(matrix[6 + i] / 65535.0),
                0f
            );
        _fromRed = Column(0);
        _fromGreen = Column(1);
        _fromBlue = Column(2);
        _offset = Vector128.Create((float)offset[0], (float)offset[1], (float)offset[2], 0f);
    }

    /// <summary>
    /// The table of a pipeline to an integer format, or null when the pipeline is not input curves, a grid of three
    /// inputs, output curves, matrices and tone curves, its grid is too large or a target curve has no table.
    /// </summary>
    public static GridTable16? Build(IccPipeline pipeline)
    {
        ReadOnlySpan<IccStage> stages = pipeline.Stages;
        if (
            stages.Length < 4
            || stages[0] is not IccTableCurves inputs
            || stages[1] is not IccGrid { OutputChannels: 3, IsTrilinear: false } grid
            || grid.InputChannels != 3
            || grid.Words.Length / 3 > MaxNodes
            || stages[2] is not IccTableCurves outputs
            || stages[^1] is not IccToneCurveStage target
        )
            return null;

        double[] matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        double[] offset = [0, 0, 0];
        foreach (IccStage stage in stages[3..^1])
        {
            if (stage is not IccMatrixStage next)
                return null;
            next.JoinTo(ref matrix, ref offset);
        }
        if (target.TargetTables() is not { } curves)
            return null;
        return new GridTable16(Sampled(inputs), grid, Sampled(outputs), matrix, offset, curves);
    }

    /// <summary>
    /// Converts the colour of pixels whose channels are plain 16-bit samples on both sides; the strides are in
    /// samples, and a sample that no order names is left alone.
    /// </summary>
    public void Transform(
        ReadOnlySpan<ushort> source,
        int sourceStride,
        ReadOnlySpan<int> sourceOrder,
        Span<ushort> destination,
        int targetStride,
        ReadOnlySpan<int> targetOrder,
        int pixelCount
    )
    {
        (int sr, int sg, int sb) = (sourceOrder[0], sourceOrder[1], sourceOrder[2]);
        (int tr, int tg, int tb) = (targetOrder[0], targetOrder[1], targetOrder[2]);
        CurveValues red = _curves[0],
            green = _curves[1],
            blue = _curves[2];
        for (int pixel = 0; pixel < pixelCount; pixel++)
        {
            ReadOnlySpan<ushort> from = source.Slice(pixel * sourceStride, sourceStride);
            Vector128<float> linear = Linear(from[sr], from[sg], from[sb]);
            Span<ushort> to = destination.Slice(pixel * targetStride, targetStride);
            // CurveValues gives 0..1, so the levels need no clamp.
            Vector128<int> levels = Vector128.ConvertToInt32(Vector128.Round(CurveValues.At(red, green, blue, linear) * 65535f));
            to[tr] = (ushort)levels.ToScalar();
            to[tg] = (ushort)levels.GetElement(1);
            to[tb] = (ushort)levels.GetElement(2);
        }
    }

    /// <summary>Converts pixels of three source values into the three target values, all of them in 0..1.</summary>
    public void Transform(ReadOnlySpan<float> source, Span<float> destination, int pixelCount)
    {
        for (int pixel = 0; pixel < pixelCount; pixel++)
        {
            ReadOnlySpan<float> from = source.Slice(pixel * 3, 3);
            Vector128<float> linear = Linear(IccWords.FromUnit(from[0]), IccWords.FromUnit(from[1]), IccWords.FromUnit(from[2]));
            Vector128<float> values = CurveValues.At(_curves[0], _curves[1], _curves[2], linear);
            Span<float> to = destination.Slice(pixel * 3, 3);
            to[0] = values.ToScalar();
            to[1] = values.GetElement(1);
            to[2] = values.GetElement(2);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector128<float> Linear(int red, int green, int blue)
    {
        long x = Key(0, red, out int origin);
        long y = Key(1, green, out int at);
        origin += at;
        long z = Key(2, blue, out at);
        origin += at;
        GridWalk.Order(x, y, z, out long most, out long middle, out long least);

        Vector128<int>[] nodes = _nodes;
        Vector128<int> c0 = nodes[origin];
        origin += GridWalk.Step(most);
        Vector128<int> c1 = nodes[origin];
        origin += GridWalk.Step(middle);
        Vector128<int> c2 = nodes[origin];
        origin += GridWalk.Step(least);
        Vector128<int> c3 = nodes[origin];

        // The sums wrap in 32 bits as LittleCMS's do.
        Vector128<int> rest =
            ((c1 - c0) * GridWalk.Rest(most))
            + ((c2 - c1) * GridWalk.Rest(middle))
            + ((c3 - c2) * GridWalk.Rest(least))
            + Vector128.Create(0x8001);
        Vector128<int> words = (c0 + ((rest + (rest >> 16)) >> 16)) & Vector128.Create(0xFFFF);
        if (_outputs[0] is not null || _outputs[1] is not null || _outputs[2] is not null)
            words = Vector128.Create(
                Through(_outputs[0], words.ToScalar()),
                Through(_outputs[1], words.GetElement(1)),
                Through(_outputs[2], words.GetElement(2)),
                0
            );
        Vector128<float> values = Vector128.ConvertToSingle(words);
        return (_fromRed * Vector128.Shuffle(values, Vector128.Create(0, 0, 0, 0)))
            + (_fromGreen * Vector128.Shuffle(values, Vector128.Create(1, 1, 1, 1)))
            + (_fromBlue * Vector128.Shuffle(values, Vector128.Create(2, 2, 2, 2)))
            + _offset;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long Key(int axis, int word, out int origin)
    {
        word = Through(_inputs[axis], word);
        int step = _steps[axis];
        uint product = (uint)(word * _last[axis]);
        uint position = product + ((product + 0x7FFF) / 0xFFFF);
        origin = (int)(position >> 16) * step;
        // The last word stands on the last node, which has none after it.
        return GridWalk.Key((int)(position & 0xFFFF), word == 0xFFFF ? 0 : step);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Through(ushort[]? table, int word) => table is null ? word : table[word];

    // Channels that share a curve share its table.
    private static ushort[]?[] Sampled(IccTableCurves curves)
    {
        var sampled = new ushort[]?[3];
        for (int channel = 0; channel < 3; channel++)
        {
            ReadOnlySpan<ushort> curve = curves.Table(channel);
            int same = 0;
            while (same < channel && !curve.SequenceEqual(curves.Table(same)))
                same++;
            sampled[channel] = same < channel ? sampled[same] : Sample(curves, channel);
        }
        return sampled;
    }

    private static ushort[]? Sample(IccTableCurves curves, int channel)
    {
        var table = new ushort[Words];
        bool identity = true;
        for (int word = 0; word < table.Length; word++)
        {
            table[word] = (ushort)curves.Word(channel, word);
            identity &= table[word] == word;
        }
        return identity ? null : table;
    }
}
