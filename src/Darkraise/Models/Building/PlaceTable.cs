using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>
/// Values typed one by one over the length and the width of a shape: lines, each at its place along it, whose values stand at
/// even steps across. In between they are mixed, and the first and the last line hold beyond them.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class PlaceTable
{
    private const int MostAcross = 4096;

    private readonly double[] _along;
    private readonly Vector4[][] _lines;

    /// <param name="table">The lines by their place along the shape.</param>
    /// <param name="read">Reads one value; up to four numbers are mixed at once.</param>
    public PlaceTable(FileNode table, Func<FileNode, Vector4> read)
    {
        var lines = new SortedList<double, Vector4[]>();
        foreach ((string key, FileNode value) in Shape.ReadTable(table))
        {
            double along = value.KeyNumber(key, "a share of the length", 0, 1);
            if (!lines.TryAdd(along, [.. value.Items(MostAcross, 1).Select(read)]))
                throw value.Refuse("this place is given twice");
        }

        if (lines.Count == 0)
            throw table.Refuse("at least one line is needed");
        _along = [.. lines.Keys];
        _lines = [.. lines.Values];
    }

    public Vector4 At(double along, double across)
    {
        int next = Array.BinarySearch(_along, along);
        next = next < 0 ? ~next : next;
        if (next == 0 || next == _along.Length)
            return Across(_lines[Math.Min(next, _along.Length - 1)], across);
        double share = (along - _along[next - 1]) / (_along[next] - _along[next - 1]);
        return Mix(Across(_lines[next - 1], across), Across(_lines[next], across), share);
    }

    private static Vector4 Across(Vector4[] line, double across)
    {
        double at = Math.Clamp(across, 0, 1) * (line.Length - 1);
        int before = Math.Min((int)at, Math.Max(0, line.Length - 2));
        return line.Length == 1 ? line[0] : Mix(line[before], line[before + 1], at - before);
    }

    private static Vector4 Mix(Vector4 a, Vector4 b, double share) => (a * (float)(1 - share)) + (b * (float)share);
}
