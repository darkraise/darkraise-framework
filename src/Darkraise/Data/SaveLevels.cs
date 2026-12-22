using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>Splits a save's ordered commands into batches, a round trip per dependency level (spec §3.5).</summary>
[Experimental("DRDATA001")]
internal static class SaveLevels
{
    /// <summary>
    /// Reorders <paramref name="commands"/> by level, keeping their order within a level and renumbering their
    /// positions, and returns the end of each batch: a command that refers to a read-back value goes into a later batch
    /// than the command reading it back, and a batch closes at <paramref name="maxStatements"/> statements or before its
    /// estimated size passes <paramref name="maxBytes"/> (a single statement over it goes alone). A save that needs no
    /// read-back value of its own keeps its order and today's batches. Each of <paramref name="chains"/> is one unit:
    /// its members refer to each other within its statement, share one level, stay together (their
    /// <see cref="SaveChain.Start"/> renumbered) and count as their own number of statements.
    /// </summary>
    /// <param name="commands">The commands in dependency order, as <see cref="SaveGraph.Order"/> returns them.</param>
    /// <param name="maxStatements">The most statements in one batch.</param>
    /// <param name="maxBytes">The largest estimated size of one batch's parameters.</param>
    /// <param name="chains">The save's chains, by <see cref="SaveChain.Build"/>, ordered by position.</param>
    /// <returns>The exclusive end position of each batch, in order.</returns>
    public static List<int> Split(List<SaveCommand> commands, int maxStatements, long maxBytes, List<SaveChain>? chains = null)
    {
        // The end of the unit each position starts: a chain's members are one unit.
        int[] unitEnd = new int[commands.Count];
        for (int i = 0; i < unitEnd.Length; i++)
            unitEnd[i] = i + 1;
        foreach (SaveChain chain in chains ?? [])
            unitEnd[chain.Start] = chain.End;

        // A command's level is its predecessors' highest, one more past a command whose read-back it sends; the order is
        // topological, so every predecessor and source has its level already, and a stable sort by level keeps each edge.
        // A chain's members take its highest level once its last member has one: they are contiguous.
        int[] level = new int[commands.Count];
        int unitStart = 0;
        for (int i = 0; i < commands.Count; i++)
        {
            if (i == unitEnd[unitStart])
                unitStart = i;
            int end = unitEnd[unitStart];
            SaveCommand command = commands[i];
            foreach (int before in command.PrecedingCommands)
                level[i] = Math.Max(level[i], level[before]);
            foreach ((_, ReadBackReference source) in command.References)
            {
                bool inChain = source.Command >= unitStart && source.Command < end;
                level[i] = Math.Max(level[i], level[source.Command] + (inChain ? 0 : 1));
            }
            if (i == end - 1 && end - unitStart > 1)
            {
                int highest = level.AsSpan(unitStart, end - unitStart).ToArray().Max();
                level.AsSpan(unitStart, end - unitStart).Fill(highest);
            }
        }
        int[] order = [.. Enumerable.Range(0, commands.Count).OrderBy(i => level[i])];
        int[] position = new int[commands.Count];
        for (int i = 0; i < order.Length; i++)
            position[order[i]] = i;
        SaveCommand[] sorted = [.. order.Select(i => commands[i])];
        foreach (SaveCommand command in sorted)
            command.Renumber(position);
        commands.Clear();
        commands.AddRange(sorted);
        int[] sortedEnd = new int[commands.Count];
        for (int i = 0; i < sortedEnd.Length; i++)
            sortedEnd[i] = i + 1;
        foreach (SaveChain chain in chains ?? [])
        {
            chain.Start = position[chain.Start];
            sortedEnd[chain.Start] = chain.End;
        }
        chains?.Sort((a, b) => a.Start.CompareTo(b.Start));

        List<int> ends = [];
        int start = 0;
        while (start < commands.Count)
        {
            int end = sortedEnd[start];
            long bytes = Bytes(commands, start, end);
            int statements = Statements(commands, start, end);
            while (
                end < commands.Count
                && statements + Statements(commands, end, sortedEnd[end]) <= maxStatements
                && bytes + Bytes(commands, end, sortedEnd[end]) <= maxBytes
                && level[order[end]] == level[order[start]]
            )
            {
                bytes += Bytes(commands, end, sortedEnd[end]);
                statements += Statements(commands, end, sortedEnd[end]);
                end = sortedEnd[end];
            }
            ends.Add(end);
            start = end;
        }
        return ends;
    }

    // A command with a read-back select sends two statements.
    private static int Statements(List<SaveCommand> commands, int start, int end)
    {
        int statements = 0;
        for (int i = start; i < end; i++)
            statements += commands[i].Statements;
        return statements;
    }

    private static long Bytes(List<SaveCommand> commands, int start, int end)
    {
        long bytes = 0;
        for (int i = start; i < end; i++)
            bytes += commands[i].EstimatedBytes;
        return bytes;
    }
}
