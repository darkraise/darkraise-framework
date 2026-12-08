using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>The sizes a chained statement stays under (spec §3.5).</summary>
/// <param name="Members">The most members: the batch's statement cap.</param>
/// <param name="Columns">The most result columns, under PostgreSQL's 1,664.</param>
/// <param name="Parameters">The most parameters of one statement.</param>
/// <param name="Bytes">The largest estimated size of the members' parameters: the batch's.</param>
[Experimental("DRDATA001")]
internal readonly record struct ChainLimits(int Members, int Columns, int Parameters, long Bytes)
{
    public static ChainLimits Default { get; } = new(1000, 1600, 65_535, 8L * 1024 * 1024);
}

/// <summary>
/// Inserts and foreign-key updates of a save connected by read-back references, sent as one statement (spec §3.5); its
/// members are contiguous in the save's command list.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class SaveChain
{
    private SaveChain(int start, int count, string sql, long estimatedBytes)
    {
        Start = start;
        Count = count;
        Sql = sql;
        EstimatedBytes = estimatedBytes;
    }

    /// <summary>The position of the first member in the save's command list.</summary>
    public int Start { get; set; }

    public int Count { get; }

    public int End => Start + Count;

    /// <summary>The chained statement's text, which is never cached: it depends on the graph.</summary>
    public string Sql { get; }

    public long EstimatedBytes { get; }

    /// <summary>Appends the members' parameters, in member order, but for those the statement reads from a member.</summary>
    public void WriteParameters(List<SaveCommand> commands, ParameterWriter writer, ScalarValue[]?[] readBack)
    {
        for (int i = Start; i < End; i++)
            commands[i].WriteParameters(writer, readBack, Start, End);
    }

    /// <summary>
    /// Groups <paramref name="commands"/>, in dependency order, into chains and moves each chain's members to its first
    /// member's place, renumbering the commands' positions. A command referring to a read-back value joins its source's
    /// chain unless a rule cuts it: a chain holds no delete; an update of a row a member inserts is never a member; a
    /// chain holds at most one command for a row; an ordering edge between members that is not a foreign key's (a
    /// unique-index release before a take, or two commands for one row) cuts; a
    /// predecessor of a member outside the chain must come before the chain's place; and the chain stays within
    /// <paramref name="limits"/>. A command a rule keeps out refers to the value across a round trip instead.
    /// </summary>
    public static List<SaveChain> Build(List<SaveCommand> commands, SqlDialect dialect, ChainLimits limits)
    {
        var builder = new Builder(commands, limits);
        for (int c = 0; c < commands.Count; c++)
            builder.Join(c);
        return builder.Finish(dialect);
    }

    private sealed class Builder(List<SaveCommand> commands, ChainLimits limits)
    {
        private readonly int[] chainOf = Filled(commands.Count);
        private readonly List<Draft> drafts = [];

        private static int[] Filled(int count)
        {
            int[] values = new int[count];
            Array.Fill(values, -1);
            return values;
        }

        public void Join(int c)
        {
            SaveCommand command = commands[c];
            if (command.Kind == SaveKind.Delete || command.References.Count == 0)
                return;
            List<int> sources = [.. command.References.Select(reference => reference.Source.Command).Distinct().Order()];
            if (TryJoin(c, sources))
                return;
            if (sources.Count == 1)
                return;
            foreach (int source in sources)
            {
                if (TryJoin(c, [source]))
                    return;
            }
        }

        // Joins `c` with `sources` and the chain they are in, if no rule cuts: two chains are never merged.
        private bool TryJoin(int c, List<int> sources)
        {
            int[] chains = [.. sources.Select(source => chainOf[source]).Where(chain => chain >= 0).Distinct()];
            if (chains.Length > 1)
                return false;
            Draft? existing = chains.Length == 1 ? drafts[chains[0]] : null;
            List<int> joining = [.. sources.Where(source => chainOf[source] < 0), c];
            var members = new SortedSet<int>(existing?.Members ?? []);
            members.UnionWith(joining);
            // A new first member moves the chain's place: every member is checked against it again.
            bool moved = existing is null || members.Min != existing.Members.Min;
            Draft? draft = Check(members, moved ? members : joining, existing);
            if (draft is null)
                return false;
            int id = chains.Length == 1 ? chains[0] : drafts.Count;
            if (id == drafts.Count)
                drafts.Add(draft);
            else
                drafts[id] = draft;
            foreach (int member in members)
                chainOf[member] = id;
            return true;
        }

        // The draft of `members` when `check` (new members, or all of them) pass every rule and the sizes fit; else null.
        private Draft? Check(SortedSet<int> members, IEnumerable<int> check, Draft? existing)
        {
            int first = members.Min;
            var inserted = new HashSet<InternalEntry>(
                members.Where(m => commands[m].Kind == SaveKind.Insert).Select(m => commands[m].Entry)
            );
            // One statement cannot change a row twice, so a chain holds at most one command for a row.
            var rows = new HashSet<InternalEntry>();
            foreach (int m in members)
            {
                if (!rows.Add(commands[m].Entry))
                    return null;
            }
            bool all = ReferenceEquals(check, members);
            int columns = all ? 0 : existing!.Columns;
            int parameters = all ? 0 : existing!.Parameters;
            long bytes = all ? 0 : existing!.Bytes;
            foreach (int m in check)
            {
                SaveCommand command = commands[m];
                if (command.Kind == SaveKind.Delete || (command.Kind == SaveKind.Update && inserted.Contains(command.Entry)))
                    return null;
                for (int k = 0; k < command.PrecedingCommands.Count; k++)
                {
                    int before = command.PrecedingCommands[k];
                    if (members.Contains(before) ? command.PrecedingKeys[k] is null : PlaceOf(before) >= first)
                        return null;
                }
                int inlined = 0;
                foreach ((_, ReadBackReference source) in command.References)
                {
                    if (members.Contains(source.Command))
                        inlined++;
                    else if (PlaceOf(source.Command) >= first)
                        return null;
                }
                columns += 1 + command.ReturningCount;
                parameters += command.Parameters.Count - inlined;
                bytes += command.EstimatedBytes;
            }
            if (
                members.Count > limits.Members
                || columns > limits.Columns
                || parameters > limits.Parameters
                || bytes > limits.Bytes
            )
            {
                return null;
            }
            // An update joining later can never be one whose row a member already in the chain inserts, nor can a
            // member already in it be such an update for a newly inserted row: inserts precede their rows' updates.
            return new Draft(members, columns, parameters, bytes);
        }

        // Where a command runs: its chain's place, or its own.
        private int PlaceOf(int command) => chainOf[command] < 0 ? command : drafts[chainOf[command]].Members.Min;

        public List<SaveChain> Finish(SqlDialect dialect)
        {
            if (drafts.Count == 0)
                return [];
            List<int> order = [];
            for (int p = 0; p < commands.Count; p++)
            {
                if (chainOf[p] < 0)
                    order.Add(p);
                else if (drafts[chainOf[p]].Members.Min == p)
                    order.AddRange(drafts[chainOf[p]].Members);
            }
            int[] position = new int[commands.Count];
            for (int i = 0; i < order.Count; i++)
                position[order[i]] = i;
            SaveCommand[] sorted = [.. order.Select(i => commands[i])];
            foreach (SaveCommand command in sorted)
                command.Renumber(position);
            commands.Clear();
            commands.AddRange(sorted);

            List<SaveChain> chains = [];
            foreach (Draft draft in drafts)
            {
                int start = position[draft.Members.Min];
                int count = draft.Members.Count;
                List<ChainMember> members = [];
                for (int i = start; i < start + count; i++)
                    members.Add(MemberOf(commands[i], start, count));
                chains.Add(new SaveChain(start, count, dialect.GenerateChain(members).Sql, draft.Bytes));
            }
            chains.Sort((a, b) => a.Start.CompareTo(b.Start));
            return chains;
        }

        private static ChainMember MemberOf(SaveCommand command, int start, int count)
        {
            IReadOnlyList<RuntimeProperty> properties = command.Entry.EntityType.Properties;
            SqlParameter[] parameters =
            [
                .. command.Parameters.Select(
                    (property, j) =>
                        new SqlParameter(
                            new ParameterKey(ParameterKey.ModuleSlot, j),
                            properties[property].Kind,
                            properties[property].StoreType,
                            properties[property].IsNullable
                        )
                ),
            ];
            (int, int, int)[] references =
            [
                .. command
                    .References.Where(reference => reference.Source.Command >= start && reference.Source.Command < start + count)
                    .Select(reference => (reference.Parameter, reference.Source.Command - start, reference.Source.Column)),
            ];
            string[] readBack = [.. command.Returning.Select(property => properties[property].Column)];
            return new ChainMember(command.Sql, parameters, references, readBack, command.Kind == SaveKind.Insert);
        }
    }

    private sealed record Draft(SortedSet<int> Members, int Columns, int Parameters, long Bytes);
}
