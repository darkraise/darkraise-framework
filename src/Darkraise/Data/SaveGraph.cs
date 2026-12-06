using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data;

/// <summary>Orders a save's commands by their dependencies (spec §3.5 Order and Cycles).</summary>
[Experimental("DRDATA001")]
internal static class SaveGraph
{
    /// <summary>
    /// A stable topological order of <paramref name="commands"/> by <see cref="SaveCommand.PrecedingCommands"/>, keyed by
    /// position, so commands no edge orders keep their order. A cycle through an optional foreign key between two inserts
    /// is broken there: the dependent is inserted with that key NULL, and the update <paramref name="fixUp"/> builds for
    /// it (given the insert's position and the key) sets it after the principal's insert. The commands' positions are
    /// renumbered to the returned order.
    /// </summary>
    /// <exception cref="InvalidOperationException">The commands hold a cycle of foreign keys no optional one breaks.</exception>
    public static List<SaveCommand> Order(
        IReadOnlyList<SaveCommand> commands,
        Func<int, RuntimeForeignKey, SaveCommand>? fixUp = null
    )
    {
        List<SaveCommand> all = [.. commands];
        while (true)
        {
            List<int> order = Sort(all, out List<bool> placed);
            if (order.Count == all.Count)
            {
                int[] position = new int[all.Count];
                for (int i = 0; i < order.Count; i++)
                    position[order[i]] = i;
                foreach (SaveCommand command in all)
                    command.Renumber(position);
                return [.. order.Select(i => all[i])];
            }

            List<(int From, int To, RuntimeForeignKey? Key)> cycle = FindCycle(all, placed);
            (int From, int To, RuntimeForeignKey? Key) cut = cycle.Find(edge =>
                edge.Key is { IsRequired: false }
                && all[edge.To].Kind == SaveKind.Insert
                && all[edge.From].Kind == SaveKind.Insert
            );
            if (fixUp is null || cut.Key is not { } key)
            {
                // A cycle of unique-index edges alone (two rows swapping a value) keeps today's order there: the edge
                // only orders a release before a take, and no order satisfies both.
                if (cycle.FindIndex(edge => edge.Key is null) is >= 0 and int unique)
                {
                    all[cycle[unique].To].Unfollow(cycle[unique].From, null);
                    continue;
                }
                throw CycleFailure(cycle);
            }
            SaveCommand dependent = all[cut.To];
            dependent.Unfollow(cut.From, key);
            dependent.NullForeignKey(key);
            SaveCommand fix = fixUp(cut.To, key);
            fix.Follow(cut.To, null);
            fix.Follow(cut.From, key);
            all.Add(fix);
        }
    }

    // Kahn's algorithm taking the lowest position ready first; a command left out sits on or behind a cycle.
    private static List<int> Sort(List<SaveCommand> all, out List<bool> placed)
    {
        var waiting = new int[all.Count];
        var following = new List<int>[all.Count];
        for (int i = 0; i < all.Count; i++)
            following[i] = [];
        for (int i = 0; i < all.Count; i++)
        {
            foreach (int before in all[i].PrecedingCommands)
            {
                following[before].Add(i);
                waiting[i]++;
            }
        }
        var ready = new PriorityQueue<int, int>();
        for (int i = 0; i < all.Count; i++)
        {
            if (waiting[i] == 0)
                ready.Enqueue(i, i);
        }
        List<int> order = [];
        placed = [.. Enumerable.Repeat(false, all.Count)];
        while (ready.TryDequeue(out int next, out _))
        {
            order.Add(next);
            placed[next] = true;
            foreach (int after in following[next])
            {
                if (--waiting[after] == 0)
                    ready.Enqueue(after, after);
            }
        }
        return order;
    }

    // Every command left unplaced has an unplaced predecessor, so walking predecessors from one reaches a cycle.
    private static List<(int From, int To, RuntimeForeignKey? Key)> FindCycle(List<SaveCommand> all, List<bool> placed)
    {
        int start = placed.IndexOf(false);
        var seen = new Dictionary<int, int>();
        List<(int From, int To, RuntimeForeignKey? Key)> walk = [];
        int current = start;
        while (!seen.ContainsKey(current))
        {
            seen.Add(current, walk.Count);
            SaveCommand command = all[current];
            int step = Enumerable.Range(0, command.PrecedingCommands.Count).First(i => !placed[command.PrecedingCommands[i]]);
            int before = command.PrecedingCommands[step];
            walk.Add((before, current, command.PrecedingKeys[step]));
            current = before;
        }
        return walk[seen[current]..];
    }

    // K14: each step `{DisplayName}.{Navigation}` of a dependent, from the type first in model order (by name).
    private static InvalidOperationException CycleFailure(List<(int From, int To, RuntimeForeignKey? Key)> cycle)
    {
        List<RuntimeForeignKey> keys = [.. cycle.Where(edge => edge.Key is not null).Select(edge => edge.Key!).Distinct()];
        int first = 0;
        for (int i = 1; i < keys.Count; i++)
        {
            if (string.CompareOrdinal(keys[i].Dependent.Name, keys[first].Dependent.Name) < 0)
                first = i;
        }
        IEnumerable<string> steps = keys[first..]
            .Concat(keys[..first])
            .Select(key =>
                key.Dependent.DisplayName
                + "."
                + (
                    key.DependentToPrincipal?.Name
                    ?? key.PrincipalToDependent?.Name
                    ?? string.Join(", ", key.Properties.Select(property => property.Name))
                )
            );
        return new InvalidOperationException(
            $"The save holds a cycle of required foreign keys: {string.Join(" -> ", steps)}; make one of them optional."
        );
    }
}
