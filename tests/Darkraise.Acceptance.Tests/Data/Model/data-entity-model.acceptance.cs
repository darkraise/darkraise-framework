// Test fixtures name entity members after their types and share static counters between threads on purpose.
#pragma warning disable CA1069, CA1304, CA1311, CA1711, CA1720, CA1822, CA1825, CA2014, CA2201, CA2211, xUnit1031
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Metadata;
using Darkraise.Data.Metadata.Builders;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Testing;
using Darkraise.Data.Testing.Behaviour.Postgres;
using Darkraise.Tests.Data.Guards;
using Xunit;

namespace Darkraise.Tests.Data.Model.Acceptance;

// Acceptance tests A1 to A27 of the data-entity-model spec that run in this project, written from the spec's text: the
// expected tables, columns, store types, kinds, values and messages are literals here, not read from the code under
// test. The statements that need a pushed branch (A23), a NativeAOT publish (A1, A3, A20's symbol half, A27) or the
// containers (A2, A22) are run by commands, which the acceptance report lists.
public sealed partial class DataEntityModelAcceptanceTests
{
    private const string Connection = "Host=127.0.0.1;Port=1;Username=u;Password=p;Database=d";

    // A blocking call on a thread of its own: a pool starved by other tests starts a task too late.
    private static Task<T> OwnThread<T>(Func<T> call) =>
        Task.Factory.StartNew(call, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // Enums over each supported underlying width.
    public enum ByteEnum : byte
    {
        Zero = 0,
        One = 1,
        Max = 255,
    }

    public enum SByteEnum : sbyte
    {
        Min = -128,
        Zero = 0,
        Max = 127,
    }

    public enum ShortEnum : short
    {
        Min = -32768,
        Zero = 0,
        Max = 32767,
    }

    public enum UShortEnum : ushort
    {
        Zero = 0,
        Max = 65535,
    }

    public enum IntEnum
    {
        Min = int.MinValue,
        Zero = 0,
        Max = int.MaxValue,
    }

    public enum UIntEnum : uint
    {
        Zero = 0,
        Max = uint.MaxValue,
    }

    public enum LongEnum : long
    {
        Min = long.MinValue,
        Zero = 0,
        Max = long.MaxValue,
    }

    public enum ULongEnum : ulong
    {
        Zero = 0,
        Max = ulong.MaxValue,
    }

    public enum Shade
    {
        None = 0,
        Red = 1,
        Green = 2,
        Blue = 3,
    }

    // Two members share a value: a read accepts both names, a write uses the ordinally smallest.
    public enum Twin
    {
        Zero = 0,
        Zulu = 1,
        Alpha = 1,
        Other = 2,
    }

    [Flags]
    public enum Bits
    {
        None = 0,
        One = 1,
        Two = 2,
    }

    // Every R19 kind in its plain and nullable form.
    public sealed class Kinds
    {
        public int Id { get; set; }
        public bool Flag { get; set; }
        public short Small { get; set; }
        public int Int { get; set; }
        public long Big { get; set; }
        public float Single { get; set; }
        public double Double { get; set; }
        public decimal Money { get; set; }
        public string Text { get; set; } = "";
        public byte[] Blob { get; set; } = [];
        public Guid Uid { get; set; }
        public DateOnly Day { get; set; }
        public TimeOnly Clock { get; set; }
        public DateTime Stamp { get; set; }
        public DateTimeOffset Offset { get; set; }
        public TimeSpan Span { get; set; }
        public bool? NFlag { get; set; }
        public short? NSmall { get; set; }
        public int? NInt { get; set; }
        public long? NBig { get; set; }
        public float? NSingle { get; set; }
        public double? NDouble { get; set; }
        public decimal? NMoney { get; set; }
        public string? NText { get; set; }
        public byte[]? NBlob { get; set; }
        public Guid? NUid { get; set; }
        public DateOnly? NDay { get; set; }
        public TimeOnly? NClock { get; set; }
        public DateTime? NStamp { get; set; }
        public DateTimeOffset? NOffset { get; set; }
        public TimeSpan? NSpan { get; set; }
    }

    // An enum over each supported underlying width, plain and named nullable, and an enum stored as text.
    public sealed class Enums
    {
        public int Id { get; set; }
        public ByteEnum EByte { get; set; }
        public SByteEnum ESByte { get; set; }
        public ShortEnum EShort { get; set; }
        public UShortEnum EUShort { get; set; }
        public IntEnum EInt { get; set; }
        public UIntEnum EUInt { get; set; }
        public LongEnum ELong { get; set; }
        public ByteEnum? NByte { get; set; }
        public SByteEnum? NSByte { get; set; }
        public ShortEnum? NShort { get; set; }
        public UShortEnum? NUShort { get; set; }
        public IntEnum? NInt { get; set; }
        public UIntEnum? NUInt { get; set; }
        public LongEnum? NLong { get; set; }
        public Shade Shade { get; set; }
        public Shade? NShade { get; set; }
    }

    public sealed class Twins
    {
        public int Id { get; set; }
        public Twin Twin { get; set; }
        public Twin? NTwin { get; set; }
    }

    public abstract class Keyed<TKey>
    {
        public TKey Id { get; private set; } = default!;

        public string Secret { get; private set; } = "";

        [Column("tag_col")]
        public string Tag { get; private set; } = "";
    }

    public sealed class Gadget : Keyed<int>
    {
        public string Name { get; set; } = "";
    }

    public sealed class ShortKey
    {
        public short Id { get; set; }
    }

    public sealed class LongKey
    {
        public long Id { get; set; }
    }

    public sealed class GuidKey
    {
        public Guid Id { get; set; }
    }

    public sealed class StringKey
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public sealed class AnnotatedStringKey
    {
        public string? Id { get; set; }
    }

    public sealed class Part
    {
        public int Id { get; set; }
        public int PARTID { get; set; }
    }

    public sealed class Widget
    {
        public int widgetid { get; set; }
        public string Name { get; set; } = "";
        public string? Note { get; set; }
        public int? Quantity { get; set; }
    }

#nullable disable
    public sealed class Oblivious
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public byte[] Blob { get; set; }
    }

#nullable restore

    public sealed class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class Mapped
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    public class Setters
    {
        public int Id { get; set; }
        public string Private { get; private set; } = "";
        public string Protected { get; protected set; } = "";
        public int Init { get; init; }
        public string Inner { get; internal set; } = "";
        public int Computed => Id * 2;
        public string Doubled => Private + Private;
    }

    public class OverBase
    {
        public int Id { get; set; }
        public virtual string Label { get; set; } = "";
    }

    public sealed class OverGetter : OverBase
    {
        public override string Label
        {
            get => base.Label;
        }
    }

    public sealed class OverBoth : OverBase
    {
        public override string Label
        {
            set => base.Label = value;
        }
    }

    public sealed class Order
    {
        public int CustomerId { get; set; }
        public string Number { get; set; } = "";
        public Shade Status { get; set; }
        public Shade? Review { get; set; }
        public string? Note { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime Placed { get; set; }
    }

    public sealed class Pair
    {
        public int First { get; set; }
        public string Second { get; set; } = "";
        public long Third { get; set; }
    }

    public sealed class RecordingReader(string[] names, object?[] row) : RowReader
    {
        private readonly Dictionary<int, Exception> failures = [];

        public static RecordingReader Of(params (string Column, object? Value)[] cells) =>
            new([.. cells.Select(cell => cell.Column)], [.. cells.Select(cell => cell.Value)]);

        public void ThrowOn(string column, Exception exception) => failures[Array.IndexOf(names, column)] = exception;

        public override int FieldCount => names.Length;

        public override long RecordsAffected => -1;

        public override long LastInsertId => 0;

        public override ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default) => new(true);

        public override ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default) => new(false);

        public override string GetFieldName(int ordinal) => names[ordinal];

        public override int GetOrdinal(string name)
        {
            int found = Array.IndexOf(names, name);
            return found >= 0 ? found : throw new IndexOutOfRangeException("No such column.");
        }

        public override bool IsNull(int ordinal) => row[ordinal] is null;

        public override bool GetBoolean(int ordinal) => Get<bool>(ordinal);

        public override short GetInt16(int ordinal) => Get<short>(ordinal);

        public override int GetInt32(int ordinal) => Get<int>(ordinal);

        public override long GetInt64(int ordinal) => Get<long>(ordinal);

        public override float GetSingle(int ordinal) => Get<float>(ordinal);

        public override double GetDouble(int ordinal) => Get<double>(ordinal);

        public override decimal GetDecimal(int ordinal) => Get<decimal>(ordinal);

        public override string GetString(int ordinal) => Get<string>(ordinal);

        public override byte[] GetBytes(int ordinal) => Get<byte[]>(ordinal);

        public override Guid GetGuid(int ordinal) => Get<Guid>(ordinal);

        public override DateOnly GetDateOnly(int ordinal) => Get<DateOnly>(ordinal);

        public override TimeOnly GetTimeOnly(int ordinal) => Get<TimeOnly>(ordinal);

        public override DateTime GetDateTime(int ordinal) => Get<DateTime>(ordinal);

        public override DateTimeOffset GetDateTimeOffset(int ordinal) => Get<DateTimeOffset>(ordinal);

        public override TimeSpan GetTimeSpan(int ordinal) => Get<TimeSpan>(ordinal);

        public override ValueTask DisposeAsync() => default;

