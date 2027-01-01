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
        return rows switch
        {
            1 => new(IsTile: false, Group: 64, Rows: 1, Outputs: 4, 0, 0),
            2 => new(IsTile: false, Group: 64, Rows: 2, Outputs: 4, 0, 0),
            <= 4 => new(IsTile: false, Group: 32, Rows: 4, Outputs: 4, 0, 0),
            _ => new(IsTile: false, Group: 32, Rows: 8, Outputs: 4, 0, 0),
        };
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
}
