using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>The kind of statement a save sends for an entry.</summary>
[Experimental("DRDATA001")]
internal enum SaveKind
{
    Delete,
    Update,
    Insert,
}

/// <summary>Where a save parameter's value comes from.</summary>
[Experimental("DRDATA001")]
internal enum ParameterSource
{
    /// <summary>The entity's current value.</summary>
    Current,

    /// <summary>The value the entry's snapshot holds: a concurrency token's condition (spec §3.5).</summary>
    Original,

    /// <summary>
    /// A row-version counter's next value: what the command's row-version condition sends, plus one, wrapping from
    /// <see cref="uint.MaxValue"/> to 0 (spec §3.6).
    /// </summary>
    Bumped,
}

/// <summary>One statement of a save: its entry, its text, the properties it writes and the ones it reads back.</summary>
[Experimental("DRDATA001")]
internal sealed class SaveCommand(
    InternalEntry entry,
    EntityTracker tracker,
    SaveKind kind,
    string sql,
    int[] parameters,
    ParameterSource[] sources,
    int[] returning,
    long estimatedBytes,
    bool keyFromInsertId = false,
    string? readBackSql = null,
    int[]? readBackParameters = null
)
{
    public InternalEntry Entry { get; } = entry;

    /// <summary>
    /// Whether the statement returns no row and its one read-back value is the key it generated, which the driver
    /// reports as <see cref="RowReader.LastInsertId"/>.
    /// </summary>
    // The three read-back arguments describe one of three forms (nothing read back or a RETURNING list, the insert id,
    // a select with its key parameters): a mix the executor would misread is refused here.
    public bool KeyFromInsertId { get; } =
        (keyFromInsertId && readBackSql is not null) || (readBackParameters is not null && readBackSql is null)
            ? throw new ArgumentException(
                "A command reads back through the insert id or through a select with its key parameters, not both.",
                nameof(readBackSql)
            )
            : keyFromInsertId;

    public SaveKind Kind { get; } = kind;

    public string Sql { get; } = sql;

    /// <summary>
    /// The select that reads <see cref="Returning"/> back from the row the statement wrote, sent right after it in the
    /// same batch, for a database that reads nothing back in the writing statement (spec §3.6); null when the statement
    /// reads its values back itself, or reads none.
    /// </summary>
    public string? ReadBackSql { get; } = readBackSql;

    /// <summary>The statements the command sends: the statement, and its <see cref="ReadBackSql"/> when it has one.</summary>
    public int Statements => ReadBackSql is null ? 1 : 2;

    /// <summary>The property indexes read back, in the order of the RETURNING list.</summary>
    public int[] Returning { get; } = returning;

    public int ReturningCount => Returning.Length;

    /// <summary>The estimated encoded size of the statement's parameters (spec §3.6).</summary>
    public long EstimatedBytes { get; } = estimatedBytes;

    public EntityTracker Tracker { get; } = tracker;

    /// <summary>The property index of each parameter, in placeholder order.</summary>
    public IReadOnlyList<int> Parameters => parameters;

    /// <summary>Where each of <see cref="Parameters"/> takes its value from, in placeholder order.</summary>
    public IReadOnlyList<ParameterSource> Sources => sources;

    /// <summary>
    /// Parameters whose value is a read-back value of a command before this one (a principal key the same save
    /// generates, or a token an earlier insert or update of the same row read back), by parameter position; the
    /// parameter's own value is not the one to send.
    /// </summary>
    public IReadOnlyList<(int Parameter, ReadBackReference Source)> References => references;

    /// <summary>The commands that must run before this one, by position in the save's command list.</summary>
    public IReadOnlyList<int> PrecedingCommands => preceding;

    /// <summary>
    /// For each of <see cref="PrecedingCommands"/>, the foreign key the edge follows, or null for a unique-index edge.
    /// </summary>
    public IReadOnlyList<RuntimeForeignKey?> PrecedingKeys => precedingKeys;

    /// <summary>
    /// Token parameters that send the value parameter <c>SourceParameter</c> of the earlier command <c>Command</c> (by
    /// position in the save's command list) sent: a column an earlier command for the same row wrote (spec §3.5).
    /// </summary>
    public IReadOnlyList<(int Parameter, int Command, int SourceParameter)> Carried => carried;

    private List<(int Parameter, ReadBackReference Source)> references = [];
    private List<int> preceding = [];
    private List<RuntimeForeignKey?> precedingKeys = [];
    private List<(int Parameter, int Command, int SourceParameter)> carried = [];

    // The commands of `carried`, in the same order: their values are read when this command is sent.
    private readonly List<SaveCommand> carriedFrom = [];

    // Parameter positions sent as NULL: the foreign key of an insert whose cycle is broken there (spec §3.5 Cycles).
    private HashSet<int>? nulled;

    /// <summary>
    /// Appends the statement's parameters in placeholder order: written or set columns, then key columns, then the
    /// tokens' original values. A parameter with a reference sends the value <paramref name="readBack"/> holds for its
    /// source (spec §3.5: references resolve against the staged read-backs, which reach the entities only after the
    /// commit).
    /// </summary>
    public void WriteParameters(ParameterWriter writer, ScalarValue[]?[] readBack) => WriteParameters(writer, readBack, 0, 0);

    /// <summary>
    /// As <see cref="WriteParameters(ParameterWriter, ScalarValue[][])"/>, but a parameter whose source is a command at a
    /// position from <paramref name="inlinedFrom"/> to before <paramref name="inlinedTo"/> is not written: the chained
    /// statement those commands form reads it itself (spec §3.5).
    /// </summary>
    public void WriteParameters(ParameterWriter writer, ScalarValue[]?[] readBack, int inlinedFrom, int inlinedTo)
    {
        for (int i = 0; i < parameters.Length; i++)
        {
            if (SourceOf(i) is { } source && source.Command >= inlinedFrom && source.Command < inlinedTo)
                continue;
            WriteParameter(writer, readBack, i);
        }
    }

    /// <summary>
    /// Appends the parameters of <see cref="ReadBackSql"/>: the key values the statement itself sends, in key order.
    /// </summary>
    public void WriteReadBackParameters(ParameterWriter writer, ScalarValue[]?[] readBack)
    {
        foreach (int parameter in readBackParameters ?? [])
            WriteParameter(writer, readBack, parameter);
    }

    private void WriteParameter(ParameterWriter writer, ScalarValue[]?[] readBack, int parameter)
    {
        if (
            sources[parameter] == ParameterSource.Current
            && !IsNulled(parameter)
            && SourceOf(parameter) is null
            && CarriedAt(parameter) < 0
        )
            Tracker.Write(Entry, parameters[parameter], writer);
        else
            Sent(parameter, readBack).WriteTo(writer);
    }

    /// <summary>
    /// The value parameter <paramref name="parameter"/> sends: a carried value is the one its earlier command sends, a
    /// reference the value <paramref name="readBack"/> holds for its source, read when this command is sent.
    /// </summary>
    public ScalarValue Sent(int parameter, ScalarValue[]?[] readBack)
    {
        if (CarriedAt(parameter) is >= 0 and int at)
            return carriedFrom[at].Sent(carried[at].SourceParameter, readBack);
        // The row version is the first condition, after the set columns and the key.
        if (sources[parameter] == ParameterSource.Bumped)
            return Next(Sent(parameters.Length - Entry.EntityType.Tokens.Count, readBack));
        if (sources[parameter] == ParameterSource.Original)
            return Original(parameters[parameter]);
        if (IsNulled(parameter))
            return ScalarValue.Null(Entry.EntityType.Properties[parameters[parameter]].Kind);
        if (SourceOf(parameter) is { } source)
            return readBack[source.Command]![source.Column];
        return Tracker.Get(Entry, parameters[parameter]);
    }

    /// <summary>
    /// The row-version counter's property and the value the command writes to it, which reaches the entity only after
    /// the commit, as a read-back value does (spec §3.6); null when the command bumps no counter.
    /// </summary>
    public (int Property, ScalarValue Value)? Bump(ScalarValue[]?[] readBack) =>
        Array.IndexOf(sources, ParameterSource.Bumped) is >= 0 and int at ? (parameters[at], Sent(at, readBack)) : null;

    private static ScalarValue Next(in ScalarValue version) =>
        ScalarValue.From(version.AsInt64() == uint.MaxValue ? 0L : version.AsInt64() + 1);

    /// <summary>The value property <paramref name="property"/> held when the entry was read or last saved.</summary>
    public ScalarValue Original(int property) =>
        (Entry.Snapshot ?? throw new UnreachableException("An entry with a token condition always has a snapshot."))[property];

    /// <summary>
    /// Makes token parameter <paramref name="parameter"/> send the value parameter <paramref name="sourceParameter"/> of
    /// <paramref name="source"/>, the command at <paramref name="command"/>, sends.
    /// </summary>
    public void Carry(int parameter, int command, SaveCommand source, int sourceParameter)
    {
        Unassign(parameter);
        carried.Add((parameter, command, sourceParameter));
        carriedFrom.Add(source);
    }

    /// <summary>Makes token parameter <paramref name="parameter"/> send <paramref name="source"/>'s read-back value.</summary>
    public void ReferTo(int parameter, ReadBackReference source)
    {
        Unassign(parameter);
        references.Add((parameter, source));
    }

    // Drops every source the parameter had: what it sends is assigned anew.
    private void Unassign(int parameter)
    {
        sources[parameter] = ParameterSource.Current;
        nulled?.Remove(parameter);
        references.RemoveAll(reference => reference.Parameter == parameter);
        if (CarriedAt(parameter) is >= 0 and int at)
        {
            carried.RemoveAt(at);
            carriedFrom.RemoveAt(at);
        }
    }

    /// <summary>The read-back value parameter <paramref name="parameter"/> sends, if it sends one.</summary>
    public ReadBackReference? ReferenceOf(int parameter) => SourceOf(parameter);

    private int CarriedAt(int parameter) => carried.FindIndex(entry => entry.Parameter == parameter);

    private ReadBackReference? SourceOf(int parameter)
    {
        foreach ((int at, ReadBackReference source) in references)
        {
            if (at == parameter)
                return source;
        }
        return null;
    }

    /// <summary>Records that parameter <paramref name="parameter"/> takes <paramref name="source"/>'s read-back value.</summary>
    public void Refer(int parameter, ReadBackReference source)
    {
        if (!references.Contains((parameter, source)))
            references.Add((parameter, source));
    }

    /// <summary>Records that command <paramref name="command"/> runs before this one, through <paramref name="key"/>.</summary>
    public void Follow(int command, RuntimeForeignKey? key)
    {
        for (int i = 0; i < preceding.Count; i++)
        {
            if (preceding[i] == command && precedingKeys[i] == key)
                return;
        }
        preceding.Add(command);
        precedingKeys.Add(key);
    }

    /// <summary>Drops the edge from <paramref name="command"/> through <paramref name="key"/> (null: a unique-index edge).</summary>
    public void Unfollow(int command, RuntimeForeignKey? key)
    {
        for (int i = 0; i < preceding.Count; i++)
        {
            if (preceding[i] == command && precedingKeys[i] == key)
            {
                preceding.RemoveAt(i);
                precedingKeys.RemoveAt(i);
                return;
            }
        }
    }

    /// <summary>
    /// Sends <paramref name="key"/>'s properties as NULL, and drops their references; a token condition keeps its value.
    /// </summary>
    public void NullForeignKey(RuntimeForeignKey key)
    {
        for (int i = 0; i < parameters.Length; i++)
        {
            if (sources[i] == ParameterSource.Current && key.Properties.Any(property => property.Index == parameters[i]))
            {
                (nulled ??= []).Add(i);
                references.RemoveAll(reference => reference.Parameter == i);
            }
        }
    }

    /// <summary>Whether parameter <paramref name="parameter"/> is sent as NULL.</summary>
    public bool IsNulled(int parameter) => nulled?.Contains(parameter) == true;

    /// <summary>Renumbers the command positions this command names after the save's commands were reordered.</summary>
    public void Renumber(int[] position)
    {
        references = [.. references.Select(r => (r.Parameter, r.Source with { Command = position[r.Source.Command] }))];
        preceding = [.. preceding.Select(command => position[command])];
        carried = [.. carried.Select(c => (c.Parameter, position[c.Command], c.SourceParameter))];
    }
}

