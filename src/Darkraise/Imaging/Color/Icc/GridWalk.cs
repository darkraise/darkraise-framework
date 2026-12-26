using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// The corners of a grid cell's tetrahedron, without a branch: each axis is a key, its position within the cell above
/// the distance to its next node, so ordering the keys orders the steps from the cell's first corner to its last.
/// </summary>
internal static class GridWalk
{
    /// <summary>The key of an axis; <paramref name="rest"/> is a fraction whose order as an integer is its order.</summary>
    public static long Key(int rest, int step) => ((long)rest << 32) | (uint)step;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Order(long x, long y, long z, out long most, out long middle, out long least)
    {
        long high = Math.Max(x, y);
        long low = Math.Min(x, y);
        most = Math.Max(high, z);
        long rest = Math.Min(high, z);
        middle = Math.Max(low, rest);
        least = Math.Min(low, rest);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Step(long key) => (int)key;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Rest(long key) => (int)(key >> 32);
}