        private T Get<T>(int ordinal)
        {
            if (failures.TryGetValue(ordinal, out Exception? failure))
                throw failure;
            return row[ordinal] is T value ? value : throw new InvalidCastException("The column does not hold that type.");
        }
    }

    // Records each parameter with its kind; a NULL is (kind, null).
    public sealed class Recorder : ParameterWriter
    {
        public List<(ScalarKind Kind, object? Value)> Written { get; } = [];

        public int UntypedNulls { get; private set; }

        public override void Add(bool value) => Written.Add((ScalarKind.Boolean, value));

        public override void Add(short value) => Written.Add((ScalarKind.Int16, value));

        public override void Add(int value) => Written.Add((ScalarKind.Int32, value));

        public override void Add(long value) => Written.Add((ScalarKind.Int64, value));

        public override void Add(float value) => Written.Add((ScalarKind.Single, value));

        public override void Add(double value) => Written.Add((ScalarKind.Double, value));

        public override void Add(decimal value) => Written.Add((ScalarKind.Decimal, value));

        public override void Add(string value) => Written.Add((ScalarKind.String, value));

        public override void Add(byte[] value) => Written.Add((ScalarKind.Bytes, value));

        public override void Add(Guid value) => Written.Add((ScalarKind.Guid, value));

        public override void Add(DateOnly value) => Written.Add((ScalarKind.DateOnly, value));

        public override void Add(TimeOnly value) => Written.Add((ScalarKind.TimeOnly, value));

        public override void Add(DateTime value) => Written.Add((ScalarKind.DateTime, value));

        public override void Add(DateTimeOffset value) => Written.Add((ScalarKind.DateTimeOffset, value));

        public override void Add(TimeSpan value) => Written.Add((ScalarKind.TimeSpan, value));

        public override void AddNull(ScalarKind kind) => Written.Add((kind, null));

        public override void AddNull() => UntypedNulls++;

        public override void AddArray<T>(ReadOnlySpan<T> values) => throw new NotSupportedException();
    }

    // Writes nothing down and allocates nothing.
    public sealed class Sink : ParameterWriter
    {
        public int Count { get; private set; }

        public override void Add(bool value) => Count++;

        public override void Add(short value) => Count++;

        public override void Add(int value) => Count++;

        public override void Add(long value) => Count++;

        public override void Add(float value) => Count++;

        public override void Add(double value) => Count++;

        public override void Add(decimal value) => Count++;

        public override void Add(string value) => Count++;

        public override void Add(byte[] value) => Count++;

        public override void Add(Guid value) => Count++;

        public override void Add(DateOnly value) => Count++;

        public override void Add(TimeOnly value) => Count++;

        public override void Add(DateTime value) => Count++;

        public override void Add(DateTimeOffset value) => Count++;

        public override void Add(TimeSpan value) => Count++;

        public override void AddNull(ScalarKind kind) => Count++;

        public override void AddNull() => Count++;

        public override void AddArray<T>(ReadOnlySpan<T> values) => Count++;
    }

    // Contexts: one runtime type per scenario, because the model table is process-wide.

    public sealed class KindsContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Kinds> Kinds => Set<Kinds>();
        public DbSet<Enums> Enums => Set<Enums>();
        public DbSet<Twins> Twins => Set<Twins>();
        public DbSet<Gadget> Gadgets => Set<Gadget>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Enums>(entity =>
            {
                entity.Property(e => e.NByte);
                entity.Property(e => e.NSByte);
                entity.Property(e => e.NShort);
                entity.Property(e => e.NUShort);
                entity.Property(e => e.NInt);
                entity.Property(e => e.NUInt);
                entity.Property(e => e.NLong);
                entity.Property(e => e.NShade).HasConversion<string>();
                entity.Property(e => e.Shade).HasConversion<string>();
            });
            modelBuilder.Entity<Twins>(entity =>
            {
                entity.Property(e => e.Twin).HasConversion<string>();
                entity.Property(e => e.NTwin).HasConversion<string>();
            });
            modelBuilder.Entity<Gadget>(entity => entity.Property(g => g.Secret).HasColumnName("secret_col"));
        }
    }

    public sealed class WideContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Wide64> Wide64 => Set<Wide64>();
        public DbSet<Wide65> Wide65 => Set<Wide65>();
        public DbSet<Wide130> Wide130 => Set<Wide130>();
    }

    private static DbContextOptions<T> OptionsOf<T>()
        where T : DbContext => new DbContextOptionsBuilder<T>().UsePostgres(Connection).Options;

    private static T Create<T>()
        where T : DbContext => (T)Activator.CreateInstance(typeof(T), OptionsOf<T>())!;

    private static RuntimeModel ModelOf<T>()
        where T : DbContext => Create<T>().GetModel();

    private static RuntimeEntityType<TEntity> TypeOf<TEntity>(RuntimeModel model)
        where TEntity : class => Assert.IsType<RuntimeEntityType<TEntity>>(model.FindEntityType(typeof(TEntity)));

    private static RuntimeProperty Prop(RuntimeEntityType entity, string name) =>
        entity.Properties.Single(property => property.Name == name);

    public sealed class Wide64
    {
        public int Id { get; set; }
        public int P000 { get; set; }
        public int P001 { get; set; }
        public int P002 { get; set; }
        public int P003 { get; set; }
        public int P004 { get; set; }
        public int P005 { get; set; }
        public int P006 { get; set; }
        public int P007 { get; set; }
        public int P008 { get; set; }
        public int P009 { get; set; }
        public int P010 { get; set; }
        public int P011 { get; set; }
        public int P012 { get; set; }
        public int P013 { get; set; }
        public int P014 { get; set; }
        public int P015 { get; set; }
        public int P016 { get; set; }
        public int P017 { get; set; }
        public int P018 { get; set; }
        public int P019 { get; set; }
        public int P020 { get; set; }
        public int P021 { get; set; }
        public int P022 { get; set; }
        public int P023 { get; set; }
        public int P024 { get; set; }
        public int P025 { get; set; }
        public int P026 { get; set; }
        public int P027 { get; set; }
        public int P028 { get; set; }
        public int P029 { get; set; }
        public int P030 { get; set; }
        public int P031 { get; set; }
        public int P032 { get; set; }
        public int P033 { get; set; }
        public int P034 { get; set; }
        public int P035 { get; set; }
        public int P036 { get; set; }
        public int P037 { get; set; }
        public int P038 { get; set; }
        public int P039 { get; set; }
        public int P040 { get; set; }
        public int P041 { get; set; }
        public int P042 { get; set; }
        public int P043 { get; set; }
        public int P044 { get; set; }
        public int P045 { get; set; }
        public int P046 { get; set; }
        public int P047 { get; set; }
        public int P048 { get; set; }
        public int P049 { get; set; }
        public int P050 { get; set; }
        public int P051 { get; set; }
        public int P052 { get; set; }
        public int P053 { get; set; }
        public int P054 { get; set; }
        public int P055 { get; set; }
        public int P056 { get; set; }
        public int P057 { get; set; }
        public int P058 { get; set; }
        public int P059 { get; set; }
        public int P060 { get; set; }
        public int P061 { get; set; }
        public int P062 { get; set; }
    }

    public sealed class Wide65
    {
        public int Id { get; set; }
        public int P000 { get; set; }
        public int P001 { get; set; }
        public int P002 { get; set; }
        public int P003 { get; set; }
        public int P004 { get; set; }
        public int P005 { get; set; }
        public int P006 { get; set; }
        public int P007 { get; set; }
        public int P008 { get; set; }
        public int P009 { get; set; }
        public int P010 { get; set; }
        public int P011 { get; set; }
        public int P012 { get; set; }
        public int P013 { get; set; }
        public int P014 { get; set; }
        public int P015 { get; set; }
        public int P016 { get; set; }
        public int P017 { get; set; }
        public int P018 { get; set; }
        public int P019 { get; set; }
        public int P020 { get; set; }
        public int P021 { get; set; }
        public int P022 { get; set; }
        public int P023 { get; set; }
        public int P024 { get; set; }
        public int P025 { get; set; }
        public int P026 { get; set; }
        public int P027 { get; set; }
        public int P028 { get; set; }
        public int P029 { get; set; }
        public int P030 { get; set; }
        public int P031 { get; set; }
        public int P032 { get; set; }
        public int P033 { get; set; }
        public int P034 { get; set; }
        public int P035 { get; set; }
        public int P036 { get; set; }
        public int P037 { get; set; }
        public int P038 { get; set; }
        public int P039 { get; set; }
        public int P040 { get; set; }
        public int P041 { get; set; }
        public int P042 { get; set; }
        public int P043 { get; set; }
        public int P044 { get; set; }
        public int P045 { get; set; }
        public int P046 { get; set; }
        public int P047 { get; set; }
        public int P048 { get; set; }
        public int P049 { get; set; }
        public int P050 { get; set; }
        public int P051 { get; set; }
        public int P052 { get; set; }
        public int P053 { get; set; }
        public int P054 { get; set; }
        public int P055 { get; set; }
        public int P056 { get; set; }
        public int P057 { get; set; }
        public int P058 { get; set; }
        public int P059 { get; set; }
        public int P060 { get; set; }
        public int P061 { get; set; }
        public int P062 { get; set; }
        public int P063 { get; set; }
    }

    public sealed class Wide130
    {
        public int Id { get; set; }
        public int P000 { get; set; }
        public int P001 { get; set; }
        public int P002 { get; set; }
        public int P003 { get; set; }
        public int P004 { get; set; }
        public int P005 { get; set; }
        public int P006 { get; set; }
        public int P007 { get; set; }
        public int P008 { get; set; }
        public int P009 { get; set; }
        public int P010 { get; set; }
        public int P011 { get; set; }
        public int P012 { get; set; }
        public int P013 { get; set; }
        public int P014 { get; set; }
        public int P015 { get; set; }
        public int P016 { get; set; }
        public int P017 { get; set; }
        public int P018 { get; set; }
        public int P019 { get; set; }
        public int P020 { get; set; }
        public int P021 { get; set; }
        public int P022 { get; set; }
        public int P023 { get; set; }
        public int P024 { get; set; }
        public int P025 { get; set; }
        public int P026 { get; set; }
        public int P027 { get; set; }
        public int P028 { get; set; }
        public int P029 { get; set; }
        public int P030 { get; set; }
        public int P031 { get; set; }
        public int P032 { get; set; }
        public int P033 { get; set; }
        public int P034 { get; set; }
        public int P035 { get; set; }
        public int P036 { get; set; }
        public int P037 { get; set; }
        public int P038 { get; set; }
        public int P039 { get; set; }
        public int P040 { get; set; }
        public int P041 { get; set; }
        public int P042 { get; set; }
        public int P043 { get; set; }
        public int P044 { get; set; }
        public int P045 { get; set; }
        public int P046 { get; set; }
        public int P047 { get; set; }
        public int P048 { get; set; }
        public int P049 { get; set; }
        public int P050 { get; set; }
        public int P051 { get; set; }
        public int P052 { get; set; }
        public int P053 { get; set; }
        public int P054 { get; set; }
        public int P055 { get; set; }
        public int P056 { get; set; }
        public int P057 { get; set; }
        public int P058 { get; set; }
        public int P059 { get; set; }
        public int P060 { get; set; }
        public int P061 { get; set; }
        public int P062 { get; set; }
        public int P063 { get; set; }
        public int P064 { get; set; }
        public int P065 { get; set; }
        public int P066 { get; set; }
        public int P067 { get; set; }
        public int P068 { get; set; }
        public int P069 { get; set; }
        public int P070 { get; set; }
        public int P071 { get; set; }
        public int P072 { get; set; }
        public int P073 { get; set; }
        public int P074 { get; set; }
        public int P075 { get; set; }
        public int P076 { get; set; }
        public int P077 { get; set; }
        public int P078 { get; set; }
        public int P079 { get; set; }
        public int P080 { get; set; }
        public int P081 { get; set; }
        public int P082 { get; set; }
        public int P083 { get; set; }
        public int P084 { get; set; }
        public int P085 { get; set; }
        public int P086 { get; set; }
        public int P087 { get; set; }
        public int P088 { get; set; }
        public int P089 { get; set; }
        public int P090 { get; set; }
        public int P091 { get; set; }
        public int P092 { get; set; }
        public int P093 { get; set; }
        public int P094 { get; set; }
        public int P095 { get; set; }
        public int P096 { get; set; }
        public int P097 { get; set; }
        public int P098 { get; set; }
        public int P099 { get; set; }
        public int P100 { get; set; }
        public int P101 { get; set; }
        public int P102 { get; set; }
        public int P103 { get; set; }
        public int P104 { get; set; }
        public int P105 { get; set; }
        public int P106 { get; set; }
        public int P107 { get; set; }
        public int P108 { get; set; }
        public int P109 { get; set; }
        public int P110 { get; set; }
        public int P111 { get; set; }
        public int P112 { get; set; }
        public int P113 { get; set; }
        public int P114 { get; set; }
        public int P115 { get; set; }
        public int P116 { get; set; }
        public int P117 { get; set; }
        public int P118 { get; set; }
        public int P119 { get; set; }
        public int P120 { get; set; }
        public int P121 { get; set; }
        public int P122 { get; set; }
        public int P123 { get; set; }
        public int P124 { get; set; }
        public int P125 { get; set; }
        public int P126 { get; set; }
        public int P127 { get; set; }
        public int P128 { get; set; }
    }

    // A1 (the JIT half; the NativeAOT half is the shipped data test app run with no server, see the report)

    private static Kinds Filled() =>
        new()
        {
            Id = 7,
            Flag = true,
            Small = -12,
            Int = 70000,
            Big = 5_000_000_000,
            Single = 1.5f,
            Double = -2.25,
            Money = 123.45m,
            Text = "héllo",
            Blob = [1, 2, 3],
            Uid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
            Day = new DateOnly(2024, 2, 29),
            Clock = new TimeOnly(13, 14, 15, 160),
            Stamp = new DateTime(2024, 2, 29, 1, 2, 3, DateTimeKind.Utc),
            Offset = new DateTimeOffset(2024, 2, 29, 1, 2, 3, TimeSpan.FromHours(2)),
            Span = TimeSpan.FromMinutes(90),
            NFlag = false,
            NSmall = 5,
            NInt = -6,
            NBig = 7,
            NSingle = 0.25f,
            NDouble = 8.5,
            NMoney = -9.5m,
            NText = "n",
            NBlob = [9],
            NUid = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            NDay = new DateOnly(1999, 12, 31),
            NClock = new TimeOnly(0, 0, 1),
            NStamp = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            NOffset = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero),
            NSpan = TimeSpan.FromTicks(-50),
        };

    private static Kinds WithNulls() =>
        new()
        {
            Id = 8,
            Text = "",
            Blob = [],
        };

    private static Dictionary<string, (ScalarKind Kind, object? Value)> WrittenKinds(Kinds k) =>
        new()
        {
            ["Id"] = (ScalarKind.Int32, k.Id),
            ["Flag"] = (ScalarKind.Boolean, k.Flag),
            ["Small"] = (ScalarKind.Int16, k.Small),
            ["Int"] = (ScalarKind.Int32, k.Int),
            ["Big"] = (ScalarKind.Int64, k.Big),
            ["Single"] = (ScalarKind.Single, k.Single),
            ["Double"] = (ScalarKind.Double, k.Double),
            ["Money"] = (ScalarKind.Decimal, k.Money),
            ["Text"] = (ScalarKind.String, k.Text),
            ["Blob"] = (ScalarKind.Bytes, k.Blob),
            ["Uid"] = (ScalarKind.Guid, k.Uid),
            ["Day"] = (ScalarKind.DateOnly, k.Day),
            ["Clock"] = (ScalarKind.TimeOnly, k.Clock),
            ["Stamp"] = (ScalarKind.DateTime, k.Stamp),
            ["Offset"] = (ScalarKind.DateTimeOffset, k.Offset),
            ["Span"] = (ScalarKind.TimeSpan, k.Span),
            ["NFlag"] = (ScalarKind.Boolean, k.NFlag),
            ["NSmall"] = (ScalarKind.Int16, k.NSmall),
            ["NInt"] = (ScalarKind.Int32, k.NInt),
            ["NBig"] = (ScalarKind.Int64, k.NBig),
            ["NSingle"] = (ScalarKind.Single, k.NSingle),
            ["NDouble"] = (ScalarKind.Double, k.NDouble),
            ["NMoney"] = (ScalarKind.Decimal, k.NMoney),
            ["NText"] = (ScalarKind.String, k.NText),
            ["NBlob"] = (ScalarKind.Bytes, k.NBlob),
            ["NUid"] = (ScalarKind.Guid, k.NUid),
            ["NDay"] = (ScalarKind.DateOnly, k.NDay),
            ["NClock"] = (ScalarKind.TimeOnly, k.NClock),
            ["NStamp"] = (ScalarKind.DateTime, k.NStamp),
            ["NOffset"] = (ScalarKind.DateTimeOffset, k.NOffset),
            ["NSpan"] = (ScalarKind.TimeSpan, k.NSpan),
        };

    private static Enums FilledEnums() =>
        new()
        {
            Id = 3,
            EByte = ByteEnum.Max,
            ESByte = SByteEnum.Min,
            EShort = ShortEnum.Min,
            EUShort = UShortEnum.Max,
            EInt = IntEnum.Min,
            EUInt = UIntEnum.Max,
            ELong = LongEnum.Min,
            NByte = null,
            NSByte = SByteEnum.Max,
            NShort = null,
            NUShort = UShortEnum.Zero,
            NInt = null,
            NUInt = UIntEnum.Zero,
            NLong = LongEnum.Max,
            Shade = Shade.Green,
            NShade = null,
        };

    // Each enum is written as its underlying integer widened to the next kind that holds it.
    private static Dictionary<string, (ScalarKind Kind, object? Value)> WrittenEnums(Enums e) =>
        new()
        {
            ["Id"] = (ScalarKind.Int32, e.Id),
            ["EByte"] = (ScalarKind.Int16, (short)(byte)e.EByte),
            ["ESByte"] = (ScalarKind.Int16, (short)(sbyte)e.ESByte),
            ["EShort"] = (ScalarKind.Int16, (short)e.EShort),
            ["EUShort"] = (ScalarKind.Int32, (int)(ushort)e.EUShort),
            ["EInt"] = (ScalarKind.Int32, (int)e.EInt),
            ["EUInt"] = (ScalarKind.Int64, (long)(uint)e.EUInt),
            ["ELong"] = (ScalarKind.Int64, (long)e.ELong),
            ["NByte"] = (ScalarKind.Int16, e.NByte is { } a ? (short)(byte)a : null),
            ["NSByte"] = (ScalarKind.Int16, e.NSByte is { } b ? (short)(sbyte)b : null),
            ["NShort"] = (ScalarKind.Int16, e.NShort is { } c ? (short)c : null),
            ["NUShort"] = (ScalarKind.Int32, e.NUShort is { } d ? (int)(ushort)d : null),
            ["NInt"] = (ScalarKind.Int32, e.NInt is { } f ? (int)f : null),
            ["NUInt"] = (ScalarKind.Int64, e.NUInt is { } g ? (long)(uint)g : null),
            ["NLong"] = (ScalarKind.Int64, e.NLong is { } h ? (long)h : null),
            ["Shade"] = (ScalarKind.String, e.Shade.ToString()),
            ["NShade"] = (ScalarKind.String, e.NShade?.ToString()),
        };

    private static List<(ScalarKind Kind, object? Value)> WriteAll<TEntity>(RuntimeEntityType<TEntity> type, TEntity entity)
        where TEntity : class
    {
        Recorder recorder = new();
        foreach (ColumnBinder<TEntity> binder in type.Binders)
            binder.Write(entity, recorder);
        return recorder.Written;
    }

    private static void AssertWritten<TEntity>(
        RuntimeEntityType<TEntity> type,
        TEntity entity,
        Dictionary<string, (ScalarKind Kind, object? Value)> expected
    )
        where TEntity : class
    {
        List<(ScalarKind Kind, object? Value)> written = WriteAll(type, entity);
        Assert.Equal(type.Properties.Count, written.Count);
        Assert.Equal(expected.Count, written.Count);
        for (int i = 0; i < written.Count; i++)
        {
            string name = type.Properties[i].Name;
            Assert.True(expected.ContainsKey(name), $"{name} is not expected");
            Assert.Equal(expected[name].Kind, written[i].Kind);
            Assert.Equal(expected[name].Value, written[i].Value);
        }
    }

    private static TEntity Materialize<TEntity>(
        RuntimeEntityType<TEntity> type,
        Dictionary<string, (ScalarKind Kind, object? Value)> row
    )
        where TEntity : class
    {
        RecordingReader reader = RecordingReader.Of([.. row.Select(cell => (cell.Key, cell.Value.Value))]);
        return EntityMaterializer<TEntity>.For(type, reader).Materialize(reader);
    }

    private static void AssertSame<TEntity>(TEntity expected, TEntity actual)
    {
        foreach (PropertyInfo property in typeof(TEntity).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            Assert.Equal(property.GetValue(expected), property.GetValue(actual));
    }

    [Fact]
    public void A1_every_r19_kind_in_plain_and_nullable_form_writes_materializes_snapshots_compares_and_keys()
    {
        RuntimeEntityType<Kinds> type = TypeOf<Kinds>(ModelOf<KindsContext>());
        foreach (Kinds kinds in new[] { Filled(), WithNulls() })
        {
            Dictionary<string, (ScalarKind Kind, object? Value)> expected = WrittenKinds(kinds);
            AssertWritten(type, kinds, expected);
            AssertSame(kinds, Materialize(type, expected));

            ScalarValue[] snapshot = type.Snapshot(kinds);
            Assert.Equal(31, snapshot.Length);
            Span<ulong> changed = new ulong[type.ChangeWords];
            type.Compare(kinds, snapshot, changed);
            Assert.True(changed.IndexOfAnyExcept(0UL) < 0);
            Assert.Equal(ScalarValue.From(kinds.Id), type.GetKey(kinds));
        }
    }

    [Fact]
    public void A1_every_enum_width_plain_and_named_nullable_and_text_writes_materializes_and_snapshots()
    {
        RuntimeEntityType<Enums> type = TypeOf<Enums>(ModelOf<KindsContext>());
        Enums enums = FilledEnums();
        Dictionary<string, (ScalarKind Kind, object? Value)> expected = WrittenEnums(enums);

        AssertWritten(type, enums, expected);
        AssertSame(enums, Materialize(type, expected));

        ScalarValue[] snapshot = type.Snapshot(enums);
        Span<ulong> changed = stackalloc ulong[type.ChangeWords];
        type.Compare(enums, snapshot, changed);
        Assert.True(changed.IndexOfAnyExcept(0UL) < 0);
        Assert.Equal(ScalarValue.From(3), type.GetKey(enums));
    }

    [Fact]
    public void A1_a_generic_base_class_declaring_private_setters_over_its_key_type_is_mapped()
    {
        RuntimeEntityType<Gadget> type = TypeOf<Gadget>(ModelOf<KindsContext>());
        Dictionary<string, (ScalarKind Kind, object? Value)> row = new()
        {
            ["Id"] = (ScalarKind.Int32, 9),
            ["secret_col"] = (ScalarKind.String, "s"),
            ["tag_col"] = (ScalarKind.String, "t"),
            ["Name"] = (ScalarKind.String, "n"),
        };

        Gadget gadget = Materialize(type, row);

        Assert.Equal(9, gadget.Id);
        Assert.Equal("s", gadget.Secret);
        Assert.Equal("t", gadget.Tag);
        Assert.Equal("n", gadget.Name);
        Assert.Equal(["Id", "Name", "Secret", "Tag"], type.Properties.Select(p => p.Name).Order(StringComparer.Ordinal));
        List<(ScalarKind Kind, object? Value)> written = WriteAll(type, gadget);
        Assert.Equal(4, written.Count);
        Assert.Contains((ScalarKind.Int32, (object?)9), written);
        Assert.Contains((ScalarKind.String, (object?)"s"), written);
        Assert.Equal(ScalarValue.From(9), type.GetKey(gadget));
    }

    // A4

    public sealed class KeysContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<StringKey> StringKeys => Set<StringKey>();
        public DbSet<GuidKey> GuidKeys => Set<GuidKey>();
        public DbSet<LongKey> LongKeys => Set<LongKey>();
        public DbSet<Pair> Pairs => Set<Pair>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Pair>().HasKey(nameof(Pair.Second), nameof(Pair.First));
    }

    public sealed class LambdaKeyContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Pair> Pairs => Set<Pair>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Pair>().HasKey(p => new { p.Second, p.First });
    }

    [Collection(AllocationCollectionDefinition.Name)]
    public sealed class AllocationBudgets
    {
        private const int Rows = 1000;

        private const int Passes = 3;

        // A measurement matches its budget when they differ by less than Margin: an allocation per iteration adds at least
        // 24 bytes to each of Rows iterations, far above it, and a missing one removes as much. Each path needs one matching
        // pass of its own, while an allocation in the path shows in every pass.
        private const long Margin = 1024;

        private static long Allocated() => GC.GetAllocatedBytesForCurrentThread();

        // The bytes Rows iterations of run allocate.
        private static long PerRows(Action<int> run)
        {
            long start = Allocated();
            run(Rows);
            return Allocated() - start;
        }

        private static bool Matches(long budget, long allocated) => Math.Abs(allocated - budget) < Margin;

        // Each path's measurement closest to its budget over the passes, and every measurement for the failure message.
        private sealed class PassBudgets
        {
            private readonly Dictionary<string, (long Budget, long Measured)> closest = [];
            private readonly List<string> measurements = [];

            public void Add(string path, long budget, long measured)
            {
                measurements.Add($"{path} {measured}/{budget}");
                if (
                    !closest.TryGetValue(path, out (long Budget, long Measured) kept)
                    || Math.Abs(measured - budget) < Math.Abs(kept.Measured - kept.Budget)
                )
                    closest[path] = (budget, measured);
            }

            public bool AllMatch => closest.Values.All(entry => Matches(entry.Budget, entry.Measured));

            public void AssertAllMatch()
            {
                foreach ((string path, (long budget, long measured)) in closest)
                {
                    Assert.True(
                        Matches(budget, measured),
                        $"{path} allocated {measured} bytes against a budget of {budget} in every pass (measured/budget: {string.Join(", ", measurements)})"
                    );
                }
            }
        }

        [Fact]
        public void A4_materializing_writing_snapshotting_comparing_and_keying_allocate_only_what_the_same_entities_by_hand_do()
        {
            RuntimeModel model = ModelOf<KindsContext>();
            RuntimeEntityType<Kinds> type = TypeOf<Kinds>(model);
            Kinds kinds = Filled();
            RecordingReader reader = RecordingReader.Of([.. WrittenKinds(kinds).Select(cell => (cell.Key, cell.Value.Value))]);
            EntityMaterializer<Kinds> materializer = EntityMaterializer<Kinds>.For(type, reader);
            Sink sink = new();
            object[] keep = new object[Rows];
            Kinds[] entities = new Kinds[Rows];
            ulong[] changed = new ulong[type.ChangeWords];
            ScalarValue[] snapshot = type.Snapshot(kinds);

            PassBudgets budgets = new();
            for (int pass = 0; pass < Passes; pass++)
            {
                long materialized = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        entities[i] = materializer.Materialize(reader);
                });
                long handEntities = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        entities[i] = new Kinds();
                });
                long written = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                    {
                        for (int b = 0; b < type.Binders.Count; b++)
                            type.Binders[b].Write(kinds, sink);
                    }
                });
                long snapshots = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        keep[i] = type.Snapshot(kinds);
                });
                // The byte[] copies overwrite one slot: both objects are allocated all the same.
                long handSnapshots = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                    {
                        keep[i] = new ScalarValue[31];
                        keep[i] = new byte[3];
                        keep[i] = new byte[1];
                    }
                });
                long compared = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        type.Compare(kinds, snapshot, changed);
                });
                long keyed = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        _ = type.GetKey(kinds);
                });
                budgets.Add("materialize", handEntities, materialized);
                budgets.Add("write", 0, written);
                budgets.Add("snapshot", handSnapshots, snapshots);
                budgets.Add("compare", 0, compared);
                budgets.Add("key", 0, keyed);
                if (budgets.AllMatch)
                    break;
            }

            budgets.AssertAllMatch();
            Assert.Equal(Rows, entities.Count(entity => entity is not null));
        }

        [Fact]
        public void A4_entities_of_up_to_and_over_64_properties_allocate_only_their_snapshot_arrays()
        {
            RuntimeModel model = ModelOf<WideContext>();
            AssertWideBudget<Wide64>(TypeOf<Wide64>(model), 64, () => new Wide64());
            AssertWideBudget<Wide65>(TypeOf<Wide65>(model), 65, () => new Wide65());
            AssertWideBudget<Wide130>(TypeOf<Wide130>(model), 130, () => new Wide130());
        }

        private static void AssertWideBudget<TEntity>(RuntimeEntityType<TEntity> type, int properties, Func<TEntity> make)
            where TEntity : class
        {
            Assert.Equal(properties, type.Properties.Count);
            string[] names = [.. type.Properties.Select(property => property.Name)];
            RecordingReader reader = RecordingReader.Of([.. names.Select((name, i) => (name, (object?)(i + 100)))]);
            EntityMaterializer<TEntity> materializer = EntityMaterializer<TEntity>.For(type, reader);
            TEntity template = materializer.Materialize(reader);
            ScalarValue[] snapshot = type.Snapshot(template);
            Sink sink = new();
            object[] keep = new object[Rows];
            ulong[] changed = new ulong[type.ChangeWords];
            PassBudgets budgets = new();
            for (int pass = 0; pass < Passes; pass++)
            {
                long materialized = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        keep[i] = materializer.Materialize(reader);
                });
                long hand = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        keep[i] = make();
                });
                long written = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                    {
                        for (int b = 0; b < type.Binders.Count; b++)
                            type.Binders[b].Write(template, sink);
                    }
                });
                long snapshots = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        keep[i] = type.Snapshot(template);
                });
                long handSnapshots = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        keep[i] = new ScalarValue[properties];
                });
                long compared = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        type.Compare(template, snapshot, changed);
                });
                budgets.Add($"{typeof(TEntity).Name} materialize", hand, materialized);
                budgets.Add($"{typeof(TEntity).Name} write", 0, written);
                budgets.Add($"{typeof(TEntity).Name} snapshot", handSnapshots, snapshots);
                budgets.Add($"{typeof(TEntity).Name} compare", 0, compared);
                if (budgets.AllMatch)
                    break;
            }

            budgets.AssertAllMatch();
        }

        [Fact]
        public void A4_a_composite_key_allocates_only_its_array()
        {
            RuntimeEntityType<Pair> type = TypeOf<Pair>(ModelOf<KeysContext>());
            Pair pair = new()
            {
                First = 1,
                Second = "b",
                Third = 3,
            };
            RecordingReader reader = RecordingReader.Of(("First", 1), ("Second", "b"), ("Third", 3L));
            EntityMaterializer<Pair> materializer = EntityMaterializer<Pair>.For(type, reader);
            object[] keep = new object[Rows];
            // Each CompositeKey is a struct boxed into the object slot: one box (header, method table and the array reference)
            // on top of the array.
            long box = 3 * IntPtr.Size;
            PassBudgets budgets = new();
            for (int pass = 0; pass < Passes; pass++)
            {
                long fromEntity = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        keep[i] = type.GetCompositeKey(pair);
                });
                long hand = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        keep[i] = new ScalarValue[2];
                });
                long fromRow = PerRows(rows =>
                {
                    for (int i = 0; i < rows; i++)
                        keep[i] = materializer.ReadCompositeKey(reader);
                });
                budgets.Add("key from the entity", hand + Rows * box, fromEntity);
                budgets.Add("key from the row", hand + Rows * box, fromRow);
                if (budgets.AllMatch)
                    break;
            }

            budgets.AssertAllMatch();
        }
    }

    // A5

    [Fact]
    public void A5_every_kind_and_null_round_trips_exactly()
    {
        Assert.True(ScalarValue.From(true).AsBoolean());
        Assert.Equal((short)-5, ScalarValue.From((short)-5).AsInt16());
        Assert.Equal(int.MinValue, ScalarValue.From(int.MinValue).AsInt32());
        Assert.Equal(long.MaxValue, ScalarValue.From(long.MaxValue).AsInt64());
        Assert.Equal(1.5f, ScalarValue.From(1.5f).AsSingle());
        Assert.Equal(-2.25, ScalarValue.From(-2.25).AsDouble());
        Assert.Equal(79228162514264337593543950335m, ScalarValue.From(decimal.MaxValue).AsDecimal());
        Assert.Equal("héllo", ScalarValue.From("héllo").AsString());
        Assert.Equal(new byte[] { 0, 255 }, ScalarValue.From(new byte[] { 0, 255 }).AsBytes());
        Guid guid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        Assert.Equal(guid, ScalarValue.From(guid).AsGuid());
        Assert.Equal(new DateOnly(2024, 2, 29), ScalarValue.From(new DateOnly(2024, 2, 29)).AsDateOnly());
        Assert.Equal(new TimeOnly(1, 2, 3, 4), ScalarValue.From(new TimeOnly(1, 2, 3, 4)).AsTimeOnly());
        DateTime stamp = new(2024, 2, 29, 1, 2, 3, DateTimeKind.Utc);
        Assert.Equal(stamp, ScalarValue.From(stamp).AsDateTime());
        DateTimeOffset offset = new(2024, 2, 29, 1, 2, 3, TimeSpan.FromHours(-5));
        DateTimeOffset roundTripped = ScalarValue.From(offset).AsDateTimeOffset();
        Assert.Equal(offset, roundTripped);
        Assert.Equal(offset.Offset, roundTripped.Offset);
        Assert.Equal(TimeSpan.FromTicks(-77), ScalarValue.From(TimeSpan.FromTicks(-77)).AsTimeSpan());
        Assert.Equal(ScalarKind.Int64, ScalarValue.From(1L).Kind);

        foreach (ScalarKind kind in Enum.GetValues<ScalarKind>())
        {
            ScalarValue none = ScalarValue.Null(kind);
            Assert.True(none.IsNull);
            Assert.Equal(kind, none.Kind);
            Assert.Equal(none, ScalarValue.Null(kind));
            Assert.Equal(none.GetHashCode(), ScalarValue.Null(kind).GetHashCode());
        }
        Assert.True(ScalarValue.From((string?)null).IsNull);
        Assert.True(ScalarValue.From((byte[]?)null).IsNull);
        Assert.False(ScalarValue.From(0).IsNull);
        Assert.False(ScalarValue.From("").IsNull);
    }

    [Fact]
    public void A5_equality_follows_each_types_own_equals_except_byte_arrays_compared_by_content()
    {
        Assert.Equal(ScalarValue.From(1.0m), ScalarValue.From(1.00m));
        Assert.Equal(
            ScalarValue.From(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            ScalarValue.From(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Local))
        );
        Assert.Equal(
            ScalarValue.From(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)),
            ScalarValue.From(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc))
        );
        Assert.Equal(ScalarValue.From(float.NaN), ScalarValue.From(float.NaN));
        Assert.Equal(ScalarValue.From(double.NaN), ScalarValue.From(double.NaN));
        Assert.Equal(ScalarValue.From(0.0f), ScalarValue.From(-0.0f));
        Assert.Equal(ScalarValue.From(0.0), ScalarValue.From(-0.0));
        Assert.Equal(
            ScalarValue.From(new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            ScalarValue.From(new DateTimeOffset(2024, 1, 1, 14, 0, 0, TimeSpan.FromHours(2)))
        );
        Assert.Equal(ScalarValue.From(new byte[] { 1, 2, 3 }), ScalarValue.From(new byte[] { 1, 2, 3 }));
        Assert.Equal(ScalarValue.From(Array.Empty<byte>()), ScalarValue.From(new byte[0]));
        Assert.Equal(ScalarValue.From("abc"), ScalarValue.From(new string(['a', 'b', 'c'])));

        Assert.NotEqual(ScalarValue.From(new byte[] { 1, 2, 3 }), ScalarValue.From(new byte[] { 1, 2, 4 }));
        Assert.NotEqual(ScalarValue.From(new byte[] { 1, 2 }), ScalarValue.From(new byte[] { 1, 2, 0 }));
        Assert.NotEqual(ScalarValue.From("abc"), ScalarValue.From("ABC"));
        Assert.NotEqual(ScalarValue.From(1), ScalarValue.From(2));
        Assert.NotEqual(ScalarValue.From(1), ScalarValue.From(1L));
        Assert.NotEqual(ScalarValue.From(1), ScalarValue.From((short)1));
        Assert.NotEqual(ScalarValue.From(0), ScalarValue.Null(ScalarKind.Int32));
        Assert.NotEqual(ScalarValue.Null(ScalarKind.Int32), ScalarValue.Null(ScalarKind.Int64));
        Assert.NotEqual(ScalarValue.From(""), ScalarValue.Null(ScalarKind.String));
        Assert.NotEqual(ScalarValue.From(Array.Empty<byte>()), ScalarValue.Null(ScalarKind.Bytes));
        Assert.NotEqual(ScalarValue.From(float.NaN), ScalarValue.From(1f));
    }

    [Fact]
    public void A5_equal_values_have_equal_hash_codes()
    {
        (ScalarValue Left, ScalarValue Right)[] pairs =
        [
            (ScalarValue.From(1.0m), ScalarValue.From(1.00m)),
            (
                ScalarValue.From(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
                ScalarValue.From(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Local))
            ),
            (ScalarValue.From(float.NaN), ScalarValue.From(float.NaN)),
            (ScalarValue.From(double.NaN), ScalarValue.From(double.NaN)),
            (ScalarValue.From(0.0f), ScalarValue.From(-0.0f)),
            (ScalarValue.From(0.0), ScalarValue.From(-0.0)),
            (
                ScalarValue.From(new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero)),
                ScalarValue.From(new DateTimeOffset(2024, 1, 1, 14, 0, 0, TimeSpan.FromHours(2)))
            ),
            (ScalarValue.From(new byte[] { 1, 2, 3 }), ScalarValue.From(new byte[] { 1, 2, 3 })),
            (ScalarValue.From("abc"), ScalarValue.From(new string(['a', 'b', 'c']))),
            (ScalarValue.From(42), ScalarValue.From(42)),
            (ScalarValue.From(Guid.Empty), ScalarValue.From(Guid.Empty)),
            (ScalarValue.From(new TimeOnly(1, 2)), ScalarValue.From(new TimeOnly(1, 2))),
        ];
        foreach ((ScalarValue left, ScalarValue right) in pairs)
        {
            Assert.True(left.Equals(right));
            Assert.Equal(left.GetHashCode(), right.GetHashCode());
        }
    }

    // A6

    private static object NonNullValue(Type type) =>
        type switch
        {
            _ when type == typeof(bool) => true,
            _ when type == typeof(short) => (short)1,
            _ when type == typeof(int) => 1,
            _ when type == typeof(long) => 1L,
            _ when type == typeof(float) => 1f,
            _ when type == typeof(double) => 1d,
            _ when type == typeof(decimal) => 1m,
            _ when type == typeof(string) => "x",
            _ when type == typeof(byte[]) => new byte[] { 1 },
            _ when type == typeof(Guid) => Guid.Parse("00000000-0000-0000-0000-000000000001"),
            _ when type == typeof(DateOnly) => new DateOnly(2001, 1, 1),
            _ when type == typeof(TimeOnly) => new TimeOnly(1, 1),
            _ when type == typeof(DateTime) => new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            _ when type == typeof(DateTimeOffset) => new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero),
            _ when type == typeof(TimeSpan) => TimeSpan.FromTicks(1),
            _ when type.IsEnum => Enum.GetValues(type).GetValue(Enum.GetValues(type).Length - 1)!,
            _ => throw new InvalidOperationException(type.Name),
        };

    // A value that differs from the current one in the property's own terms; a byte array is changed in place.
    private static void Alter(PropertyInfo property, object entity)
    {
        object? current = property.GetValue(entity);
        Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (current is null)
        {
            property.SetValue(entity, NonNullValue(type));
            return;
        }
        switch (current)
        {
            case byte[] { Length: > 0 } bytes:
                bytes[0] ^= 1;
                return;
            case byte[]:
                property.SetValue(entity, new byte[] { 1 });
                return;
            case bool flag:
                property.SetValue(entity, !flag);
                return;
            case short value:
                property.SetValue(entity, (short)(value + 1));
                return;
            case int value:
                property.SetValue(entity, value + 1);
                return;
            case long value:
                property.SetValue(entity, value + 1);
                return;
            case float value:
                property.SetValue(entity, value + 1);
                return;
            case double value:
                property.SetValue(entity, value + 1);
                return;
            case decimal value:
                property.SetValue(entity, value + 1);
                return;
            case string text:
                property.SetValue(entity, text + "x");
                return;
            case Guid value:
                property.SetValue(entity, new Guid(value.ToByteArray().Select((b, i) => i == 0 ? (byte)(b ^ 1) : b).ToArray()));
                return;
            case DateOnly value:
                property.SetValue(entity, value.AddDays(1));
                return;
            case TimeOnly value:
                property.SetValue(entity, value.Add(TimeSpan.FromTicks(1)));
                return;
            case DateTime value:
                property.SetValue(entity, value.AddTicks(1));
                return;
            case DateTimeOffset value:
                property.SetValue(entity, value.AddTicks(1));
                return;
            case TimeSpan value:
                property.SetValue(entity, value + TimeSpan.FromTicks(1));
                return;
        }
        if (type.IsEnum)
        {
            Array members = Enum.GetValues(type);
            property.SetValue(entity, members.Cast<object>().First(member => !member.Equals(current)));
            return;
        }
        throw new InvalidOperationException(type.Name);
    }

    private static void AssertEachChangeIsReportedAlone<TEntity>(RuntimeEntityType<TEntity> type, Func<TEntity> make)
        where TEntity : class
    {
        Span<ulong> changed = stackalloc ulong[(type.Properties.Count + 63) / 64];
        for (int i = 0; i < type.Properties.Count; i++)
        {
            TEntity entity = make();
            ScalarValue[] snapshot = type.Snapshot(entity);
            type.Compare(entity, snapshot, changed);
            Assert.True(changed.IndexOfAnyExcept(0UL) < 0, $"{typeof(TEntity).Name}: an unchanged entity reports none");

            PropertyInfo property = typeof(TEntity).GetProperty(type.Properties[i].Name)!;
            Alter(property, entity);
            type.Compare(entity, snapshot, changed);
            for (int bit = 0; bit < type.Properties.Count; bit++)
            {
                bool set = (changed[bit >> 6] & (1UL << (bit & 63))) != 0;
                Assert.True(set == (bit == i), $"{typeof(TEntity).Name}.{property.Name}: bit {bit} is {set}");
            }

            bool nullable = Nullable.GetUnderlyingType(property.PropertyType) is not null || !property.PropertyType.IsValueType;
            if (nullable && property.Name.StartsWith('N') && property.GetValue(make()) is not null)
            {
                TEntity other = make();
                ScalarValue[] otherSnapshot = type.Snapshot(other);
                property.SetValue(other, null);
                type.Compare(other, otherSnapshot, changed);
                Assert.True(
                    (changed[i >> 6] & (1UL << (i & 63))) != 0,
                    $"{typeof(TEntity).Name}.{property.Name}: a value set to null is reported"
                );
                Assert.Equal(1, changed.ToArray().Sum(word => System.Numerics.BitOperations.PopCount(word)));
            }
        }
    }

    [Fact]
    public void A6_changing_any_one_mapped_property_is_reported_alone_a_byte_array_changed_in_place_included()
    {
        RuntimeModel model = ModelOf<KindsContext>();
        AssertEachChangeIsReportedAlone(TypeOf<Kinds>(model), Filled);
        AssertEachChangeIsReportedAlone(TypeOf<Kinds>(model), WithNulls);
        AssertEachChangeIsReportedAlone(TypeOf<Enums>(model), FilledEnums);
        AssertEachChangeIsReportedAlone(TypeOf<Enums>(model), () => new Enums { Shade = Shade.Red });

        Kinds kinds = Filled();
        RuntimeEntityType<Kinds> type = TypeOf<Kinds>(model);
        ScalarValue[] snapshot = type.Snapshot(kinds);
        kinds.Blob[1] = 99;
        kinds.NBlob![0] = 100;
        Span<ulong> changed = stackalloc ulong[type.ChangeWords];
        type.Compare(kinds, snapshot, changed);
        Assert.Equal(2, changed.ToArray().Sum(word => System.Numerics.BitOperations.PopCount(word)));
    }

    [Fact]
    public void A6_entities_of_64_65_and_130_properties_report_each_change_alone()
    {
        RuntimeModel model = ModelOf<WideContext>();
        AssertEachChangeIsReportedAlone(TypeOf<Wide64>(model), () => Fill(new Wide64()));
        AssertEachChangeIsReportedAlone(TypeOf<Wide65>(model), () => Fill(new Wide65()));
        AssertEachChangeIsReportedAlone(TypeOf<Wide130>(model), () => Fill(new Wide130()));
        Assert.Equal(1, TypeOf<Wide64>(model).ChangeWords);
        Assert.Equal(2, TypeOf<Wide65>(model).ChangeWords);
        Assert.Equal(3, TypeOf<Wide130>(model).ChangeWords);
    }

    private static T Fill<T>(T entity)
    {
        int next = 100;
        foreach (PropertyInfo property in typeof(T).GetProperties())
            property.SetValue(entity, next++);
        return entity;
    }

    // A7

    [Fact]
    public void A7_a_single_column_key_from_an_entity_equals_the_key_from_a_row_and_finds_the_entity()
    {
        RuntimeModel model = ModelOf<KeysContext>();
        RuntimeEntityType<StringKey> strings = TypeOf<StringKey>(model);
        StringKey one = new() { Id = "k-1", Name = "one" };
        RecordingReader reader = RecordingReader.Of(("Id", "k-1"), ("Name", "ignored"));
        ScalarValue fromRow = EntityMaterializer<StringKey>.For(strings, reader).ReadKey(reader);
        Assert.Equal(ScalarValue.From("k-1"), strings.GetKey(one));
        Assert.Equal(fromRow, strings.GetKey(one));
        Assert.Equal(fromRow.GetHashCode(), strings.GetKey(one).GetHashCode());
        Dictionary<ScalarValue, StringKey> byKey = new() { [strings.GetKey(one)] = one };
        Assert.Same(one, byKey[fromRow]);
        Assert.False(byKey.ContainsKey(ScalarValue.From("k-2")));

        RuntimeEntityType<GuidKey> guids = TypeOf<GuidKey>(model);
        Guid guid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        RecordingReader guidRow = RecordingReader.Of(("Id", guid));
        Assert.Equal(EntityMaterializer<GuidKey>.For(guids, guidRow).ReadKey(guidRow), guids.GetKey(new GuidKey { Id = guid }));

        RuntimeEntityType<LongKey> longs = TypeOf<LongKey>(model);
        RecordingReader longRow = RecordingReader.Of(("Id", 12L));
        Assert.Equal(EntityMaterializer<LongKey>.For(longs, longRow).ReadKey(longRow), longs.GetKey(new LongKey { Id = 12 }));
        Assert.Equal(ScalarValue.From(12L), longs.GetKey(new LongKey { Id = 12 }));
    }

    private static void AssertCompositeKey<TContext>()
        where TContext : DbContext
    {
        RuntimeEntityType<Pair> type = TypeOf<Pair>(ModelOf<TContext>());
        Assert.Equal(["Second", "First"], type.RequiredKey.Properties.Select(property => property.Name));
        Assert.True(type.HasCompositeKey);
        Pair pair = new()
        {
            First = 2,
            Second = "b",
            Third = 9,
        };
        CompositeKey fromEntity = type.GetCompositeKey(pair);
        Assert.Equal(2, fromEntity.Count);
        Assert.Equal(ScalarValue.From("b"), fromEntity[0]);
        Assert.Equal(ScalarValue.From(2), fromEntity[1]);

        RecordingReader reader = RecordingReader.Of(("First", 2), ("Second", "b"), ("Third", 777L));
        CompositeKey fromRow = EntityMaterializer<Pair>.For(type, reader).ReadCompositeKey(reader);
        Assert.Equal(fromEntity, fromRow);
        Assert.Equal(fromEntity.GetHashCode(), fromRow.GetHashCode());
        Dictionary<CompositeKey, Pair> byKey = new() { [fromEntity] = pair };
        Assert.Same(pair, byKey[fromRow]);

        Pair other = new() { First = 3, Second = "b" };
        Assert.NotEqual(fromEntity, type.GetCompositeKey(other));
        Pair swapped = new() { First = 2, Second = "c" };
        Assert.NotEqual(fromEntity, type.GetCompositeKey(swapped));
    }

    [Fact]
    public void A7_a_composite_key_follows_haskey_order_in_the_names_form()
    {
        AssertCompositeKey<KeysContext>();
    }

    [Fact]
    public void A7_a_composite_key_follows_haskey_order_in_the_lambda_form()
    {
        AssertCompositeKey<LambdaKeyContext>();
    }

    // Direct builds, for the tests that do not need a context's sets.

    private static RuntimeModel Build(Action<ModelBuilder> configure, NullabilityReader? nullability = null)
    {
        ModelBuilder builder = new();
        configure(builder);
        return builder.Build(typeof(KindsContext), PostgresStoreTypeMapping.Instance, nullability ?? NullabilityReaders.Create());
    }

    private static string[] FailureLines(Action<ModelBuilder> configure, NullabilityReader? nullability = null)
    {
        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => Build(configure, nullability));
        return [.. thrown.Message.Split('\n').Where(line => line.StartsWith("- ", StringComparison.Ordinal))];
    }

    // A8

    public sealed class Invoice
    {
        public int InvoiceId { get; set; }
        public string Number { get; set; } = "";
    }

    public sealed class Named
    {
        public int Id { get; set; }
    }

    public sealed class ConventionContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>();
        public DbSet<Widget> Widgets => Set<Widget>();
        public DbSet<Part> Parts => Set<Part>();
        public DbSet<Invoice> Invoices => Set<Invoice>();
        public DbSet<Oblivious> Obliviouses => Set<Oblivious>();
        public DbSet<Mapped> First => Set<Mapped>();
        public DbSet<Mapped> Second => Set<Mapped>();
        public DbSet<StringKey> StringKeys => Set<StringKey>();
        public DbSet<AnnotatedStringKey> AnnotatedStringKeys => Set<AnnotatedStringKey>();
        public DbSet<ShortKey> ShortKeys => Set<ShortKey>();
        public DbSet<LongKey> LongKeys => Set<LongKey>();
        public DbSet<GuidKey> GuidKeys => Set<GuidKey>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Named>();
    }

    [Fact]
    public void A8_tables_come_from_the_set_property_name_or_the_type_name_also_for_two_sets_of_one_type()
    {
        RuntimeModel model = ModelOf<ConventionContext>();

        Assert.Equal("Customers", TypeOf<Customer>(model).Table);
        Assert.Equal("Widgets", TypeOf<Widget>(model).Table);
        Assert.Equal("Invoices", TypeOf<Invoice>(model).Table);
        Assert.Equal("Mapped", TypeOf<Mapped>(model).Table);
        Assert.Equal("Named", TypeOf<Named>(model).Table);
        Assert.All(model.EntityTypes, entity => Assert.Null(entity.Schema));
        Assert.Equal(12, model.EntityTypes.Count);
    }

    [Fact]
    public void A8_columns_come_from_the_property_names()
    {
        RuntimeModel model = ModelOf<ConventionContext>();

        RuntimeEntityType<Widget> widget = TypeOf<Widget>(model);
        Assert.All(widget.Properties, property => Assert.Equal(property.Name, property.Column));
        Assert.Equal(
            ["Name", "Note", "Quantity", "widgetid"],
            widget.Properties.Select(p => p.Name).Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void A8_the_key_is_id_or_the_type_name_and_id_ignoring_case_and_id_wins()
    {
        RuntimeModel model = ModelOf<ConventionContext>();

        Assert.Equal(["Id"], TypeOf<Customer>(model).RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal(["widgetid"], TypeOf<Widget>(model).RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal(["InvoiceId"], TypeOf<Invoice>(model).RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal(["Id"], TypeOf<Part>(model).RequiredKey.Properties.Select(p => p.Name));
    }

    [Fact]
    public void A8_nullability_follows_nullable_t_nullable_annotations_and_oblivious_reference_types_are_nullable()
    {
        RuntimeModel model = ModelOf<ConventionContext>();

        RuntimeEntityType<Widget> widget = TypeOf<Widget>(model);
        Assert.False(Prop(widget, "widgetid").IsNullable);
        Assert.False(Prop(widget, "Name").IsNullable);
        Assert.True(Prop(widget, "Note").IsNullable);
        Assert.True(Prop(widget, "Quantity").IsNullable);

        RuntimeEntityType<Oblivious> oblivious = TypeOf<Oblivious>(model);
        Assert.False(Prop(oblivious, "Id").IsNullable);
        Assert.True(Prop(oblivious, "Name").IsNullable);
        Assert.True(Prop(oblivious, "Blob").IsNullable);
    }

    [Fact]
    public void A8_a_reference_type_key_column_is_not_nullable_whatever_its_annotation()
    {
        RuntimeModel model = ModelOf<ConventionContext>();

        Assert.False(Prop(TypeOf<StringKey>(model), "Id").IsNullable);
        Assert.False(Prop(TypeOf<AnnotatedStringKey>(model), "Id").IsNullable);
    }

    [Fact]
    public void A8_a_single_integer_or_guid_key_is_generated_on_add_and_nothing_else_is()
    {
        RuntimeModel model = ModelOf<ConventionContext>();

        Assert.Equal(ValueGeneration.OnAdd, Prop(TypeOf<Customer>(model), "Id").Generated);
        Assert.Equal(ValueGeneration.OnAdd, Prop(TypeOf<ShortKey>(model), "Id").Generated);
        Assert.Equal(ValueGeneration.OnAdd, Prop(TypeOf<LongKey>(model), "Id").Generated);
        Assert.Equal(ValueGeneration.OnAdd, Prop(TypeOf<GuidKey>(model), "Id").Generated);
        Assert.Equal(ValueGeneration.Never, Prop(TypeOf<StringKey>(model), "Id").Generated);
        Assert.Equal(ValueGeneration.Never, Prop(TypeOf<Customer>(model), "Name").Generated);
        Assert.Equal(ValueGeneration.Never, Prop(TypeOf<Widget>(model), "Quantity").Generated);
    }

    // A9

    public sealed class SettersContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Setters> Setters => Set<Setters>();
        public DbSet<OverGetter> OverGetters => Set<OverGetter>();
        public DbSet<OverBoth> OverSetters => Set<OverBoth>();
    }

    [Fact]
    public void A9_private_protected_internal_and_init_setters_are_mapped_and_computed_get_only_properties_are_not()
    {
        RuntimeEntityType<Setters> type = TypeOf<Setters>(ModelOf<SettersContext>());

        Assert.Equal(
            ["Id", "Init", "Inner", "Private", "Protected"],
            type.Properties.Select(p => p.Name).Order(StringComparer.Ordinal)
        );
        RecordingReader reader = RecordingReader.Of(("Id", 5), ("Private", "p"), ("Protected", "q"), ("Init", 6), ("Inner", "i"));
        Setters setters = EntityMaterializer<Setters>.For(type, reader).Materialize(reader);
        Assert.Equal(5, setters.Id);
        Assert.Equal("p", setters.Private);
        Assert.Equal("q", setters.Protected);
        Assert.Equal(6, setters.Init);
        Assert.Equal("i", setters.Inner);
        Assert.Equal(10, setters.Computed);
    }

    [Fact]
    public void A9_an_override_declaring_one_accessor_takes_the_other_from_the_base()
    {
        RuntimeModel model = ModelOf<SettersContext>();

        RuntimeEntityType<OverGetter> getter = TypeOf<OverGetter>(model);
        Assert.Equal(["Id", "Label"], getter.Properties.Select(p => p.Name).Order(StringComparer.Ordinal));
        RecordingReader reader = RecordingReader.Of(("Id", 1), ("Label", "from the row"));
        Assert.Equal("from the row", EntityMaterializer<OverGetter>.For(getter, reader).Materialize(reader).Label);

        RuntimeEntityType<OverBoth> setter = TypeOf<OverBoth>(model);
        Assert.Equal(["Id", "Label"], setter.Properties.Select(p => p.Name).Order(StringComparer.Ordinal));
        RecordingReader row = RecordingReader.Of(("Id", 1), ("Label", "set only"));
        Assert.Equal("set only", EntityMaterializer<OverBoth>.For(setter, row).Materialize(row).Label);
    }

    [Fact]
    public void A9_a_base_class_property_with_a_private_set_is_mapped_by_annotation_and_fluently()
    {
        RuntimeEntityType<Gadget> type = TypeOf<Gadget>(ModelOf<KindsContext>());

        Assert.Equal("secret_col", Prop(type, "Secret").Column);
        Assert.Equal("tag_col", Prop(type, "Tag").Column);
        Assert.Equal("Id", Prop(type, "Id").Column);
    }

    public sealed class GetOnlyBad
    {
        public int Id { get; set; }
        public string Name { get; } = "";
        public List<int> Items { get; } = [];
        public string Shown => Name;
    }

    [Fact]
    public void A9_a_get_only_auto_property_fails_the_build_naming_the_entity_the_property_and_private_set()
    {
        string[] lines = FailureLines(b => b.Entity<GetOnlyBad>());

        string name = Assert.Single(lines, line => line.Contains("GetOnlyBad.Name", StringComparison.Ordinal));
        Assert.Contains("private set;", name, StringComparison.Ordinal);
        Assert.Contains("[NotMapped]", name, StringComparison.Ordinal);
        Assert.DoesNotContain(lines, line => line.Contains("Shown", StringComparison.Ordinal));
    }

    [Fact]
    public void A9_a_get_only_auto_property_of_an_unsupported_type_reports_only_the_unsupported_type()
    {
        string[] lines = FailureLines(b => b.Entity<GetOnlyBad>());

        string items = Assert.Single(lines, line => line.Contains("GetOnlyBad.Items", StringComparison.Ordinal));
        Assert.Contains("[NotMapped]", items, StringComparison.Ordinal);
        Assert.DoesNotContain("private set;", items, StringComparison.Ordinal);
    }

    // A10

    [Table("orders", Schema = "sales")]
    public sealed class Annotated
    {
        public int Id { get; set; }

        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public int Code { get; set; }

        [Column("order_no", TypeName = "varchar(30)", Order = 3)]
        public string Number { get; set; } = "";

        [Required]
        public string? Mandatory { get; set; }

        [MaxLength(20)]
        public string Short { get; set; } = "";

        [MaxLength(8)]
        public byte[] Raw { get; set; } = [];

        [NotMapped]
        public int Ignored { get; set; }

        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Auto { get; set; }

        [DatabaseGenerated(DatabaseGeneratedOption.Computed)]
        public int Calc { get; set; }

        [MaxLength(12)]
        public Shade Mood { get; set; }

        public string? Optional { get; set; }
    }

    [Table("annotated_table")]
    public sealed class Overridden
    {
        [Key]
        public int Code { get; set; }

        public int Alt { get; set; }

        [Column("annotated_col", TypeName = "text")]
        public string Name { get; set; } = "";

        [Required]
        public string? Needed { get; set; }

        [MaxLength(10)]
        public string Limited { get; set; } = "";

        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Auto { get; set; }
    }

    [Fact]
    public void A10_each_annotation_maps_as_the_conventions_table_says()
    {
        RuntimeModel model = Build(b => b.Entity<Annotated>().Property(a => a.Mood).HasConversion<string>());

        RuntimeEntityType<Annotated> type = TypeOf<Annotated>(model);
        Assert.Equal("orders", type.Table);
        Assert.Equal("sales", type.Schema);
        Assert.Equal(["Code"], type.RequiredKey.Properties.Select(p => p.Name));
        Assert.DoesNotContain(type.Properties, p => p.Name == "Ignored");
        Assert.Equal("order_no", Prop(type, "Number").Column);
        Assert.Equal("varchar(30)", Prop(type, "Number").StoreType);
        Assert.False(Prop(type, "Mandatory").IsNullable);
        Assert.True(Prop(type, "Optional").IsNullable);
        Assert.Equal(20, Prop(type, "Short").MaxLength);
        Assert.Equal("character varying(20)", Prop(type, "Short").StoreType);
        Assert.Equal(8, Prop(type, "Raw").MaxLength);
        Assert.Equal("bytea", Prop(type, "Raw").StoreType);
        Assert.Equal(12, Prop(type, "Mood").MaxLength);
        Assert.Equal("character varying(12)", Prop(type, "Mood").StoreType);
        Assert.Equal(ValueGeneration.Never, Prop(type, "Code").Generated);
        Assert.Equal(ValueGeneration.OnAdd, Prop(type, "Auto").Generated);
        Assert.Equal(ValueGeneration.OnAddOrUpdate, Prop(type, "Calc").Generated);
        Assert.Equal(ValueGeneration.Never, Prop(type, "Optional").Generated);
    }

    [Fact]
    public void A10_the_key_annotation_beats_the_id_convention_and_two_key_annotations_without_haskey_fail()
    {
        RuntimeEntityType<Annotated> type = TypeOf<Annotated>(
            Build(b => b.Entity<Annotated>().Property(a => a.Mood).HasConversion<string>())
        );
        Assert.DoesNotContain(type.RequiredKey.Properties, p => p.Name == "Id");

        string[] lines = FailureLines(b => b.Entity<TwoKeys>());
        Assert.Contains(lines, line => line.Contains("TwoKeys", StringComparison.Ordinal));
    }

    public sealed class TwoKeys
    {
        [Key]
        public int A { get; set; }

        [Key]
        public int B { get; set; }
    }

    [Fact]
    public void A10_fluent_configuration_beats_annotation_facet_by_facet()
    {
        RuntimeModel model = Build(b =>
            b.Entity<Overridden>(entity =>
            {
                entity.ToTable("fluent_table", "fluent_schema");
                entity.HasKey(nameof(Overridden.Alt));
                entity.Property(o => o.Name).HasColumnName("fluent_col").HasColumnType("varchar(5)");
                entity.Property(o => o.Needed).IsRequired(false);
                entity.Property(o => o.Limited).HasMaxLength(30);
                entity.Property(o => o.Auto).ValueGeneratedNever();
            })
        );

        RuntimeEntityType<Overridden> type = TypeOf<Overridden>(model);
        Assert.Equal("fluent_table", type.Table);
        Assert.Equal("fluent_schema", type.Schema);
        Assert.Equal(["Alt"], type.RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal("fluent_col", Prop(type, "Name").Column);
        Assert.Equal("varchar(5)", Prop(type, "Name").StoreType);
        Assert.True(Prop(type, "Needed").IsNullable);
        Assert.Equal(30, Prop(type, "Limited").MaxLength);
        Assert.Equal("character varying(30)", Prop(type, "Limited").StoreType);
        Assert.Equal(ValueGeneration.Never, Prop(type, "Auto").Generated);

        RuntimeEntityType<Overridden> annotated = TypeOf<Overridden>(Build(b => b.Entity<Overridden>()));
        Assert.Equal("annotated_table", annotated.Table);
        Assert.Null(annotated.Schema);
        Assert.Equal("annotated_col", Prop(annotated, "Name").Column);
        Assert.Equal("text", Prop(annotated, "Name").StoreType);
        Assert.Equal(10, Prop(annotated, "Limited").MaxLength);
        Assert.Equal(ValueGeneration.OnAdd, Prop(annotated, "Auto").Generated);
    }

    // A11

    public sealed class Generated
    {
        public int Id { get; set; }
        public int A { get; set; }
        public int B { get; set; }
        public int C { get; set; }
    }

    private static void ConfigureOrder(EntityTypeBuilder<Order> order)
    {
        order.ToTable("orders", "sales");
        order.HasKey(nameof(Order.CustomerId), nameof(Order.Number));
        order.Property(o => o.Status).HasConversion<string>().HasMaxLength(16);
        order.Property(o => o.Review).IsRequired(false);
        order.Property(o => o.Note).HasColumnName("note").HasColumnType("varchar(200)");
        order.Property(o => o.CreatedAt).HasDefaultValueSql("now()");
        order.HasIndex(o => o.Placed).IsUnique();
    }

    [Fact]
    public void A11_the_fluent_calls_of_the_design_sample_are_recorded()
    {
        RuntimeEntityType<Order> type = TypeOf<Order>(Build(b => b.Entity<Order>(ConfigureOrder)));

        Assert.Equal("orders", type.Table);
        Assert.Equal("sales", type.Schema);
        Assert.Equal(["CustomerId", "Number"], type.RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal("PK_orders", type.RequiredKey.Name);
        RuntimeProperty status = Prop(type, "Status");
        Assert.True(status.EnumAsString);
        Assert.Equal(ScalarKind.String, status.Kind);
        Assert.Equal(16, status.MaxLength);
        Assert.Equal("character varying(16)", status.StoreType);
        Assert.True(Prop(type, "Review").IsNullable);
        Assert.Equal("note", Prop(type, "Note").Column);
        Assert.Equal("varchar(200)", Prop(type, "Note").StoreType);
        Assert.Equal("now()", Prop(type, "CreatedAt").DefaultValueSql);
        RuntimeIndex index = Assert.Single(type.Indexes);
        Assert.True(index.IsUnique);
        Assert.Equal(["Placed"], index.Properties.Select(p => p.Name));
        Assert.Equal("IX_orders_Placed", index.Name);
    }

    [Fact]
    public void A11_key_and_index_names_and_the_value_generated_calls_are_recorded()
    {
        RuntimeModel model = Build(b =>
        {
            b.Entity<Order>(order =>
            {
                order.ToTable("orders");
                order.Property(o => o.Review);
                order.HasKey(o => o.Number).HasName("PK_custom");
                order.Property(o => o.Note).HasColumnName("note");
                order.HasIndex(nameof(Order.Note), nameof(Order.Placed));
                order.HasIndex(o => o.CreatedAt).IsUnique().HasDatabaseName("ix_created");
            });
            b.Entity<Generated>(entity =>
            {
                entity.Property(g => g.Id).ValueGeneratedNever();
                entity.Property(g => g.A).ValueGeneratedOnAdd();
                entity.Property(g => g.B).ValueGeneratedOnAddOrUpdate();
            });
        });

        RuntimeEntityType<Order> type = TypeOf<Order>(model);
        Assert.Equal("PK_custom", type.RequiredKey.Name);
        Assert.Equal(["Number"], type.RequiredKey.Properties.Select(p => p.Name));
        RuntimeIndex composite = Assert.Single(type.Indexes, index => index.Properties.Count == 2);
        Assert.Equal("IX_orders_note_Placed", composite.Name);
        Assert.False(composite.IsUnique);
        RuntimeIndex named = Assert.Single(type.Indexes, index => index.Properties.Count == 1);
        Assert.Equal("ix_created", named.Name);
        Assert.True(named.IsUnique);

        RuntimeEntityType<Generated> generated = TypeOf<Generated>(model);
        Assert.Equal(ValueGeneration.Never, Prop(generated, "Id").Generated);
        Assert.Equal(ValueGeneration.OnAdd, Prop(generated, "A").Generated);
        Assert.Equal(ValueGeneration.OnAddOrUpdate, Prop(generated, "B").Generated);
        Assert.Equal(ValueGeneration.Never, Prop(generated, "C").Generated);
    }

    [Fact]
    public void A11_repeating_a_call_for_the_same_target_changes_that_facet_only_and_a_second_haskey_replaces_the_key()
    {
        RuntimeEntityType<Order> type = TypeOf<Order>(
            Build(b =>
            {
                b.Entity<Order>(order =>
                {
                    order.ToTable("first");
                    order.Property(o => o.Review);
                    order.HasKey(nameof(Order.Number));
                    order.Property(o => o.Note).HasColumnName("n1");
                    order.HasIndex(o => o.Placed).IsUnique();
                });
                b.Entity<Order>(order => order.Property(o => o.Note).HasMaxLength(50));
                b.Entity<Order>(order =>
                {
                    order.Property(o => o.Note).HasColumnName("n2");
                    order.HasIndex(o => o.Placed).HasDatabaseName("ix_placed");
                    order.HasKey(nameof(Order.CustomerId), nameof(Order.Number));
                });
            })
        );

        Assert.Equal("first", type.Table);
        Assert.Equal(["CustomerId", "Number"], type.RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal("n2", Prop(type, "Note").Column);
        Assert.Equal(50, Prop(type, "Note").MaxLength);
        Assert.Equal("character varying(50)", Prop(type, "Note").StoreType);
        RuntimeIndex index = Assert.Single(type.Indexes);
        Assert.True(index.IsUnique);
        Assert.Equal("ix_placed", index.Name);
    }

    // A12

    [Fact]
    public void A12_every_kind_has_the_postgresql_default_store_type()
    {
        RuntimeModel model = ModelOf<KindsContext>();

        (string Property, string StoreType)[] kinds =
        [
            ("Id", "integer"),
            ("Flag", "boolean"),
            ("Small", "smallint"),
            ("Int", "integer"),
            ("Big", "bigint"),
            ("Single", "real"),
            ("Double", "double precision"),
            ("Money", "numeric"),
            ("Text", "text"),
            ("Blob", "bytea"),
            ("Uid", "uuid"),
            ("Day", "date"),
            ("Clock", "time without time zone"),
            ("Stamp", "timestamp with time zone"),
            ("Offset", "timestamp with time zone"),
            ("Span", "interval"),
            ("NFlag", "boolean"),
            ("NSmall", "smallint"),
            ("NInt", "integer"),
            ("NBig", "bigint"),
            ("NSingle", "real"),
            ("NDouble", "double precision"),
            ("NMoney", "numeric"),
            ("NText", "text"),
            ("NBlob", "bytea"),
            ("NUid", "uuid"),
            ("NDay", "date"),
            ("NClock", "time without time zone"),
            ("NStamp", "timestamp with time zone"),
            ("NOffset", "timestamp with time zone"),
            ("NSpan", "interval"),
        ];
        RuntimeEntityType<Kinds> kindsType = TypeOf<Kinds>(model);
        foreach ((string property, string storeType) in kinds)
            Assert.Equal(storeType, Prop(kindsType, property).StoreType);

        (string Property, string StoreType)[] enums =
        [
            ("EByte", "smallint"),
            ("ESByte", "smallint"),
            ("EShort", "smallint"),
            ("EUShort", "integer"),
            ("EInt", "integer"),
            ("EUInt", "bigint"),
            ("ELong", "bigint"),
            ("NByte", "smallint"),
            ("NSByte", "smallint"),
            ("NShort", "smallint"),
            ("NUShort", "integer"),
            ("NInt", "integer"),
            ("NUInt", "bigint"),
            ("NLong", "bigint"),
            ("Shade", "text"),
            ("NShade", "text"),
        ];
        RuntimeEntityType<Enums> enumsType = TypeOf<Enums>(model);
        foreach ((string property, string storeType) in enums)
            Assert.Equal(storeType, Prop(enumsType, property).StoreType);
    }

    [Fact]
    public void A12_a_length_gives_character_varying_and_a_configured_type_is_kept_verbatim()
    {
        RuntimeModel model = Build(b =>
        {
            b.Entity<Kinds>(kinds =>
            {
                kinds.Property(k => k.Text).HasMaxLength(40);
                kinds.Property(k => k.NText).HasMaxLength(7);
                kinds.Property(k => k.Blob).HasColumnType("bytea(8)");
                kinds.Property(k => k.Money).HasColumnType("numeric(18,2)");
                kinds.Property(k => k.NInt).HasColumnType("My Weird  Type");
            });
            b.Entity<Enums>(enums =>
            {
                enums.Property(e => e.NByte);
                enums.Property(e => e.NSByte);
                enums.Property(e => e.NShort);
                enums.Property(e => e.NUShort);
                enums.Property(e => e.NInt);
                enums.Property(e => e.NUInt);
                enums.Property(e => e.NLong);
                enums.Property(e => e.Shade).HasConversion<string>().HasMaxLength(12);
                enums.Property(e => e.NShade).HasConversion<string>();
                enums.Property(e => e.EInt).HasColumnType("int4");
            });
        });

        RuntimeEntityType<Kinds> kindsType = TypeOf<Kinds>(model);
        Assert.Equal("character varying(40)", Prop(kindsType, "Text").StoreType);
        Assert.Equal("character varying(7)", Prop(kindsType, "NText").StoreType);
        Assert.Equal("bytea(8)", Prop(kindsType, "Blob").StoreType);
        Assert.Equal("numeric(18,2)", Prop(kindsType, "Money").StoreType);
        Assert.Equal("My Weird  Type", Prop(kindsType, "NInt").StoreType);
        Assert.Equal("uuid", Prop(kindsType, "Uid").StoreType);
        RuntimeEntityType<Enums> enumsType = TypeOf<Enums>(model);
        Assert.Equal("character varying(12)", Prop(enumsType, "Shade").StoreType);
        Assert.Equal("text", Prop(enumsType, "NShade").StoreType);
        Assert.Equal("int4", Prop(enumsType, "EInt").StoreType);
        Assert.Equal("integer", Prop(enumsType, "NInt").StoreType);
    }

    // A14

    [Fact]
    public void A14_a_builder_lambda_that_is_not_a_member_access_on_its_parameter_throws_naming_the_expression()
    {
        EntityTypeBuilder<Customer> customer = new ModelBuilder().Entity<Customer>();

        ArgumentException plus = Assert.Throws<ArgumentException>(() => customer.Property(c => c.Id + 1));
        Assert.Contains("c.Id + 1", plus.Message, StringComparison.Ordinal);
        ArgumentException chain = Assert.Throws<ArgumentException>(() => customer.Property(c => c.Name.Length));
        Assert.Contains("c.Name.Length", chain.Message, StringComparison.Ordinal);
        ArgumentException call = Assert.Throws<ArgumentException>(() => customer.Property(c => c.Name.ToUpper()));
        Assert.Contains("c.Name.ToUpper()", call.Message, StringComparison.Ordinal);
        ArgumentException constant = Assert.Throws<ArgumentException>(() => customer.Property(c => "x"));
        Assert.Contains("\"x\"", constant.Message, StringComparison.Ordinal);
        ArgumentException key = Assert.Throws<ArgumentException>(() => customer.HasKey(c => c.Id + 1));
        Assert.Contains("c.Id + 1", key.Message, StringComparison.Ordinal);
        ArgumentException index = Assert.Throws<ArgumentException>(() => customer.HasIndex(c => c.Name.Length));
        Assert.Contains("c.Name.Length", index.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A14_an_anonymous_type_holding_anything_but_member_accesses_throws_naming_the_expression()
    {
        EntityTypeBuilder<Pair> pair = new ModelBuilder().Entity<Pair>();

        ArgumentException key = Assert.Throws<ArgumentException>(() =>
            pair.HasKey(p => new { p.First, Length = p.Second.Length })
        );
        Assert.Contains("p.Second.Length", key.Message, StringComparison.Ordinal);
        ArgumentException index = Assert.Throws<ArgumentException>(() => pair.HasIndex(p => new { p.First, Sum = p.Third + 1 }));
        Assert.Contains("p.Third + 1", index.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A14_haskey_over_a_value_type_member_and_both_forms_over_the_same_members_give_the_same_key()
    {
        RuntimeEntityType<Customer> byLambda = TypeOf<Customer>(Build(b => b.Entity<Customer>().HasKey(c => c.Id)));
        RuntimeEntityType<Customer> byName = TypeOf<Customer>(Build(b => b.Entity<Customer>().HasKey("Id")));
        Assert.Equal(["Id"], byLambda.RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal(byLambda.RequiredKey.Properties.Select(p => p.Name), byName.RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal(byLambda.RequiredKey.Name, byName.RequiredKey.Name);

        RuntimeEntityType<Pair> anonymous = TypeOf<Pair>(Build(b => b.Entity<Pair>().HasKey(p => new { p.Second, p.First })));
        RuntimeEntityType<Pair> names = TypeOf<Pair>(Build(b => b.Entity<Pair>().HasKey("Second", "First")));
        Assert.Equal(["Second", "First"], anonymous.RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal(anonymous.RequiredKey.Properties.Select(p => p.Name), names.RequiredKey.Properties.Select(p => p.Name));
        Assert.Equal(anonymous.RequiredKey.Name, names.RequiredKey.Name);
    }

    [Fact]
    public void A14_a_names_form_call_naming_no_mapped_property_fails_the_build()
    {
        string[] key = FailureLines(b => b.Entity<Customer>().HasKey("Ghost"));
        Assert.Contains(
            key,
            line => line.Contains("Customer", StringComparison.Ordinal) && line.Contains("Ghost", StringComparison.Ordinal)
        );
        string[] index = FailureLines(b => b.Entity<Customer>().HasIndex("Phantom"));
        Assert.Contains(
            index,
            line => line.Contains("Customer", StringComparison.Ordinal) && line.Contains("Phantom", StringComparison.Ordinal)
        );
        string[] hidden = FailureLines(b => b.Entity<Setters>().HasIndex(nameof(Setters.Computed)));
        Assert.Contains(hidden, line => line.Contains("Computed", StringComparison.Ordinal));
    }

    // A26

    [Fact]
    public void A26_the_debug_string_lists_every_entity_property_key_and_index_with_its_facets_and_is_stable()
    {
        RuntimeModel Make() =>
            Build(b =>
            {
                b.Entity<Order>(ConfigureOrder);
                b.Entity<Customer>();
            });

        string first = Make().ToDebugString();
        string second = Make().ToDebugString();

        Assert.Equal(first, second);
        string[] lines = first.TrimEnd('\n').Split('\n');
        // Two entity types (2 lines), 7 + 2 properties, 2 keys, 1 index.
        Assert.Equal(2 + 9 + 2 + 1, lines.Length);
        Assert.Contains(lines, line => line.Contains(typeof(Customer).FullName!, StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains(typeof(Order).FullName!, StringComparison.Ordinal));
        string note = Assert.Single(
            lines,
            line => line.Contains("Note", StringComparison.Ordinal) && line.Contains("note", StringComparison.Ordinal)
        );
        Assert.Contains("varchar(200)", note, StringComparison.Ordinal);
        string created = Assert.Single(lines, line => line.Contains("CreatedAt", StringComparison.Ordinal));
        Assert.Contains("now()", created, StringComparison.Ordinal);
        Assert.Contains("timestamp with time zone", created, StringComparison.Ordinal);
        string status = Assert.Single(lines, line => line.Contains("Status", StringComparison.Ordinal));
        Assert.Contains("16", status, StringComparison.Ordinal);
        Assert.Contains("character varying(16)", status, StringComparison.Ordinal);
        string key = Assert.Single(lines, line => line.Contains("PK_orders", StringComparison.Ordinal));
        Assert.Contains("CustomerId", key, StringComparison.Ordinal);
        Assert.Contains("Number", key, StringComparison.Ordinal);
        string index = Assert.Single(lines, line => line.Contains("IX_orders_Placed", StringComparison.Ordinal));
        Assert.Contains("unique", index, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            lines,
            line => line.Contains("PK_Customer", StringComparison.Ordinal) && line.Contains("Id", StringComparison.Ordinal)
        );
        foreach (string property in new[] { "CustomerId", "Number", "Status", "Review", "Note", "CreatedAt", "Placed" })
            Assert.Contains(lines, line => line.Contains(property, StringComparison.Ordinal));
        Assert.Contains(
            "sales",
            lines.First(line => line.Contains("orders", StringComparison.Ordinal)),
            StringComparison.Ordinal
        );
    }

    // A13

    public class BaseEntity
    {
        public int Id { get; set; }
    }

    public sealed class DerivedEntity : BaseEntity
    {
        public string Name { get; set; } = "";
    }

    public class UnmappedBase
    {
        public int Id { get; set; }
    }

    public sealed class UnmappedChild : UnmappedBase
    {
        public string Name { get; set; } = "";
    }

    public sealed class NoCtor
    {
        public NoCtor(int id) => Id = id;

        public int Id { get; set; }
    }

    public abstract class AbstractEntity
    {
        public int Id { get; set; }
    }

    public sealed class Unsupported
    {
        public int Id { get; set; }
        public Uri Link { get; set; } = null!;
        public ULongEnum Huge { get; set; }
    }

    public sealed class UnnamedNullableEnum
    {
        public int Id { get; set; }
        public Shade? Mood { get; set; }
    }

    public sealed class NoKeyEntity
    {
        public string Name { get; set; } = "";
    }

    public sealed class NullableIdKey
    {
        public int? Id { get; set; }
    }

    public sealed class AnnotatedNullableKey
    {
        [Key]
        public int? Code { get; set; }
    }

    public sealed class FluentNullableKey
    {
        public int Id { get; set; }
        public int? Code { get; set; }
    }

    public sealed class HiddenMembers
    {
        public int Id { get; set; }

        [NotMapped]
        public int Hidden { get; set; }

        public int Computed => Id;
    }

    public sealed class MissingNames
    {
        public int Id { get; set; }
    }

    public sealed class MissingKey
    {
        public string Name { get; set; } = "";
    }

    public sealed class RequiredOnValue
    {
        public int Id { get; set; }
        public int Count { get; set; }
    }

    public sealed class AnnotatedMaxOnInt
    {
        public int Id { get; set; }

        [MaxLength(5)]
        public int Number { get; set; }
    }

    public sealed class FluentMaxOnInt
    {
        public int Id { get; set; }
        public int Amount { get; set; }
    }

    public sealed class Concurrent
    {
        public int Id { get; set; }

        [ConcurrencyCheck]
        public string Token { get; set; } = "";

        [Timestamp]
        public byte[] Version { get; set; } = [];
    }

    public sealed class BadConversions
    {
        public int Id { get; set; }
        public int Count { get; set; }
        public Bits Flags { get; set; }
        public Shade Mood { get; set; }
    }

    public sealed class SameColumn
    {
        public int Id { get; set; }

        [Column("dup")]
        public int A { get; set; }

        [Column("dup")]
        public int B { get; set; }
    }

    [Table("shared")]
    public sealed class TableA
    {
        public int Id { get; set; }
    }

    [Table("shared")]
    public sealed class TableB
    {
        public int Id { get; set; }
    }

    public sealed class NullSetEntity
    {
        public int Id { get; set; }
    }

    public sealed class SinkContext(DbContextOptions options) : DbContext(options)
    {
        public static int ModelRuns;

        public DbSet<NullSetEntity> Missing { get; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Interlocked.Increment(ref ModelRuns);
            Thread.Sleep(300);
            modelBuilder.Entity<NoCtor>();
            modelBuilder.Entity<AbstractEntity>();
            modelBuilder.Entity<GetOnlyBad>();
            modelBuilder.Entity<Unsupported>();
            modelBuilder.Entity<UnnamedNullableEnum>();
            modelBuilder.Entity<NoKeyEntity>();
            modelBuilder.Entity<TwoKeys>();
            modelBuilder.Entity<NullableIdKey>();
            modelBuilder.Entity<AnnotatedNullableKey>();
            modelBuilder.Entity<FluentNullableKey>().HasKey(nameof(FluentNullableKey.Code));
            modelBuilder.Entity<HiddenMembers>(entity =>
            {
                entity.Property(h => h.Hidden);
                entity.Property(h => h.Computed);
            });
            modelBuilder.Entity<MissingNames>().HasIndex("Nope");
            modelBuilder.Entity<MissingKey>().HasKey("Ghost");
            modelBuilder.Entity<RequiredOnValue>(entity =>
            {
                entity.Property(r => r.Count).IsRequired(false);
                entity.Property(r => r.Id).IsRequired(false);
            });
            modelBuilder.Entity<AnnotatedMaxOnInt>();
            modelBuilder.Entity<FluentMaxOnInt>().Property(f => f.Amount).HasMaxLength(4);
            modelBuilder.Entity<Concurrent>();
            modelBuilder.Entity<BaseEntity>();
            modelBuilder.Entity<DerivedEntity>();
            modelBuilder.Entity<BadConversions>(entity =>
            {
                entity.Property(b => b.Count).HasConversion<string>();
                entity.Property(b => b.Flags).HasConversion<string>();
                entity.Property(b => b.Mood).HasConversion<int>();
            });
            modelBuilder.Entity<SameColumn>();
            modelBuilder.Entity<TableA>();
            modelBuilder.Entity<TableB>();
        }
    }

    // (entity, property or null, tokens the line must also carry)
    private static readonly (string Entity, string? Property, string[] Tokens)[] SinkFailures =
    [
        ("NoCtor", null, []),
        ("AbstractEntity", null, []),
        ("GetOnlyBad", "Name", ["private set;"]),
        ("Unsupported", "Link", ["[NotMapped]"]),
        ("Unsupported", "Huge", ["[NotMapped]"]),
        ("UnnamedNullableEnum", "Mood", ["Property("]),
        ("NoKeyEntity", null, []),
        ("TwoKeys", null, []),
        ("NullableIdKey", "Id", []),
        ("AnnotatedNullableKey", "Code", []),
        ("FluentNullableKey", "Code", []),
        ("HiddenMembers", "Hidden", []),
        ("HiddenMembers", "Computed", []),
        ("MissingNames", "Nope", []),
        ("MissingKey", "Ghost", []),
        ("RequiredOnValue", "Count", []),
        ("RequiredOnValue", "Id", []),
        ("AnnotatedMaxOnInt", "Number", []),
        ("FluentMaxOnInt", "Amount", []),
        ("Concurrent", "Version", []),
        ("DerivedEntity", null, []),
        ("BadConversions", "Count", []),
        ("BadConversions", "Flags", []),
        ("BadConversions", "Mood", []),
        ("SameColumn", null, []),
        ("shared", null, []),
        ("SinkContext", "Missing", []),
    ];

    private static bool Matches(string line, string entity, string? property, string[] tokens) =>
        line.Contains("SinkContext", StringComparison.Ordinal)
        && line.Contains(entity, StringComparison.Ordinal)
        && (property is null || line.Contains(property, StringComparison.Ordinal))
        && tokens.All(token => line.Contains(token, StringComparison.Ordinal));

    [Fact]
    public void A13_one_exception_lists_every_failure_of_the_build_with_the_context_entity_property_and_fix()
    {
        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => ModelOf<SinkContext>());
        string[] lines = [.. thrown.Message.Split('\n').Where(line => line.StartsWith("- ", StringComparison.Ordinal))];

        foreach ((string entity, string? property, string[] tokens) in SinkFailures)
        {
            Assert.True(
                lines.Any(line => Matches(line, entity, property, tokens)),
                $"no failure line for {entity}.{property}:\n{thrown.Message}"
            );
        }
        Assert.True(lines.Length >= SinkFailures.Length - 1, $"{lines.Length} lines");
        Assert.DoesNotContain(lines, line => line.Contains("UnmappedChild", StringComparison.Ordinal));
        Assert.All(lines, line => Assert.Contains("SinkContext", line, StringComparison.Ordinal));
    }

    public sealed class WaitedContext(DbContextOptions options) : DbContext(options)
    {
        public static int ModelRuns;

        public DbSet<NoKeyEntity> Entities => Set<NoKeyEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Interlocked.Increment(ref ModelRuns);
            Thread.Sleep(400);
        }
    }

    [Fact]
    public void A13_waiting_callers_receive_the_failure_and_the_next_use_builds_again_and_throws_the_same()
    {
        using Barrier start = new(4);
        Task<InvalidOperationException>[] callers =
        [
            .. Enumerable
                .Range(0, 4)
                .Select(_ =>
                    OwnThread(() =>
                    {
                        WaitedContext context = Create<WaitedContext>();
                        start.SignalAndWait();
                        return Assert.Throws<InvalidOperationException>(() => context.GetModel());
                    })
                ),
        ];
        Assert.True(Task.WaitAll([.. callers], TimeSpan.FromSeconds(60)));
        string message = callers[0].Result.Message;
        Assert.All(callers, caller => Assert.Equal(message, caller.Result.Message));
        Assert.Contains("NoKeyEntity", message, StringComparison.Ordinal);
        int runs = WaitedContext.ModelRuns;

        InvalidOperationException again = Assert.Throws<InvalidOperationException>(() => ModelOf<WaitedContext>());

        Assert.Equal(message, again.Message);
        Assert.Equal(runs + 1, WaitedContext.ModelRuns);
    }

    [Fact]
    public void A13_without_nullability_information_the_build_fails_naming_the_switch_and_the_workaround()
    {
        string[] lines = FailureLines(b => b.Entity<Customer>(), nullability: _ => null);

        Assert.NotEmpty(lines);
        Assert.Contains(lines, line => line.Contains("NullabilityInfoContextSupport", StringComparison.Ordinal));
        Assert.Contains(
            lines,
            line => line.Contains("[Required]", StringComparison.Ordinal) || line.Contains("IsRequired", StringComparison.Ordinal)
        );
    }

    public sealed class ThrowingModelContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<NoKeyEntity> Entities => Set<NoKeyEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => throw new FormatException("model boom");
    }

    public sealed class ThrowingGetterContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<NoKeyEntity> Entities => throw new ArithmeticException("getter boom");
    }

    public sealed class ThrowingBuilderContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<NoKeyEntity> Entities => Set<NoKeyEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Customer>().Property(c => c.Id + 1);
    }

    [Fact]
    public void A13_an_exception_of_on_model_creating_a_set_getter_or_a_builder_propagates_as_itself_and_uncollected()
    {
        Assert.Equal("model boom", Assert.Throws<FormatException>(() => ModelOf<ThrowingModelContext>()).Message);
        Assert.Equal("getter boom", Assert.Throws<ArithmeticException>(() => ModelOf<ThrowingGetterContext>()).Message);
        Assert.Throws<ArgumentException>(() => ModelOf<ThrowingBuilderContext>());
        Assert.Throws<FormatException>(() => ModelOf<ThrowingModelContext>());
    }

    public class OtherContext(DbContextOptions options) : DbContext(options);

    public class SlowBase(DbContextOptions options) : DbContext(options);

    public sealed class SlowContext(DbContextOptions options) : SlowBase(options)
    {
        public static readonly ManualResetEventSlim Started = new();
        public static readonly ManualResetEventSlim Release = new();

        public DbSet<Customer> Customers => Set<Customer>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Started.Set();
            Release.Wait(TimeSpan.FromSeconds(30));
        }
    }

    [Fact]
    public void A13_the_three_context_checks_are_thrown_alone_and_never_reach_a_context_waiting_on_a_valid_build()
    {
        Task<RuntimeModel> builder = OwnThread(() => ModelOf<SlowContext>());
        Assert.True(SlowContext.Started.Wait(TimeSpan.FromSeconds(10)));
        Task<RuntimeModel> waiter = OwnThread(() => ModelOf<SlowContext>());
        Thread.Sleep(300);

        SlowContext noProvider = new(new DbContextOptionsBuilder<SlowContext>().Options);
        SlowContext unrelated = new(new DbContextOptionsBuilder<OtherContext>().UsePostgres(Connection).Options);
        SlowContext secondContext = new(new DbContextOptionsBuilder<SlowBase>().UsePostgres(Connection).Options);

        InvalidOperationException provider = Assert.Throws<InvalidOperationException>(() => noProvider.GetModel());
        InvalidOperationException wrong = Assert.Throws<InvalidOperationException>(() => unrelated.GetModel());
        InvalidOperationException second = Assert.Throws<InvalidOperationException>(() => secondContext.GetModel());

        Assert.False(builder.IsCompleted);
        Assert.False(waiter.IsCompleted);
        Assert.Contains("provider's Use method", provider.Message, StringComparison.Ordinal);
        Assert.Contains("OtherContext", wrong.Message, StringComparison.Ordinal);
        Assert.Contains("SlowBase", second.Message, StringComparison.Ordinal);
        Assert.Contains("SlowContext", second.Message, StringComparison.Ordinal);

        SlowContext.Release.Set();
        Assert.True(Task.WaitAll([builder, waiter], TimeSpan.FromSeconds(60)));
        Assert.Same(builder.Result, waiter.Result);
        Assert.Single(builder.Result.EntityTypes);
    }

    // A15

    public class BaseCtx(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>();
    }

    public sealed class DerivedCtx(DbContextOptions options) : BaseCtx(options)
    {
        public DbSet<Invoice> Invoices => Set<Invoice>();
    }

    [Fact]
    public void A15_options_of_a_base_context_discover_only_its_sets_and_a_set_outside_the_model_names_that_context()
    {
        DerivedCtx db = new(new DbContextOptionsBuilder<BaseCtx>().UsePostgres(Connection).Options);

        RuntimeModel model = db.GetModel();

        RuntimeEntityType only = Assert.Single(model.EntityTypes);
        Assert.Equal(typeof(Customer), only.ClrType);
        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => db.Set<Invoice>().GetEntityType());
        Assert.Contains("Invoice", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("BaseCtx", thrown.Message, StringComparison.Ordinal);
        Assert.NotNull(db.Set<Customer>().GetEntityType());
    }

    [Fact]
    public void A15_the_same_runtime_type_given_options_of_a_second_context_type_throws_naming_both()
    {
        DerivedCtx first = new(new DbContextOptionsBuilder<BaseCtx>().UsePostgres(Connection).Options);
        _ = first.GetModel();

        DerivedCtx second = new(new DbContextOptionsBuilder<DerivedCtx>().UsePostgres(Connection).Options);

        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => second.GetModel());
        Assert.Contains("BaseCtx", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("DerivedCtx", thrown.Message, StringComparison.Ordinal);
        Assert.Single(first.GetModel().EntityTypes);
    }

    // A16

    public sealed class ConcurrentContext(DbContextOptions options) : DbContext(options)
    {
        public static int ModelRuns;
        public static int GetterRuns;

        public DbSet<Customer> Customers
        {
            get
            {
                Interlocked.Increment(ref GetterRuns);
                return Set<Customer>();
            }
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Interlocked.Increment(ref ModelRuns);
            Thread.Sleep(200);
        }
    }

    [Fact]
    public void A16_construction_and_set_run_no_set_getter_and_no_on_model_creating()
    {
        ConcurrentContext.ModelRuns = 0;
        ConcurrentContext.GetterRuns = 0;

        ConcurrentContext[] contexts = [.. Enumerable.Range(0, 5).Select(_ => Create<ConcurrentContext>())];
        DbSet<Customer> set = contexts[0].Set<Customer>();

        Assert.Same(set, contexts[0].Set<Customer>());
        Assert.NotSame(set, contexts[1].Set<Customer>());
        Assert.Equal(0, ConcurrentContext.ModelRuns);
        Assert.Equal(0, ConcurrentContext.GetterRuns);
    }

    [Fact]
    public void A16_sixteen_threads_share_one_model_built_by_one_on_model_creating()
    {
        ConcurrentContext.ModelRuns = 0;
        ConcurrentContext.GetterRuns = 0;
        using Barrier start = new(16);

        Task<RuntimeModel>[] tasks =
        [
            .. Enumerable
                .Range(0, 16)
                .Select(_ =>
                    OwnThread(() =>
                    {
                        ConcurrentContext context = Create<ConcurrentContext>();
                        start.SignalAndWait();
                        return context.GetModel();
                    })
                ),
        ];
        Assert.True(Task.WaitAll([.. tasks], TimeSpan.FromSeconds(60)));

        Assert.Equal(1, ConcurrentContext.ModelRuns);
        Assert.Equal(1, ConcurrentContext.GetterRuns);
        Assert.All(tasks, task => Assert.Same(tasks[0].Result, task.Result));
    }

    public sealed class WeakContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Context, RuntimeModel Model) BuildAndDrop()
    {
        WeakContext context = Create<WeakContext>();
        RuntimeModel model = context.GetModel();
        return (new WeakReference(context), model);
    }

    [Fact]
    public void A16_the_model_holds_no_reference_to_the_context_that_built_it()
    {
        (WeakReference context, RuntimeModel model) = BuildAndDrop();

        for (int i = 0; i < 5 && context.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive);
        GC.KeepAlive(model);
    }

    // A17

    public sealed class ReentrantModelContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => _ = GetModel();
    }

    public sealed class ReentrantAccessorContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => _ = Set<Customer>().GetEntityType();
    }

    public sealed class ReentrantGetterContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers
        {
            get
            {
                _ = GetModel();
                return Set<Customer>();
            }
        }
    }

    public sealed class ReentrantSecondContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => _ = Create<ReentrantSecondContext>().GetModel();
    }

    private static void AssertThrowsInsteadOfWaiting<TContext>()
        where TContext : DbContext
    {
        Task<Exception?> run = OwnThread<Exception?>(() =>
        {
            try
            {
                ModelOf<TContext>();
                return null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        });
        Assert.True(run.Wait(TimeSpan.FromSeconds(20)), $"{typeof(TContext).Name} waited on its own build");
        Assert.IsType<InvalidOperationException>(run.Result);
    }

    [Fact]
    public void A17_an_operation_needing_the_model_from_on_model_creating_throws_instead_of_waiting()
    {
        AssertThrowsInsteadOfWaiting<ReentrantModelContext>();
        AssertThrowsInsteadOfWaiting<ReentrantAccessorContext>();
    }

    [Fact]
    public void A17_an_operation_needing_the_model_from_a_set_getter_throws_unwrapped_instead_of_waiting()
    {
        AssertThrowsInsteadOfWaiting<ReentrantGetterContext>();
    }

    [Fact]
    public void A17_a_second_context_of_the_same_type_created_in_the_build_throws_instead_of_waiting()
    {
        AssertThrowsInsteadOfWaiting<ReentrantSecondContext>();
    }

    // A18

    public sealed class UsableContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>();
    }

    [Fact]
    public void A18_a_set_whose_entity_type_is_not_in_the_model_throws_naming_the_type_and_both_ways_to_add_it()
    {
        UsableContext db = Create<UsableContext>();

        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => db.Set<Invoice>().GetEntityType());

        Assert.Contains("Invoice", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("DbSet", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Entity<", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("UsableContext", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A18_set_and_both_internal_accessors_throw_object_disposed_on_a_disposed_context()
    {
        UsableContext db = Create<UsableContext>();
        DbSet<Customer> set = db.Set<Customer>();
        _ = db.GetModel();
        db.Dispose();
        UsableContext asynchronous = Create<UsableContext>();
        DbSet<Customer> asyncSet = asynchronous.Set<Customer>();
        await asynchronous.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => db.Set<Customer>());
        Assert.Throws<ObjectDisposedException>(() => db.GetModel());
        Assert.Throws<ObjectDisposedException>(() => set.GetEntityType());
        Assert.Throws<ObjectDisposedException>(() => asynchronous.Set<Customer>());
        Assert.Throws<ObjectDisposedException>(() => asynchronous.GetModel());
        Assert.Throws<ObjectDisposedException>(() => asyncSet.GetEntityType());
    }

    [Fact]
    public void A18_a_context_with_no_provider_throws_naming_use_postgres_at_the_first_operation_needing_the_model()
    {
        UsableContext db = new(new DbContextOptionsBuilder<UsableContext>().Options);

        DbSet<Customer> set = db.Set<Customer>();

        Assert.Contains(
            "provider's Use method",
            Assert.Throws<InvalidOperationException>(() => db.GetModel()).Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "provider's Use method",
            Assert.Throws<InvalidOperationException>(() => set.GetEntityType()).Message,
            StringComparison.Ordinal
        );
    }

    // A19

    [Fact]
    public void A19_equal_strings_from_sixteen_threads_share_one_source()
    {
        string connection = $"Host=127.0.0.1;Port=1;Username=u;Password=p;Database=a19-{Guid.NewGuid():N}";
        using Barrier start = new(16);

        Task<PostgresSource?>[] tasks =
        [
            .. Enumerable
                .Range(0, 16)
                .Select(_ =>
                    OwnThread(() =>
                    {
                        string copy = new(connection.AsSpan());
                        start.SignalAndWait();
                        return new DbContextOptionsBuilder<UsableContext>().UsePostgres(copy).Options.Provider?.Source
                            as PostgresSource;
                    })
                ),
        ];
        Assert.True(Task.WaitAll([.. tasks], TimeSpan.FromSeconds(60)));

        PostgresSource? source = tasks[0].Result;
        Assert.NotNull(source);
        Assert.All(tasks, task => Assert.Same(source, task.Result));
        Assert.NotSame(
            source,
            new DbContextOptionsBuilder<UsableContext>()
                .UsePostgres(connection + ";Application Name=other")
                .Options.Provider?.Source
        );
    }

    [Fact]
    public async Task A19_use_postgres_with_a_source_uses_the_applications_source()
    {
        await using PostgresSource source = new(Connection);

        DbContextOptions<UsableContext> options = new DbContextOptionsBuilder<UsableContext>().UsePostgres(source).Options;

        Assert.Same(source, options.Provider?.Source);
    }

    // A24

    [Fact]
    public void A24_reading_an_enum_stored_as_text_accepts_only_an_exact_member_name_each_of_a_shared_value_included()
    {
        RuntimeEntityType<Twins> type = TypeOf<Twins>(ModelOf<KindsContext>());

        foreach (
            (string text, Twin expected) in new[]
            {
                ("Zulu", Twin.Zulu),
                ("Alpha", Twin.Alpha),
                ("Other", Twin.Other),
                ("Zero", Twin.Zero),
            }
        )
        {
            RecordingReader row = RecordingReader.Of(("Id", 1), ("Twin", text), ("NTwin", text));
            Twins twins = EntityMaterializer<Twins>.For(type, row).Materialize(row);
            Assert.Equal(expected, twins.Twin);
            Assert.Equal(expected, twins.NTwin);
        }
        RecordingReader both = RecordingReader.Of(("Id", 1), ("Twin", "Zulu"), ("NTwin", "Alpha"));
        Twins shared = EntityMaterializer<Twins>.For(type, both).Materialize(both);
        Assert.Equal(1, (int)shared.Twin);
        Assert.Equal(1, (int)shared.NTwin!.Value);

        RecordingReader none = RecordingReader.Of(("Id", 1), ("Twin", "Zero"), ("NTwin", null));
        Assert.Null(EntityMaterializer<Twins>.For(type, none).Materialize(none).NTwin);
    }

    [Fact]
    public void A24_reading_any_other_text_throws_naming_the_entity_and_the_property_but_never_the_text()
    {
        RuntimeEntityType<Twins> type = TypeOf<Twins>(ModelOf<KindsContext>());

        foreach (string text in new[] { "5", "A, B", "Zq-unknown", "alpha", "ZULU", " Zulu", "1", "" })
        {
            RecordingReader row = RecordingReader.Of(("Id", 1), ("Twin", text), ("NTwin", null));
            EntityMaterializer<Twins> materializer = EntityMaterializer<Twins>.For(type, row);
            InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => materializer.Materialize(row));
            Assert.Contains("Twins", thrown.Message, StringComparison.Ordinal);
            Assert.Contains("Twin", thrown.Message, StringComparison.Ordinal);
            if (text.Length > 1)
                Assert.DoesNotContain(text, thrown.Message, StringComparison.Ordinal);
        }
        foreach (string text in new[] { "5", "A, B", "Zq-unknown" })
        {
            RecordingReader row = RecordingReader.Of(("Id", 1), ("Twin", "Zero"), ("NTwin", text));
            EntityMaterializer<Twins> materializer = EntityMaterializer<Twins>.For(type, row);
            InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => materializer.Materialize(row));
            Assert.Contains("NTwin", thrown.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(text, thrown.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A24_writing_members_that_share_a_value_writes_the_ordinally_smallest_name()
    {
        RuntimeEntityType<Twins> type = TypeOf<Twins>(ModelOf<KindsContext>());

        foreach (Twin twin in new[] { Twin.Zulu, Twin.Alpha })
        {
            List<(ScalarKind Kind, object? Value)> written = WriteAll(
                type,
                new Twins
                {
                    Id = 1,
                    Twin = twin,
                    NTwin = twin,
                }
            );
            Assert.Contains((ScalarKind.String, (object?)"Alpha"), written);
            Assert.DoesNotContain((ScalarKind.String, (object?)"Zulu"), written);
        }
        List<(ScalarKind Kind, object? Value)> other = WriteAll(type, new Twins { Id = 1, Twin = Twin.Other });
        Assert.Contains((ScalarKind.String, (object?)"Other"), other);
        Assert.Contains((ScalarKind.String, (object?)null), other);
    }

    [Fact]
    public void A24_writing_or_snapshotting_a_value_with_no_member_name_throws_without_the_value_and_never_writes_null()
    {
        RuntimeEntityType<Twins> type = TypeOf<Twins>(ModelOf<KindsContext>());
        Twins plain = new() { Id = 1, Twin = (Twin)4711 };
        Twins nullable = new()
        {
            Id = 1,
            Twin = Twin.Zero,
            NTwin = (Twin)4712,
        };

        foreach ((Twins twins, string property, string value) in new[] { (plain, "Twin", "4711"), (nullable, "NTwin", "4712") })
        {
            ColumnBinder<Twins> binder = type.Binders.Single(candidate => candidate.PropertyName == property);
            Recorder recorder = new();
            InvalidOperationException write = Assert.Throws<InvalidOperationException>(() => binder.Write(twins, recorder));
            Assert.Contains("Twins", write.Message, StringComparison.Ordinal);
            Assert.Contains(property, write.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(value, write.Message, StringComparison.Ordinal);
            // Nothing is written for the failing property: a swallowed failure would have written NULL.
            Assert.Empty(recorder.Written);

            InvalidOperationException snapshot = Assert.Throws<InvalidOperationException>(() => type.Snapshot(twins));
            Assert.Contains("Twins", snapshot.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(value, snapshot.Message, StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => binder.Snapshot(twins));
        }
    }

    public sealed class FlagsEntity
    {
        public int Id { get; set; }
        public Bits Flags { get; set; }
    }

    [Fact]
    public void A24_a_flags_enum_with_a_string_conversion_fails_the_build()
    {
        string[] lines = FailureLines(b => b.Entity<FlagsEntity>().Property(f => f.Flags).HasConversion<string>());

        Assert.Contains(lines, line => line.Contains("FlagsEntity.Flags", StringComparison.Ordinal));
        Assert.Contains(
            lines,
            line =>
                line.Contains("Flags", StringComparison.Ordinal) && line.Contains("string", StringComparison.OrdinalIgnoreCase)
        );
    }

    // A25

    [Fact]
    public void A25_a_result_lacking_a_mapped_column_throws_naming_the_entity_property_column_and_store_type()
    {
        RuntimeEntityType<Customer> type = TypeOf<Customer>(ModelOf<ConventionContext>());
        RecordingReader row = RecordingReader.Of(("Id", 1));

        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() =>
            EntityMaterializer<Customer>.For(type, row).Materialize(row)
        );

        Assert.Contains("Customer", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Name", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("text", thrown.Message, StringComparison.Ordinal);
        Assert.IsType<IndexOutOfRangeException>(thrown.InnerException);
    }

    [Fact]
    public void A25_null_for_a_property_the_model_holds_as_not_nullable_a_required_string_included_throws()
    {
        RuntimeEntityType<Customer> type = TypeOf<Customer>(ModelOf<ConventionContext>());
        foreach (string column in new[] { "Name", "Id" })
        {
            RecordingReader row = RecordingReader.Of(("Id", column == "Id" ? null : 1), ("Name", column == "Name" ? null : "n"));
            EntityMaterializer<Customer> materializer = EntityMaterializer<Customer>.For(type, row);

            InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => materializer.Materialize(row));

            Assert.Contains("Customer", thrown.Message, StringComparison.Ordinal);
            Assert.Contains(column, thrown.Message, StringComparison.Ordinal);
            Assert.Contains(column == "Id" ? "integer" : "text", thrown.Message, StringComparison.Ordinal);
        }

        RuntimeEntityType<Widget> widget = TypeOf<Widget>(ModelOf<ConventionContext>());
        RecordingReader nullable = RecordingReader.Of(("widgetid", 1), ("Name", "n"), ("Note", null), ("Quantity", null));
        Widget read = EntityMaterializer<Widget>.For(widget, nullable).Materialize(nullable);
        Assert.Null(read.Note);
        Assert.Null(read.Quantity);
    }

    [Fact]
    public void A25_a_value_the_typed_getter_refuses_throws_with_the_drivers_exception_as_inner()
    {
        RuntimeEntityType<Customer> type = TypeOf<Customer>(ModelOf<ConventionContext>());
        RecordingReader row = RecordingReader.Of(("Id", "not an integer"), ("Name", "n"));
        EntityMaterializer<Customer> materializer = EntityMaterializer<Customer>.For(type, row);

        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => materializer.Materialize(row));

        Assert.Contains("Customer", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Id", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("integer", thrown.Message, StringComparison.Ordinal);
        Assert.IsType<InvalidCastException>(thrown.InnerException);
        Assert.DoesNotContain("not an integer", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A25_a_database_exception_passes_unchanged()
    {
        RuntimeEntityType<Customer> type = TypeOf<Customer>(ModelOf<ConventionContext>());
        RecordingReader row = RecordingReader.Of(("Id", 1), ("Name", "n"));
        DatabaseConnectionException lost = new("the connection was lost");
        row.ThrowOn("Name", lost);
        EntityMaterializer<Customer> materializer = EntityMaterializer<Customer>.For(type, row);

        DatabaseConnectionException thrown = Assert.Throws<DatabaseConnectionException>(() => materializer.Materialize(row));

        Assert.Same(lost, thrown);
    }

    // A2 (JIT half, needs DARKRAISE_DATA_SERVERS; the NativeAOT half is the shipped app run against the same servers)

    private static string Quote(string identifier) => $"\"{identifier}\"";

    private static async Task ForEachPostgresAsync(Func<PostgresSource, DatabaseConnection, Task> body)
    {
        DatabaseAnnouncement announcement = DatabaseServers.FromEnvironment();
        Assert.SkipUnless(announcement.Announced, DatabaseServers.NotAnnounced);
        DatabaseServer[] servers = [.. announcement.Servers.Where(server => server.Provider == "postgres")];
        Assert.SkipWhen(servers.Length == 0, "no PostgreSQL server announced");
        foreach (DatabaseServer server in servers)
        {
            await using PostgresSource source = new(PostgresServers.Options(server));
            DatabaseConnection connection = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
            await using (connection)
                await body(source, connection);
        }
    }

    private static async Task CreateTableAsync(DatabaseConnection connection, RuntimeEntityType type, string table)
    {
        string columns = string.Join(
            ", ",
            type.Properties.Select(property =>
                $"{Quote(property.Column)} {property.StoreType}{(property.IsNullable ? "" : " NOT NULL")}"
            )
        );
        string key = string.Join(", ", type.RequiredKey.Properties.Select(property => Quote(property.Column)));
        await connection
            .CreateCommand($"CREATE TEMP TABLE {Quote(table)} ({columns}, PRIMARY KEY ({key}))")
            .ExecuteAsync(TestContext.Current.CancellationToken);
    }

    private static async Task InsertAsync<TEntity>(
        DatabaseConnection connection,
        RuntimeEntityType<TEntity> type,
        string table,
        TEntity entity
    )
        where TEntity : class
    {
        string columns = string.Join(", ", type.Properties.Select(property => Quote(property.Column)));
        string values = string.Join(", ", type.Properties.Select((_, index) => $"${index + 1}"));
        DatabaseCommand insert = connection.CreateCommand($"INSERT INTO {Quote(table)} ({columns}) VALUES ({values})");
        foreach (ColumnBinder<TEntity> binder in type.Binders)
            binder.Write(entity, insert.Parameters);
        Assert.Equal(1L, await insert.ExecuteAsync(TestContext.Current.CancellationToken));
    }

    private static async Task<List<TEntity>> SelectAsync<TEntity>(
        DatabaseConnection connection,
        RuntimeEntityType<TEntity> type,
        string table
    )
        where TEntity : class
    {
        string columns = string.Join(", ", type.Properties.Select(property => Quote(property.Column)));
        RowReader reader = await connection
            .CreateCommand($"SELECT {columns} FROM {Quote(table)} ORDER BY {Quote(type.RequiredKey.Properties[0].Column)}")
            .ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await using (reader)
        {
            EntityMaterializer<TEntity> materializer = EntityMaterializer<TEntity>.For(type, reader);
            List<TEntity> read = [];
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
                read.Add(materializer.Materialize(reader));
            return read;
        }
    }

    [Fact]
    public async Task A2_entities_written_through_the_binders_read_back_equal_nulls_included_on_every_postgresql_server()
    {
        await ForEachPostgresAsync(
            async (source, connection) =>
            {
                RuntimeModel model = new KindsContext(
                    new DbContextOptionsBuilder<KindsContext>().UsePostgres(source).Options
                ).GetModel();
                RuntimeEntityType<Kinds> kinds = TypeOf<Kinds>(model);
                await CreateTableAsync(connection, kinds, "acc_kinds");
                Kinds filled = Filled();
                Kinds nulls = WithNulls();
                await InsertAsync(connection, kinds, "acc_kinds", filled);
                await InsertAsync(connection, kinds, "acc_kinds", nulls);

                List<Kinds> read = await SelectAsync(connection, kinds, "acc_kinds");

                Assert.Equal(2, read.Count);
                AssertSame(filled, read[0]);
                AssertSame(nulls, read[1]);
                Assert.Equal(filled.Offset.UtcDateTime, read[0].Offset.UtcDateTime);

                RuntimeEntityType<Enums> enums = TypeOf<Enums>(model);
                await CreateTableAsync(connection, enums, "acc_enums");
                Enums enumsFilled = FilledEnums();
                Enums enumsNulls = new() { Id = 4, Shade = Shade.Blue };
                await InsertAsync(connection, enums, "acc_enums", enumsFilled);
                await InsertAsync(connection, enums, "acc_enums", enumsNulls);

                List<Enums> enumsRead = await SelectAsync(connection, enums, "acc_enums");

                Assert.Equal(2, enumsRead.Count);
                AssertSame(enumsFilled, enumsRead[0]);
                AssertSame(enumsNulls, enumsRead[1]);

                RuntimeEntityType<Wide65> wide = TypeOf<Wide65>(
                    new WideContext(new DbContextOptionsBuilder<WideContext>().UsePostgres(source).Options).GetModel()
                );
                await CreateTableAsync(connection, wide, "acc_wide");
                Wide65 wideEntity = Fill(new Wide65());
                await InsertAsync(connection, wide, "acc_wide", wideEntity);
                AssertSame(wideEntity, Assert.Single(await SelectAsync(connection, wide, "acc_wide")));
            }
        );
    }

    [Fact]
    public async Task A2_a_narrowing_enum_row_out_of_range_throws_naming_the_entity_and_the_property_but_not_the_value()
    {
        await ForEachPostgresAsync(
            async (source, connection) =>
            {
                RuntimeModel model = new KindsContext(
                    new DbContextOptionsBuilder<KindsContext>().UsePostgres(source).Options
                ).GetModel();
                RuntimeEntityType<Enums> enums = TypeOf<Enums>(model);
                await CreateTableAsync(connection, enums, "acc_narrow");
                (string Column, string Value)[] cases =
                [
                    ("EByte", "300"),
                    ("ESByte", "-200"),
                    ("EUShort", "70000"),
                    ("EUInt", "5000000000"),
                ];
                for (int i = 0; i < cases.Length; i++)
                {
                    await InsertAsync(connection, enums, "acc_narrow", new Enums { Id = i + 1 });
                    await connection
                        .CreateCommand(
                            $"UPDATE {Quote("acc_narrow")} SET {Quote(cases[i].Column)} = {cases[i].Value} WHERE \"Id\" = {i + 1}"
                        )
                        .ExecuteAsync(TestContext.Current.CancellationToken);
                }

                RowReader reader = await connection
                    .CreateCommand($"SELECT * FROM {Quote("acc_narrow")} ORDER BY \"Id\"")
                    .ExecuteReaderAsync(TestContext.Current.CancellationToken);
                await using (reader)
                {
                    EntityMaterializer<Enums> materializer = EntityMaterializer<Enums>.For(enums, reader);
                    foreach ((string column, string value) in cases)
                    {
                        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
                        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() =>
                            materializer.Materialize(reader)
                        );
                        Assert.Contains("Enums", thrown.Message, StringComparison.Ordinal);
                        Assert.Contains(column, thrown.Message, StringComparison.Ordinal);
                        Assert.DoesNotContain(value, thrown.Message, StringComparison.Ordinal);
                    }
                }
            }
        );
    }

    // A20

    [Fact]
    public void A20_the_guard_rules_pass_over_core_and_the_allow_lists_are_one_new_entry_and_an_empty_g4()
    {
        GuardRules production = GuardRules.Production;
        Assert.Equal(["Darkraise.Data.Query.ParameterEvaluator"], production.CompileAllowed.Keys);
        Assert.True(production.InvokeAllowed.TryGetValue("Darkraise.Data.SetDiscovery", out string? invoke));
        Assert.False(string.IsNullOrWhiteSpace(invoke));
        Assert.Empty(production.SuppressAllowed);

        GuardRules literal = new(
            "Darkraise.Data",
            "Darkraise.Logging",
            "Darkraise.DependencyInjection",
            new Dictionary<string, string> { ["Darkraise.Data.Query.ParameterEvaluator"] = "evaluates query parameter values" },
            new Dictionary<string, string>
            {
                ["Darkraise.Data.SetDiscovery"] = "reads each DbSet property once per model built",
                ["Darkraise.Data.Query.InvokerBinding"] = "sets nested initializer and nullable enum properties of projections",
                ["Darkraise.Data.Query.NewShaper`1"] = "builds projections through the constructor the query tree names",
            },
            new Dictionary<string, string>()
        );
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(typeof(DbContext).Assembly, literal);

        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    [Fact]
    public void A20_the_set_discovery_type_exists_and_is_internal()
    {
        Type discovery = Assert.IsAssignableFrom<Type>(typeof(DbContext).Assembly.GetType("Darkraise.Data.SetDiscovery"));

        Assert.False(discovery.IsPublic);
    }

    // A21

    private static string RepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Darkraise Framework.slnx")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new InvalidOperationException("The repository root is not above the test binaries.");
    }

    private static string ModelSection(out string[] lines)
    {
        string[] readme = File.ReadAllLines(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Data", "README.md"));
        int start = Array.FindIndex(readme, line => line.Trim() == "## Model");
        Assert.True(start >= 0, "the README has no Model section");
        int end = Array.FindIndex(readme, start + 1, line => line.StartsWith("## ", StringComparison.Ordinal));
        lines = readme[start..(end < 0 ? readme.Length : end)];
        return string.Join('\n', lines);
    }

    private static string[] Dedent(IEnumerable<string> block)
    {
        string[] lines = [.. block];
        int indent = lines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
        return
        [
            .. lines
                .Select(l => l.Trim().Length == 0 ? "" : l[indent..].TrimEnd())
                .SkipWhile(l => l.Length == 0)
                .Reverse()
                .SkipWhile(l => l.Length == 0)
                .Reverse(),
        ];
    }

    [Fact]
    public void A21_the_readme_model_sample_equals_the_readme_model_block_of_a_check_both_hosts_run()
    {
        string section = ModelSection(out string[] lines);
        int open = Array.FindIndex(lines, l => l.TrimStart().StartsWith("```csharp", StringComparison.Ordinal));
        int close = Array.FindIndex(lines, open + 1, l => l.TrimStart().StartsWith("```", StringComparison.Ordinal));
        Assert.True(open >= 0 && close > open, section);
        string[] sample = Dedent(lines[(open + 1)..close]);

        string[] checks = Directory
            .EnumerateFiles(
                Path.Combine(RepositoryRoot(), "tests", "Darkraise.Data.Testing"),
                "*.cs",
                SearchOption.AllDirectories
            )
            .Where(path => File.ReadAllText(path).Contains("// README:model", StringComparison.Ordinal))
            .ToArray();
        string source = Assert.Single(checks);
        string[] code = File.ReadAllLines(source);
        int begin = Array.FindIndex(code, l => l.Trim() == "// README:model");
        int finish = Array.FindIndex(code, begin + 1, l => l.Trim() == "// README:end");
        Assert.True(finish > begin);

        Assert.Equal(Dedent(code[(begin + 1)..finish]), sample);
        string name = Path.GetFileNameWithoutExtension(source);
        Assert.Contains("ReadmeModel", name, StringComparison.Ordinal);
        Assert.Contains(
            Darkraise.Data.Testing.LocalChecks.All,
            test => test.Name.Contains("Model_sample", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void A21_the_model_section_states_the_rules_the_store_types_the_failures_and_the_caveats()
    {
        string section = ModelSection(out _);

        string[] required =
        [
            "IL2026",
            "CompilerGenerated",
            "NullabilityInfoContextSupport",
            "deadlock",
            "private set;",
            "[NotMapped]",
            "UsePostgres",
            "OnModelCreating",
            "HasConversion<string>()",
            "[Flags]",
            "ulong",
            "[StringLength]",
            "[ConcurrencyCheck]",
            "[Timestamp]",
            "[Table",
            "[Column",
            "[Key]",
            "[Required]",
            "[MaxLength",
            "[DatabaseGenerated]",
            "boolean",
            "smallint",
            "integer",
            "bigint",
            "real",
            "double precision",
            "numeric",
            "text",
            "character varying(n)",
            "bytea",
            "uuid",
            "date",
            "time without time zone",
            "timestamp with time zone",
            "interval",
        ];
        foreach (string token in required)
            Assert.Contains(token, section, StringComparison.Ordinal);
        Assert.Contains("Startup failures", section, StringComparison.Ordinal);
        string readme = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Data", "README.md"));
        Assert.Contains("Darkraise.Data.SetDiscovery", readme, StringComparison.Ordinal);
        Assert.Contains("G3", readme, StringComparison.Ordinal);
    }

    [Fact]
    public void A21_the_claude_md_data_entries_list_the_new_namespaces_and_public_types()
    {
        string core = Path.Combine(RepositoryRoot(), "src", "Darkraise");
        string claude = File.ReadAllText(Path.Combine(core, "Data", "CLAUDE.md"));
        string[] required =
        [
            "DbContext",
            "DbSet<TEntity>",
            "DbContextOptions<TContext>",
            "DbContextOptionsBuilder<TContext>",
            "ModelBuilder",
            "UsePostgres",
            "EntityTypeBuilder<TEntity>",
            "PropertyBuilder<TProperty>",
            "KeyBuilder",
            "IndexBuilder",
            "Darkraise.Data.Metadata",
            "Darkraise.Data.Sql",
            "Darkraise.Data.Providers",
        ];
        foreach (string token in required)
            Assert.Contains(token, claude, StringComparison.Ordinal);
        string line = Assert.Single(
            File.ReadAllLines(Path.Combine(core, "CLAUDE.md")),
            l => l.Contains("`Data` (`.Drivers`", StringComparison.Ordinal)
        );
        Assert.Contains("`.Sql`", line, StringComparison.Ordinal);
        Assert.Contains("`.Metadata`", line, StringComparison.Ordinal);
        Assert.Contains("`.Providers`", line, StringComparison.Ordinal);
        string planned = line[line.IndexOf("planned", StringComparison.Ordinal)..];
        Assert.DoesNotContain("Sql", planned, StringComparison.Ordinal);
        Assert.DoesNotContain("Metadata", planned, StringComparison.Ordinal);
        Assert.DoesNotContain("Providers`", planned.Replace("the other providers", ""), StringComparison.Ordinal);
    }
}
