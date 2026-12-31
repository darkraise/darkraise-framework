// Ported from djvu-rs 0.43.0 (crate djvu-jb2), MIT License, Copyright (c) 2026 Lev Matyushkin.

namespace Darkraise.Documents.Djvu.Coding;

/// <summary>
/// A kind of number of the masks. Its bits are the ways through a tree that grows as numbers are read, with a state in each
/// node (DjVu 3 specification, appendix 2).
/// </summary>
internal sealed class ZpNumber
{
    internal const int Most = 262_142;
    internal const int Least = -262_143;

    private readonly List<int> _children = [0, 0];
    private byte[] _states = new byte[32];

    /// <summary>Reads a number between two others.</summary>
    internal int Read(ref ZpDecoder decoder, int low, int high)
    {
        // First whether it is negative, then how many bits it has, then the bits.
        bool isNegative = false;
        int cutoff = 0,
            phase = 1,
            node = 0;
        uint range = uint.MaxValue;
        while (range != 1)
        {
            bool isAbove = low >= cutoff || (high >= cutoff && decoder.Read(ref _states[node]));
            node = Child(node, isAbove);
            switch (phase)
            {
                case 1:
                    isNegative = !isAbove;
                    if (isNegative)
                        (low, high) = (-high - 1, -low - 1);
                    phase = 2;
                    cutoff = 1;
                    break;
                case 2 when isAbove:
                    cutoff = (cutoff * 2) + 1;
                    break;
                case 2:
                    phase = 3;
                    range = (uint)((cutoff + 1) / 2);
                    cutoff = range == 1 ? 0 : cutoff - (int)(range / 2);
                    break;
                default:
                    range = Math.Max(range / 2, 1);
                    if (range != 1)
                        cutoff += isAbove ? (int)(range / 2) : -(int)(range / 2);
                    else if (!isAbove)
                        cutoff--;
                    break;
            }
        }

        return isNegative ? -cutoff - 1 : cutoff;
    }

    private int Child(int node, bool isAbove)
    {
        int place = (node * 2) + (isAbove ? 1 : 0),
            child = _children[place];
        if (child != 0)
            return child;
        child = _children.Count / 2;
        _children.Add(0);
        _children.Add(0);
        _children[place] = child;
        if (child == _states.Length)
            Array.Resize(ref _states, child * 2);
        return child;
    }
}