/// <summary>A value one command of a save reads back that a later command's parameter sends (spec §3.5).</summary>
/// <param name="Command">The position of the reading command in the save's command list.</param>
/// <param name="Column">The position of the value in that command's read-back list.</param>
[Experimental("DRDATA001")]
internal readonly record struct ReadBackReference(int Command, int Column);

/// <summary>Turns a save's pending entries into statements per spec §3.5 and §3.6.</summary>
[Experimental("DRDATA001")]
internal static class SaveCommandBuilder
{
    /// <summary>
    /// One command per entry that writes, in dependency order (spec §3.5): rows no edge orders keep today's order,
    /// deletes, updates, inserts, each in tracking order. A parameter whose value a principal's insert generates refers to
    /// that insert's read-back value. A Modified entry with nothing to set yields no command.
    /// </summary>
    /// <exception cref="InvalidOperationException">The save holds a cycle of required foreign keys.</exception>
    public static List<SaveCommand> Build(DbContext context, IReadOnlyList<InternalEntry> pending)
    {
        SqlDialect dialect =
            context.Options.Provider?.Dialect
            ?? throw new InvalidOperationException(
                "The context's options name no database provider; build them with a provider's Use method."
            );
        StatementCache cache = context.GetStatements();
        StateManager manager = context.StateManager;
        List<SaveCommand> commands = [];
        foreach (SaveKind kind in (ReadOnlySpan<SaveKind>)[SaveKind.Delete, SaveKind.Update, SaveKind.Insert])
        {
            foreach (InternalEntry entry in pending)
            {
                if (KindOf(entry.State) == kind && Build(manager, cache, dialect, entry, kind, null) is { } command)
                    commands.Add(command);
            }
        }

        var links = new Links(manager, commands);
        links.Link();
        List<SaveCommand> ordered = SaveGraph.Order(
            commands,
            (dependent, foreignKey) =>
            {
                // The update of the foreign key a broken cycle runs through, keyed by the dependent's row: it sets the key
                // an insert sent as NULL, or sets it NULL before the principal's delete.
                InternalEntry entry = dependent.Entry;
                ulong[] only = new ulong[entry.ToWrite.Length];
                foreach (RuntimeProperty property in foreignKey.Properties)
                    only[property.Index >> 6] |= 1UL << (property.Index & 63);
                SaveCommand fix = Build(manager, cache, dialect, entry, SaveKind.Update, only)!;
                links.Refer(fix, -1);
                return fix;
            }
        );
        AssignTokenSources(ordered);
        return ordered;
    }

