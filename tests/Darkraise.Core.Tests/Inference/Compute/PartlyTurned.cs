using Darkraise.Inference.Compute;

namespace Darkraise.Tests.Inference.Compute;

/// <summary>
/// Heads of which only some columns are turned. These have the bits of heads that have just those columns, and the others those
/// that they had.
/// </summary>
internal sealed class PartlyTurned
{
    private readonly GraphValue _before;
    private readonly int _headWidth;
    private readonly List<(GraphValue Partly, GraphValue[] Alone, int Width)> _turned = [];

    internal PartlyTurned(GraphBuilder builder, GraphValue x, GraphValue positions, int headWidth)
    {
        _headWidth = headWidth;
        _before = builder.Slice("before", x, 0, x.Columns);
        builder.Output(_before);
        foreach (int width in new[] { headWidth / 4, headWidth / 2, headWidth - 2, headWidth }.Select(width => width & -2))
        {
            if (width == 0)
                continue;
            GraphValue frequencies = builder.Constant(
                "some",
                width / 2,
                Enumerable.Range(0, width / 2).Select(i => 1f / (i + 1)).ToArray()
            );
            GraphValue partly = builder.Rotate($"{width} turned", x, positions, frequencies, headWidth, 1.1f, width);
            builder.Output(partly);
            GraphValue[] alone =
            [
                .. Enumerable
                    .Range(0, x.Columns / headWidth)
                    .Select(head => builder.Slice("head", x, head * headWidth, width))
                    .Select(head => builder.Rotate($"{width} alone", head, positions, frequencies, width, 1.1f)),
            ];
            foreach (GraphValue head in alone)
                builder.Output(head);
            _turned.Add((partly, alone, width));
        }
    }

    internal void RequireSameBits(IComputePlan plan)
    {
        float[] before = plan.Read(_before).ToArray();
        foreach ((GraphValue partly, GraphValue[] alone, int width) in _turned)
        {
            float[] actual = plan.Read(partly).ToArray();
            float[][] heads = [.. alone.Select(head => plan.Read(head).ToArray())];
            for (int i = 0; i < actual.Length; i++)
            {
                int row = i / partly.Columns,
                    column = i % _headWidth;
                float expected = column < width ? heads[i % partly.Columns / _headWidth][row * width + column] : before[i];
                Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(actual[i]));
            }
        }
    }
}
