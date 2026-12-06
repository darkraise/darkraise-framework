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
    /// read-back value of its own keeps its order and today's batches.
    /// </summary>
    /// <param name="commands">The commands in dependency order, as <see cref="SaveGraph.Order"/> returns them.</param>
    /// <param name="maxStatements">The most statements in one batch.</param>
    /// <param name="maxBytes">The largest estimated size of one batch's parameters.</param>
    /// <returns>The exclusive end position of each batch, in order.</returns>
    public static List<int> Split(List<SaveCommand> commands, int maxStatements, long maxBytes)
    {
        // A command's level is its predecessors' highest, one more past a command whose read-back it sends; the order is
        // topological, so every predecessor and source has its level already, and a stable sort by level keeps each edge.
        int[] level = new int[commands.Count];
        for (int i = 0; i < commands.Count; i++)
        {
            SaveCommand command = commands[i];
            foreach (int before in command.PrecedingCommands)
                level[i] = Math.Max(level[i], level[before]);
            foreach ((_, ReadBackReference source) in command.References)
                level[i] = Math.Max(level[i], level[source.Command] + 1);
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

        List<int> ends = [];
        int start = 0;
        while (start < commands.Count)
        {
            long bytes = commands[start].EstimatedBytes;
            int end = start + 1;
            while (
                end < commands.Count
                && end - start < maxStatements
                && bytes + commands[end].EstimatedBytes <= maxBytes
                && level[order[end]] == level[order[start]]
            )
            {
                bytes += commands[end].EstimatedBytes;
                end++;
            }
            ends.Add(end);
            start = end;
        }
        return ends;
    }
}
