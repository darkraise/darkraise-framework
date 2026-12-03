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

/// <summary>One statement of a save: its entry, its text, the properties it writes and the ones it reads back.</summary>
[Experimental("DRDATA001")]
internal sealed class SaveCommand(
    InternalEntry entry,
    EntityTracker tracker,
    SaveKind kind,
    string sql,
    int[] parameters,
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

    /// <summary>Appends the statement's parameters in placeholder order: written or set columns, then key columns.</summary>
    public void WriteParameters(ParameterWriter writer)
    {
        foreach (int property in parameters)
            Tracker.Write(Entry, property, writer);
    }
}

/// <summary>Turns a save's pending entries into statements per spec §3.5 and §3.6.</summary>
[Experimental("DRDATA001")]
internal static class SaveCommandBuilder
{
    /// <summary>
    /// One command per entry that writes, ordered deletes, updates, inserts, each in tracking order. A Modified entry with
    /// nothing to set yields no command.
    /// </summary>
    public static List<SaveCommand> Build(DbContext context, IReadOnlyList<InternalEntry> pending)
    {
        SqlDialect dialect =
            context.Options.Provider?.Dialect
            ?? throw new InvalidOperationException("The context's options name no database provider; call UsePostgres.");
        StatementCache cache = context.GetStatements();
        List<SaveCommand> commands = [];
        foreach (SaveKind kind in (ReadOnlySpan<SaveKind>)[SaveKind.Delete, SaveKind.Update, SaveKind.Insert])
        {
            foreach (InternalEntry entry in pending)
            {
                if (KindOf(entry.State) == kind && Build(context.StateManager, cache, dialect, entry, kind) is { } command)
                    commands.Add(command);
            }
        }
        return commands;
    }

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
        SaveKind kind
    )
    {
        RuntimeEntityType type = entry.EntityType;
        EntityTracker tracker = manager.TrackerOf(type);
        IReadOnlyList<RuntimeProperty> properties = type.Properties;
        int keys = type.Key.Properties.Count;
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
                    if (
                        (entry.ToWrite[i >> 6] & (1UL << (i & 63))) != 0
                        && properties[i].Generated != ValueGeneration.OnAddOrUpdate
                    )
                        Mark(written, columns, i);
                    if (properties[i].Generated == ValueGeneration.OnAddOrUpdate)
                        returning.Add(i);
                }
                if (written.Count == 0)
                    return null;
                break;
        }

        int[] parameters = kind == SaveKind.Insert ? [.. written] : [.. written, .. Enumerable.Range(0, keys)];
        StatementForm form = kind switch
        {
            SaveKind.Insert => StatementForm.Insert,
            SaveKind.Update => StatementForm.Update,
            _ => StatementForm.Delete,
        };
        string sql = cache.GetOrAdd(type, form, columns, () => Generate(dialect, type, kind, written, returning));

        // Every value is checked and written once before any I/O, so a value the column or the driver refuses fails the
        // save for its entry with nothing sent.
        var sizer = new ParameterSizer();
        int current = -1;
        try
        {
            foreach (int property in parameters)
            {
                current = property;
                CheckDateTime(tracker, entry, properties[property]);
                tracker.Write(entry, property, sizer);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            throw SaveExecutor.EntryFailure(
                manager,
                $"The value of {type.ClrType.Name}.{properties[current].Name} cannot be written",
                entry,
                exception
            );
        }
        return new SaveCommand(entry, tracker, kind, sql, parameters, [.. returning], sizer.Bytes);
    }

    // Spec §3.6: Kind Utc for timestamp with time zone, Unspecified for any other store type, Local for none.
    private static void CheckDateTime(EntityTracker tracker, InternalEntry entry, RuntimeProperty property)
    {
        if (property.Kind != ScalarKind.DateTime)
            return;
        ScalarValue value = tracker.Get(entry, property.Index);
        if (value.IsNull)
            return;
        DateTimeKind kind = value.AsDateTime().Kind;
        DateTimeKind expected = IsTimestampWithTimeZone(property.StoreType) ? DateTimeKind.Utc : DateTimeKind.Unspecified;
        if (kind == expected)
            return;
        throw new ArgumentException(
            $"{entry.EntityType.ClrType.Name}.{property.Name}: a DateTime of Kind {kind} cannot be written to a column of type "
                + $"{property.StoreType}, which takes Kind {expected}."
        );
    }

    private static bool IsTimestampWithTimeZone(string storeType)
    {
        string name = storeType.Trim().ToLowerInvariant();
        int open = name.IndexOf('(', StringComparison.Ordinal);
        int close = name.IndexOf(')', StringComparison.Ordinal);
        if (open >= 0 && close > open)
            name = name[..open].TrimEnd() + name[(close + 1)..];
        return name is "timestamptz" or "timestamp with time zone";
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
        List<int> returning
    )
    {
        var table = new SqlTable(type.Schema, type.Table);
        SqlColumn[] Columns(IEnumerable<int> indexes) =>
            [.. indexes.Select(i => type.Properties[i]).Select(p => new SqlColumn(p.Column, p.StoreType, p.Kind))];
        SqlColumn[] key = Columns(Enumerable.Range(0, type.Key.Properties.Count));
        return kind switch
        {
            SaveKind.Insert => dialect.Generate(new InsertStatement(table, Columns(written), Columns(returning))),
            SaveKind.Update => dialect.Generate(new UpdateStatement(table, Columns(written), key, Columns(returning))),
            _ => dialect.Generate(new DeleteStatement(table, key)),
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

        public override void AddArray<T>(ReadOnlySpan<T> values) => Bytes += Prefix + (16L * values.Length);
    }
}
