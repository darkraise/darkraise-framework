using System.Buffers;

namespace Darkraise.Text.Unicode;

// UAX #9 rule L2 in linear time. Reversing every maximal sequence of runs at or above each level, from the highest
// level down to the lowest odd one, is a tree: a node holds the runs of its own level and, as children, the maximal
// sequences above it. Every node above the root is reversed once for itself and once for each level it skips over
// its parent, so a child's order flips by the parity of the level step, and the root flips when its level is odd.
// Levels a line skips (a separator reset to level 0 between runs at level 124) make no node, so the tree has at most
// one node per run besides the root, and a line costs the same however deep its levels.
internal static class BidiReordering
{
    internal static BidiRun[] Reorder(ReadOnlySpan<byte> line, int start, ref long steps)
    {
        int runCount = 1;
        byte minimum = line[0];
        for (int i = 1; i < line.Length; i++)
        {
            if (line[i] != line[i - 1])
                runCount++;
            minimum = Math.Min(minimum, line[i]);
        }
        steps += line.Length;

        // Items: the runs first, then the nodes.
        int capacity = (3 * runCount) + 1;
        int[] intArray = ArrayPool<int>.Shared.Rent(6 * capacity);
        try
        {
            Span<int> ints = intArray.AsSpan(0, 6 * capacity);
            Span<int> runStart = ints[..capacity];
            Span<int> level = ints.Slice(capacity, capacity);
            Span<int> first = ints.Slice(2 * capacity, capacity);
            Span<int> last = ints.Slice(3 * capacity, capacity);
            Span<int> next = ints.Slice(4 * capacity, capacity);
            Span<int> previous = ints.Slice(5 * capacity, capacity);

            int run = 0;
            runStart[0] = 0;
            level[0] = line[0];
            for (int i = 1; i < line.Length; i++)
            {
                if (line[i] == line[i - 1])
                    continue;
                run++;
                runStart[run] = i;
                level[run] = line[i];
            }

            int items = runCount;
            int root = NewNode(minimum, ref items, level, first, last);
            Span<int> path = stackalloc int[BidiResolver.MaxDepth + 3];
            int depth = 0;
            path[0] = root;
            for (run = 0; run < runCount; run++)
            {
                steps++;
                int runLevel = level[run];
                while (level[path[depth]] > runLevel)
                {
                    steps++;
                    int closed = path[depth--];
                    if (level[path[depth]] >= runLevel)
                        continue;
                    int node = NewNode(runLevel, ref items, level, first, last);
                    ReplaceLastChild(path[depth], closed, node, first, last, next, previous);
                    Append(node, closed, first, last, next, previous);
                    path[++depth] = node;
                }
                if (level[path[depth]] < runLevel)
                {
                    int node = NewNode(runLevel, ref items, level, first, last);
                    Append(path[depth], node, first, last, next, previous);
                    path[++depth] = node;
                }
                Append(path[depth], run, first, last, next, previous);
            }

            var runs = new BidiRun[runCount];
            int emitted = 0;
            int[] stackArray = ArrayPool<int>.Shared.Rent(2 * items);
            try
            {
                Span<int> stack = stackArray.AsSpan(0, 2 * items);
                stack[0] = root;
                stack[1] = minimum & 1;
                int top = 1;
                while (top > 0)
                {
                    steps++;
                    top--;
                    int item = stack[2 * top];
                    int parity = stack[(2 * top) + 1];
                    if (item < runCount)
                    {
                        int end = item + 1 < runCount ? runStart[item + 1] : line.Length;
                        runs[emitted++] = new BidiRun(start + runStart[item], end - runStart[item], (byte)level[item]);
                        continue;
                    }
                    // Pushed so that they come off the stack in display order.
                    bool reversed = (parity & 1) != 0;
                    for (
                        int child = reversed ? first[item] : last[item];
                        child >= 0;
                        child = reversed ? next[child] : previous[child]
                    )
                    {
                        steps++;
                        stack[2 * top] = child;
                        stack[(2 * top) + 1] = child < runCount ? 0 : parity + level[child] - level[item];
                        top++;
                    }
                }
            }
            finally
            {
                ArrayPool<int>.Shared.Return(stackArray);
            }
            return runs;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(intArray);
        }
    }

    private static int NewNode(int nodeLevel, ref int items, Span<int> level, Span<int> first, Span<int> last)
    {
        int node = items++;
        level[node] = nodeLevel;
        first[node] = last[node] = -1;
        return node;
    }

    private static void Append(int parent, int item, Span<int> first, Span<int> last, Span<int> next, Span<int> previous)
    {
        previous[item] = last[parent];
        next[item] = -1;
        if (last[parent] < 0)
            first[parent] = item;
        else
            next[last[parent]] = item;
        last[parent] = item;
    }

    private static void ReplaceLastChild(
        int parent,
        int child,
        int replacement,
        Span<int> first,
        Span<int> last,
        Span<int> next,
        Span<int> previous
    )
    {
        int before = previous[child];
        previous[replacement] = before;
        next[replacement] = -1;
        if (before < 0)
            first[parent] = replacement;
        else
            next[before] = replacement;
        last[parent] = replacement;
    }
}
