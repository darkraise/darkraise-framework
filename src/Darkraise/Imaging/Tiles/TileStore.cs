using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Memory;

namespace Darkraise.Imaging.Tiles;

internal sealed class TileStore
{
    public required TileBufferPool Pool { get; init; }
    public required UniformValueTable Interns { get; init; }
    public required MemoryManager Memory { get; init; }
    public required EngineDiagnostics Diagnostics { get; init; }

    public static TileStore CreateForTests(long budgetBytes)
    {
        var memory = new MemoryManager(budgetBytes);
        return new TileStore
        {
            Pool = new TileBufferPool(memory),
            Interns = new UniformValueTable(),
            Memory = memory,
            Diagnostics = new EngineDiagnostics(),
        };
    }
}