    /// <summary>
    /// Has each later command for a row check the row as the commands before it left it (spec §3.5 "Several commands
    /// for one row"): for each token, the value the latest earlier command for the row set, when one wrote that column; else
    /// that command's read-back value, when it read the column back; else the original value. Each later command also
    /// follows the row's command before it, which keeps the two in order and out of one chain. Runs on the final order:
    /// the graph fixes no order between two fix-ups of one row.
    /// </summary>
    public static void AssignTokenSources(IReadOnlyList<SaveCommand> ordered)
    {
        Dictionary<InternalEntry, List<int>>? rows = null;
        for (int i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Entry.EntityType.Tokens.Count == 0)
                continue;
            rows ??= [];
            if (!rows.TryGetValue(ordered[i].Entry, out List<int>? row))
                rows.Add(ordered[i].Entry, row = []);
            row.Add(i);
        }
        foreach (List<int> row in rows?.Values ?? Enumerable.Empty<List<int>>())
        {
            for (int k = 1; k < row.Count; k++)
            {
                SaveCommand command = ordered[row[k]];
                command.Follow(row[k - 1], null);
                if (command.Kind == SaveKind.Insert)
                    continue;
                int tokens = Checked(command.Entry.EntityType).Count;
                for (int j = command.Parameters.Count - tokens; j < command.Parameters.Count; j++)
                    AssignTokenSource(ordered, row, k, j);
            }
        }
    }

    // The latest earlier command for the row that wrote or read back the token decides what parameter `j` sends.
    private static void AssignTokenSource(IReadOnlyList<SaveCommand> ordered, List<int> row, int k, int j)
    {
        SaveCommand command = ordered[row[k]];
        int property = command.Parameters[j];
        for (int e = k - 1; e >= 0; e--)
        {
            SaveCommand earlier = ordered[row[e]];
            int set = SetCount(earlier);
            for (int p = 0; p < set; p++)
            {
                if (earlier.Parameters[p] == property)
                {
                    // A value the earlier command sends from a read-back is that read-back: referring to it, not carrying
                    // it, puts this command in a round trip after the one that reads it.
                    if (earlier.ReferenceOf(p) is { } source)
                        command.ReferTo(j, source);
                    else
                        command.Carry(j, row[e], earlier, p);
                    return;
                }
            }
            int column = Array.IndexOf(earlier.Returning, property);
            if (column >= 0)
            {
                command.ReferTo(j, new ReadBackReference(row[e], column));
                return;
            }
        }
    }

    // How many of a command's leading parameters set columns: an insert's all, an update's before its key and tokens, a
    // delete's none.
    private static int SetCount(SaveCommand command) =>
        command.Kind switch
        {
            SaveKind.Insert => command.Parameters.Count,
            SaveKind.Update => command.Parameters.Count
                - command.Entry.EntityType.RequiredKey.Properties.Count
                - command.Entry.EntityType.Tokens.Count,
            _ => 0,
        };

    /// <summary>
    /// The tokens an update or a delete of <paramref name="type"/> checks, in condition order: the row version first, then
    /// the others in property order.
    /// </summary>
    public static IReadOnlyList<RuntimeProperty> Checked(RuntimeEntityType type) =>
        type.RowVersion is { } version && type.Tokens[0] != version
            ? [version, .. type.Tokens.Where(token => token != version)]
            : type.Tokens;

    private static SaveKind KindOf(EntityState state) =>
        state switch
        {
            EntityState.Deleted => SaveKind.Delete,
            EntityState.Modified => SaveKind.Update,
            EntityState.Added => SaveKind.Insert,
            _ => throw new ArgumentOutOfRangeException(nameof(state)),
        };

    private static SaveCommand? Build(
        StateManager manager,
        StatementCache cache,
        SqlDialect dialect,
        InternalEntry entry,
        SaveKind kind,
        ulong[]? only
    )
    {
        RuntimeEntityType type = entry.EntityType;
        ulong[] toWrite = only ?? entry.ToWrite;
        EntityTracker tracker = manager.TrackerOf(type);
        IReadOnlyList<RuntimeProperty> properties = type.Properties;
        int keys = type.RequiredKey.Properties.Count;
        ulong[] columns = new ulong[entry.ToWrite.Length];
        List<int> written = [];
        List<int> returning = [];
        int bumped = -1;

        switch (kind)
        {
            case SaveKind.Insert:
                for (int i = 0; i < properties.Count; i++)
                {
                    RuntimeProperty property = properties[i];
                    // A counter the save bumps starts at the property's own value.
                    bool readBack =
                        (property.Generated == ValueGeneration.OnAddOrUpdate && !property.IsClientBumped)
                        || (
                            (property.Generated == ValueGeneration.OnAdd || property.DefaultValueSql is not null)
                            && IsClrDefault(tracker.Get(entry, i))
                        );
                    if (readBack)
                        returning.Add(i);
                    else
                        Mark(written, columns, i);
                }
                break;
            case SaveKind.Update:
                for (int i = keys; i < properties.Count; i++)
                {
                    if ((toWrite[i >> 6] & (1UL << (i & 63))) != 0 && properties[i].Generated != ValueGeneration.OnAddOrUpdate)
                        Mark(written, columns, i);
                    if (properties[i].Generated == ValueGeneration.OnAddOrUpdate)
                    {
                        if (properties[i].IsClientBumped)
                            bumped = i;
                        else
                            returning.Add(i);
                    }
                }
                if (written.Count == 0)
                    return null;
                // The counter is set last: its value is the next one, never the entity's.
                if (bumped >= 0)
                    Mark(written, columns, bumped);
                break;
        }

        // A token's condition sends the value the entry read; an insert checks nothing (spec §3.5).
        IReadOnlyList<RuntimeProperty> tokens = kind == SaveKind.Insert ? [] : Checked(type);
        int[] parameters =
            kind == SaveKind.Insert
                ? [.. written]
                : [.. written, .. Enumerable.Range(0, keys), .. tokens.Select(token => token.Index)];
        // An Added entry's update is the fix-up after its own insert (a broken cycle): it has no original values, so its
        // conditions send what the insert wrote, a generated token through the insert's read-back (Links.Refer).
        var sources = new ParameterSource[parameters.Length];
        if (entry.Snapshot is not null)
            sources.AsSpan(parameters.Length - tokens.Count).Fill(ParameterSource.Original);
        if (bumped >= 0)
            sources[written.Count - 1] = ParameterSource.Bumped;
        StatementForm form = kind switch
        {
            SaveKind.Insert => StatementForm.Insert,
            SaveKind.Update => StatementForm.Update,
            _ => StatementForm.Delete,
        };
        string sql = cache.GetOrAdd(type, form, columns, () => Generate(dialect, type, kind, written, returning, tokens));

        // Every value is checked and written once before any I/O, so a value the column or the driver refuses fails the
        // save for its entry with nothing sent.
        var sizer = new ParameterSizer();
        int current = -1;
        try
        {
            for (int j = 0; j < parameters.Length; j++)
            {
                int property = parameters[j];
                current = property;
                if (sources[j] == ParameterSource.Bumped)
                {
                    ScalarValue.From(0L).WriteTo(sizer);
                    continue;
                }
                if (sources[j] == ParameterSource.Original)
                {
                    ScalarValue original = entry.Snapshot![property];
                    CheckDateTime(dialect, entry, properties[property], original);
                    original.WriteTo(sizer);
                }
                else
                {
                    CheckDateTime(dialect, entry, properties[property], tracker.Get(entry, property));
                    tracker.Write(entry, property, sizer);
                }
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            throw SaveExecutor.EntryFailure(
                manager,
                $"The value of {type.DisplayName}.{properties[current].Name} cannot be written"
                    + (
                        manager.SensitiveDataLogging && RefusedValues.TryGet(exception, out string? refused)
                            ? $" ({refused})"
                            : ""
                    ),
                entry,
                exception
            );
        }
        if (dialect.SupportsReturning || returning.Count == 0)
            return new SaveCommand(entry, tracker, kind, sql, parameters, sources, [.. returning], sizer.Bytes);
        // Without RETURNING an integer key the insert generates is the statement's own answer; any other value comes from a
        // select of the written row in the same batch (spec §3.6). The model rules let only a sole key be generated.
        bool insertedKey = kind == SaveKind.Insert && returning.Contains(0);
        if (insertedKey && returning.Count == 1 && properties[0].Kind is ScalarKind.Int16 or ScalarKind.Int32 or ScalarKind.Int64)
            return new SaveCommand(entry, tracker, kind, sql, parameters, sources, [0], sizer.Bytes, keyFromInsertId: true);
        int[] keyParameters = insertedKey ? [] : [.. Enumerable.Range(0, keys).Select(key => KeyParameter(parameters, key))];
        ulong[] read = new ulong[entry.ToWrite.Length];
        foreach (int property in returning)
            read[property >> 6] |= 1UL << (property & 63);
        string select = cache.GetOrAdd(
            type,
            StatementForm.ReadBack,
            read,
            () => ReadBackText(dialect, type, returning, insertedKey)
        );
        return new SaveCommand(
            entry,
            tracker,
            kind,
            sql,
            parameters,
            sources,
            [.. returning],
            sizer.Bytes,
            readBackSql: select,
            readBackParameters: keyParameters
        );
    }

    // The parameter that sends key property `key`: an insert writes it, an update finds its row by it.
    private static int KeyParameter(int[] parameters, int key) =>
        Array.IndexOf(parameters, key) is >= 0 and int at
            ? at
            : throw new UnreachableException("A statement that reads values back without its key generated sends the key.");

    private static string ReadBackText(SqlDialect dialect, RuntimeEntityType type, List<int> returning, bool insertedKey)
    {
        static SqlColumn Column(RuntimeProperty property) => ColumnOf(property);
        return dialect.Generate(
            new ReadBackStatement(
                new SqlTable(type.Schema, type.Table),
                [.. returning.Select(i => Column(type.Properties[i]))],
                [.. type.RequiredKey.Properties.Select(Column)],
                insertedKey
            )
        );
    }

    // Spec §3.6: Kind Utc for timestamp with time zone, Unspecified for any other store type, Local for none.
    private static void CheckDateTime(SqlDialect dialect, InternalEntry entry, RuntimeProperty property, in ScalarValue value)
    {
        if (property.Kind != ScalarKind.DateTime || value.IsNull)
            return;
        DateTimeKind kind = value.AsDateTime().Kind;
        DateTimeKind expected = dialect.DateTimeKindOf(property.StoreType);
        if (kind == expected)
            return;
        throw new ArgumentException(
            $"{entry.EntityType.DisplayName}.{property.Name}: a DateTime of Kind {kind} cannot be written to a column of type "
                + $"{property.StoreType}, which takes Kind {expected}."
        );
    }

    private static SqlColumn ColumnOf(RuntimeProperty property) =>
        new(property.Column, property.StoreType, property.Kind) { Collation = property.Collation };

    private static void Mark(List<int> written, ulong[] columns, int property)
    {
        written.Add(property);
        columns[property >> 6] |= 1UL << (property & 63);
    }

    private static string Generate(
        SqlDialect dialect,
        RuntimeEntityType type,
        SaveKind kind,
        List<int> written,
        List<int> returning,
        IReadOnlyList<RuntimeProperty> tokens
    )
    {
        var table = new SqlTable(type.Schema, type.Table);
        SqlColumn[] Columns(IEnumerable<int> indexes) => [.. indexes.Select(i => ColumnOf(type.Properties[i]))];
        SqlColumn[] key = Columns(Enumerable.Range(0, type.RequiredKey.Properties.Count));
        SqlTokenColumn[] checks = [.. tokens.Select(token => new SqlTokenColumn(ColumnOf(token), token.IsNullable))];
        // Without RETURNING the statement reads nothing back; the executor reads those values by other means.
        SqlColumn[] readBack = dialect.SupportsReturning ? Columns(returning) : [];
        return kind switch
        {
            SaveKind.Insert => dialect.Generate(
                new InsertStatement(table, Columns(written), readBack)
                {
                    Key = key,
                    HasTriggers = type.HasTriggers,
                    WrittenIdentity = written.Select(i => type.Properties[i]).FirstOrDefault(p => p.IsIdentity)?.Column,
                }
            ),
            SaveKind.Update => dialect.Generate(
                new UpdateStatement(table, Columns(written), key, readBack) { Tokens = checks, HasTriggers = type.HasTriggers }
            ),
            _ => dialect.Generate(new DeleteStatement(table, key) { Tokens = checks }),
        };
    }

    // default(T) of the property's type: what a property generated on add or defaulted holds when the application left it.
    private static bool IsClrDefault(in ScalarValue value) =>
        value.IsNull
        || value.Kind switch
        {
            ScalarKind.Boolean => !value.AsBoolean(),
            ScalarKind.Int16 => value.AsInt16() == 0,
            ScalarKind.Int32 => value.AsInt32() == 0,
            ScalarKind.Int64 => value.AsInt64() == 0,
            ScalarKind.Single => value.AsSingle() == 0,
            ScalarKind.Double => value.AsDouble() == 0,
            ScalarKind.Decimal => value.AsDecimal() == 0,
            ScalarKind.Guid => value.AsGuid() == Guid.Empty,
            ScalarKind.DateOnly => value.AsDateOnly() == default,
            ScalarKind.TimeOnly => value.AsTimeOnly() == default,
            ScalarKind.DateTime => value.AsDateTime() == default,
            ScalarKind.DateTimeOffset => value.AsDateTimeOffset() == default,
            ScalarKind.TimeSpan => value.AsTimeSpan() == default,
            _ => false,
        };

    // The edges and read-back references between a save's commands (spec §3.5 Order and Values generated in the same save).
    private sealed class Links(StateManager manager, List<SaveCommand> commands)
    {
        private readonly Dictionary<InternalEntry, int> inserts = Positions(commands, SaveKind.Insert);
        private readonly Dictionary<InternalEntry, int> deletes = Positions(commands, SaveKind.Delete);

        public void Link()
        {
            for (int i = 0; i < commands.Count; i++)
            {
                SaveCommand command = commands[i];
                InternalEntry entry = command.Entry;
                foreach (RuntimeForeignKey foreignKey in entry.EntityType.ForeignKeys)
                {
                    bool writes =
                        command.Kind == SaveKind.Insert
                        || (command.Kind == SaveKind.Update && Writes(command, foreignKey.Properties));
                    // A principal's insert precedes the insert or update that points a dependent at it.
                    if (
                        writes
                        && CurrentPrincipal(entry, foreignKey) is { } principal
                        && inserts.TryGetValue(principal, out int insert)
                        && insert != i
                    )
                        command.Follow(insert, foreignKey);
                    // A dependent's delete, or the update that moves or nulls its key, precedes its principal's delete.
                    if (
                        (command.Kind == SaveKind.Delete || (command.Kind == SaveKind.Update && writes))
                        && OriginalPrincipal(entry, foreignKey) is { } original
                        && deletes.TryGetValue(original, out int delete)
                        && delete != i
                    )
                        commands[delete].Follow(i, foreignKey);
                }
                Refer(command, i);
            }
            LinkUniqueIndexes();
        }

        /// <summary>
        /// Records the read-back references of <paramref name="command"/>'s parameters; a token condition takes none.
        /// </summary>
        public void Refer(SaveCommand command, int self)
        {
            for (int j = 0; j < command.Parameters.Count; j++)
            {
                if (
                    command.Sources[j] == ParameterSource.Current
                    && ReferenceFor(command.Entry, command.Parameters[j], self, 0) is { } source
                )
                    command.Refer(j, source);
            }
        }

        // The value of `property` is read back by the entry's insert (for a command other than that insert), or is a
        // foreign key waiting for a principal whose key the save generates, possibly through that principal's own key.
        private ReadBackReference? ReferenceFor(InternalEntry entry, int property, int self, int depth)
        {
            if (inserts.TryGetValue(entry, out int insert) && insert != self)
            {
                int column = Array.IndexOf(commands[insert].Returning, property);
                if (column >= 0)
                    return new ReadBackReference(insert, column);
            }
            if (depth > commands.Count)
                return null;
            foreach (RuntimeForeignKey foreignKey in entry.EntityType.ForeignKeys)
            {
                int at = -1;
                for (int k = 0; k < foreignKey.Properties.Count; k++)
                {
                    if (foreignKey.Properties[k].Index == property)
                        at = k;
                }
                if (at < 0 || manager.Fixer.WaitingPrincipal(entry, foreignKey) is not { } principal)
                    continue;
                return ReferenceFor(principal, foreignKey.PrincipalKey.Properties[at].Index, -1, depth + 1);
            }
            return null;
        }

        // A unique index's value a delete or an update releases precedes the insert or update that takes it, when both
        // values are known before the save (critic M1): a value still to be generated or copied adds no edge.
        private void LinkUniqueIndexes()
        {
            Dictionary<(RuntimeIndex Index, CompositeKey Value), List<int>>? released = null;
            for (int i = 0; i < commands.Count; i++)
            {
                SaveCommand command = commands[i];
                if (command.Kind == SaveKind.Insert || command.Entry.Snapshot is not { } snapshot)
                    continue;
                foreach (RuntimeIndex index in command.Entry.EntityType.Indexes)
                {
                    if (!index.IsUnique || (command.Kind == SaveKind.Update && !Writes(command, index.Properties)))
                        continue;
                    if (Values(index, property => snapshot[property.Index]) is not { } value)
                        continue;
                    released ??= [];
                    if (!released.TryGetValue((index, value), out List<int>? releasing))
                        released.Add((index, value), releasing = []);
                    releasing.Add(i);
                }
            }
            if (released is null)
                return;
            for (int i = 0; i < commands.Count; i++)
            {
                SaveCommand command = commands[i];
                if (command.Kind == SaveKind.Delete)
                    continue;
                InternalEntry entry = command.Entry;
                EntityTracker tracker = manager.TrackerOf(entry.EntityType);
                foreach (RuntimeIndex index in entry.EntityType.Indexes)
                {
                    if (!index.IsUnique || (command.Kind == SaveKind.Update && !Writes(command, index.Properties)))
                        continue;
                    if (!Known(command, index.Properties))
                        continue;
                    if (Values(index, property => tracker.Get(entry, property.Index)) is not { } value)
                        continue;
                    foreach (int release in released.GetValueOrDefault((index, value)) ?? [])
                    {
                        if (release != i)
                            command.Follow(release, null);
                    }
                }
            }
        }

        // A value no read-back and no waiting foreign key supplies.
        private bool Known(SaveCommand command, IReadOnlyList<RuntimeProperty> properties)
        {
            foreach (RuntimeProperty property in properties)
            {
                if (Array.IndexOf(command.Returning, property.Index) >= 0)
                    return false;
                foreach (RuntimeForeignKey foreignKey in command.Entry.EntityType.ForeignKeys)
                {
                    if (foreignKey.Properties.Contains(property) && manager.Fixer.WaitsFor(command.Entry, foreignKey))
                        return false;
                }
            }
            return true;
        }

        // Null when a value is null: a unique index never conflicts on NULL.
        private static CompositeKey? Values(RuntimeIndex index, Func<RuntimeProperty, ScalarValue> read)
        {
            var values = new ScalarValue[index.Properties.Count];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = read(index.Properties[i]);
                if (values[i].IsNull)
                    return null;
            }
            return new CompositeKey(values);
        }

        // Whether an insert writes, or an update sets, one of `properties` (an update's key and token parameters only find
        // its row).
        private static bool Writes(SaveCommand command, IReadOnlyList<RuntimeProperty> properties)
        {
            int set = SetCount(command);
            for (int j = 0; j < set; j++)
            {
                foreach (RuntimeProperty property in properties)
                {
                    if (property.Index == command.Parameters[j])
                        return true;
                }
            }
            return false;
        }

        private InternalEntry? CurrentPrincipal(InternalEntry entry, RuntimeForeignKey foreignKey)
        {
            if (manager.Fixer.WaitingPrincipal(entry, foreignKey) is { } waited)
                return waited;
            EntityTracker tracker = manager.TrackerOf(entry.EntityType);
            return Indexed(foreignKey, property => tracker.Get(entry, property.Index));
        }

        private InternalEntry? OriginalPrincipal(InternalEntry entry, RuntimeForeignKey foreignKey) =>
            entry.Snapshot is { } snapshot ? Indexed(foreignKey, property => snapshot[property.Index]) : null;

        private InternalEntry? Indexed(RuntimeForeignKey foreignKey, Func<RuntimeProperty, ScalarValue> read)
        {
            var values = new ScalarValue[foreignKey.Properties.Count];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = read(foreignKey.Properties[i]);
                if (values[i].IsNull)
                    return null;
            }
            return manager.TryGetIndexed(foreignKey.Principal, new CompositeKey(values), out InternalEntry? principal)
                ? principal
                : null;
        }

        private static Dictionary<InternalEntry, int> Positions(List<SaveCommand> commands, SaveKind kind)
        {
            Dictionary<InternalEntry, int> positions = [];
            for (int i = 0; i < commands.Count; i++)
            {
                if (commands[i].Kind == kind)
                    positions.TryAdd(commands[i].Entry, i);
            }
            return positions;
        }
    }

    // Spec §3.6: each value's encoded size, fixed per kind, a byte array's length, three bytes per char of a string;
    // the four bytes of each value's length prefix are counted too.
    private sealed class ParameterSizer : ParameterWriter
    {
        private const int Prefix = 4;

        public long Bytes { get; private set; }

        public override void Add(bool value) => Bytes += Prefix + 1;

        public override void Add(short value) => Bytes += Prefix + 2;

        public override void Add(int value) => Bytes += Prefix + 4;

        public override void Add(long value) => Bytes += Prefix + 8;

        public override void Add(float value) => Bytes += Prefix + 4;

        public override void Add(double value) => Bytes += Prefix + 8;

        public override void Add(decimal value) => Bytes += Prefix + 16;

        public override void Add(string value) => Bytes += Prefix + (3L * value.Length);

        public override void Add(byte[] value) => Bytes += Prefix + value.LongLength;

        public override void Add(Guid value) => Bytes += Prefix + 16;

        public override void Add(DateOnly value) => Bytes += Prefix + 4;

        public override void Add(TimeOnly value) => Bytes += Prefix + 8;

        public override void Add(DateTime value) => Bytes += Prefix + 8;

        public override void Add(DateTimeOffset value) => Bytes += Prefix + 8;

        public override void Add(TimeSpan value) => Bytes += Prefix + 16;

        public override void AddNull(ScalarKind kind) => Bytes += Prefix;

        public override void AddNull() => Bytes += Prefix;

        public override void AddArray<T>(ReadOnlySpan<T> values) => Bytes += Prefix + (16L * values.Length);
    }
}
