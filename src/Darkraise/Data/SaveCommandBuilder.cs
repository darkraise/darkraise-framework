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
    long estimatedBytes
)
{
    public InternalEntry Entry { get; } = entry;

    public SaveKind Kind { get; } = kind;

    public string Sql { get; } = sql;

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
    /// generates), by parameter position; the parameter's own value is not the one to send.
    /// </summary>
    public IReadOnlyList<(int Parameter, ReadBackReference Source)> References => references;

    /// <summary>The commands that must run before this one, by position in the save's command list.</summary>
    public IReadOnlyList<int> PrecedingCommands => preceding;

    /// <summary>
    /// For each of <see cref="PrecedingCommands"/>, the foreign key the edge follows, or null for a unique-index edge.
    /// </summary>
    public IReadOnlyList<RuntimeForeignKey?> PrecedingKeys => precedingKeys;

    private List<(int Parameter, ReadBackReference Source)> references = [];
    private List<int> preceding = [];
    private List<RuntimeForeignKey?> precedingKeys = [];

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
            if (sources[i] == ParameterSource.Original)
            {
                Original(parameters[i]).WriteTo(writer);
            }
            else if (nulled?.Contains(i) == true)
            {
                writer.AddNull(Entry.EntityType.Properties[parameters[i]].Kind);
            }
            else if (SourceOf(i) is { } source)
            {
                if (source.Command < inlinedFrom || source.Command >= inlinedTo)
                    readBack[source.Command]![source.Column].WriteTo(writer);
            }
            else
            {
                Tracker.Write(Entry, parameters[i], writer);
            }
        }
    }

    /// <summary>The value property <paramref name="property"/> held when the entry was read or last saved.</summary>
    public ScalarValue Original(int property) =>
        (Entry.Snapshot ?? throw new UnreachableException("An entry with a token condition always has a snapshot."))[property];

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
            ?? throw new InvalidOperationException("The context's options name no database provider; call UsePostgres.");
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
        return SaveGraph.Order(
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
    }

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

        switch (kind)
        {
            case SaveKind.Insert:
                for (int i = 0; i < properties.Count; i++)
                {
                    RuntimeProperty property = properties[i];
                    bool readBack =
                        property.Generated == ValueGeneration.OnAddOrUpdate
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
                        returning.Add(i);
                }
                if (written.Count == 0)
                    return null;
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
        return new SaveCommand(entry, tracker, kind, sql, parameters, sources, [.. returning], sizer.Bytes);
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
        SqlColumn[] Columns(IEnumerable<int> indexes) =>
            [.. indexes.Select(i => type.Properties[i]).Select(p => new SqlColumn(p.Column, p.StoreType, p.Kind))];
        SqlColumn[] key = Columns(Enumerable.Range(0, type.RequiredKey.Properties.Count));
        SqlTokenColumn[] checks =
        [
            .. tokens.Select(token => new SqlTokenColumn(
                new SqlColumn(token.Column, token.StoreType, token.Kind),
                token.IsNullable
            )),
        ];
        return kind switch
        {
            SaveKind.Insert => dialect.Generate(new InsertStatement(table, Columns(written), Columns(returning))),
            SaveKind.Update => dialect.Generate(
                new UpdateStatement(table, Columns(written), key, Columns(returning)) { Tokens = checks }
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
            int set =
                command.Kind == SaveKind.Update
                    ? command.Parameters.Count
                        - command.Entry.EntityType.RequiredKey.Properties.Count
                        - command.Entry.EntityType.Tokens.Count
                    : command.Parameters.Count;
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
