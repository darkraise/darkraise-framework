using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Vulkan.Plans;

/// <summary>How a product is cut into groups. The numbers were the fastest of those measured on an RTX 2060.</summary>
/// <param name="IsTile">Whether a group keeps its rows and weights in its own memory while it works on them.</param>
/// <param name="Group">The invocations of a group.</param>
/// <param name="Rows">The rows of a group.</param>
/// <param name="Outputs">The outputs of a group, a multiple of four.</param>
/// <param name="BlockRows">The rows of which an invocation of a tile makes the sums.</param>
/// <param name="BlockOutputs">The outputs of which it does.</param>
internal readonly record struct ProductShape(bool IsTile, uint Group, uint Rows, uint Outputs, uint BlockRows, uint BlockOutputs)
{
    /// <summary>The columns of a row that are rounded together for a weight in blocks.</summary>
    internal const int PartColumns = 256;

    // The sums that a group may keep for each 256 columns until it adds them up.
    private const long MostTerms = 4096;

    // Large tiles would leave most of a card idle below so many results.
    private const long MostForSmallTiles = 64 << 10;

    // With fewer groups a part of the card is idle.
    private const long EnoughTiles = 128;

    // A tile that is not full does the work of a full one.
    private const int FewRows = 8;

    internal static ProductShape For(int rows, int outputs)
    {
        long blocks = ((long)outputs + 63) / 64;
        if (rows > 16 && ((long)rows + 31) / 32 * blocks >= 2 * EnoughTiles)
            return new(IsTile: true, Group: 32, Rows: 32, Outputs: 64, BlockRows: 8, BlockOutputs: 8);
        if (rows > FewRows && ((long)rows + 15) / 16 * blocks >= EnoughTiles)
            return new(IsTile: true, Group: 32, Rows: 16, Outputs: 64, BlockRows: 8, BlockOutputs: 4);
        uint atOnce = RowOutputsFor(outputs);
        ProductShape shape = rows switch
        {
            1 => new(IsTile: false, Group: 64, Rows: 1, Outputs: atOnce, 0, 0),
            2 => new(IsTile: false, Group: 64, Rows: 2, Outputs: atOnce, 0, 0),
            <= 4 => new(IsTile: false, Group: 32, Rows: 4, Outputs: atOnce, 0, 0),
            _ => new(IsTile: false, Group: 32, Rows: 8, Outputs: atOnce, 0, 0),
        };
        // Each invocation may leave a sum for every row and output.
        while ((long)shape.Group * shape.Rows * shape.Outputs * sizeof(float) > PlanCompiler.LeastGroupMemory)
            shape = shape.Rows > 1 ? shape with { Rows = shape.Rows / 2 } : shape with { Group = shape.Group / 2 };
        return shape;
    }

    /// <summary>For rows and weights of 8 bits, of which a card with an instruction for them multiplies four at once.</summary>
    internal static ProductShape ForIntegers(int rows, int outputs)
    {
        ProductShape shape = For(rows, outputs);
        // These tiles are so quick that they pay as soon as they are full.
        return shape is { IsTile: true, Rows: 32 } || rows <= FewRows
            ? shape
            : new(IsTile: true, Group: 16, Rows: 16, Outputs: 32, BlockRows: 4, BlockOutputs: 8);
    }

    /// <summary>For weights in blocks and rows of 8 bits, on such a card.</summary>
    internal static ProductShape ForBlocks(TensorType type, int rows, int columns, int outputs)
    {
        if (rows > 32 && (long)rows * outputs > MostForSmallTiles)
            // A group holds twice as many columns of Q6_K at once, and has no room for more outputs.
            return type == TensorType.Q6_K
                ? new(IsTile: true, Group: 32, Rows: 32, Outputs: 64, BlockRows: 8, BlockOutputs: 8)
                : new(IsTile: true, Group: 64, Rows: 32, Outputs: 128, BlockRows: 8, BlockOutputs: 8);
        if (rows > FewRows)
            return new(IsTile: true, Group: 32, Rows: 16, Outputs: 64, BlockRows: 4, BlockOutputs: 8);
        uint atOnce = RowOutputsFor(outputs),
            together = rows <= 2 ? (uint)rows
            : rows <= 4 ? 4u
            : FewRows;
        long parts = ((long)columns + PartColumns - 1) / PartColumns;
        while (together > 1 && together * atOnce * parts > MostTerms)
            together /= 2;
        return new(IsTile: false, Group: 32, Rows: together, Outputs: atOnce, 0, 0);
    }

    // Few at a time are the fastest, but a dimension of a call has an end.
    private static uint RowOutputsFor(int outputs)
    {
        uint atOnce = 4;
        while (outputs > (long)atOnce * PlanCompiler.MostGroups)
            atOnce *= 2;
        return atOnce;
    }
}
