using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Testing.Model;

/// <summary>Server-less checks of the column binders, run in both hosts as rows of server <c>local</c>.</summary>
public static class BinderChecks
{
    public enum ByteBacked : byte
    {
        Low = 1,
        High = 200,
    }

    public enum SByteBacked : sbyte
    {
        Negative = -100,
        Positive = 100,
    }

    public enum ShortBacked : short
    {
        Lowest = short.MinValue,
        One = 1,
    }

    public enum UShortBacked : ushort
    {
        Big = 60000,
    }

    public enum IntBacked
    {
        Negative = -5,
        Big = int.MaxValue,
    }

    public enum UIntBacked : uint
    {
        Big = 4_000_000_000,
    }

    public enum LongBacked : long
    {
        Big = long.MaxValue,
    }

    public enum Colour
    {
        Red = 1,
        Green = 2,
    }

    public enum Aliased
    {
        A = 1,
        Alias = A,
        B = 2,
    }

    [Flags]
    public enum Options
    {
        None = 0,
        First = 1,
        Second = 2,
    }

    private static readonly Guid SampleGuid = new("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly DateTime SampleDateTime = new(2026, 12, 2, 1, 2, 3, DateTimeKind.Utc);
    private static readonly DateTimeOffset SampleOffset = new(2026, 12, 2, 1, 2, 3, TimeSpan.FromHours(7));

    // Every form: the property, the kind and value it writes, and whether it is an enum stored as text.
    private static readonly (string Name, ScalarKind Kind, object Value, bool AsText)[] Forms =
    [
        ("Flag", ScalarKind.Boolean, true, false),
        ("Small", ScalarKind.Int16, (short)-7, false),
        ("Number", ScalarKind.Int32, 123_456, false),
        ("Large", ScalarKind.Int64, 1L << 40, false),
        ("Real", ScalarKind.Single, 1.5f, false),
        ("Wide", ScalarKind.Double, 2.25, false),
        ("Money", ScalarKind.Decimal, 12.34m, false),
        ("Id", ScalarKind.Guid, SampleGuid, false),
        ("Day", ScalarKind.DateOnly, new DateOnly(2026, 12, 2), false),
        ("Clock", ScalarKind.TimeOnly, new TimeOnly(13, 14, 15), false),
        ("Stamp", ScalarKind.DateTime, SampleDateTime, false),
        ("Offset", ScalarKind.DateTimeOffset, SampleOffset, false),
        ("Span", ScalarKind.TimeSpan, new TimeSpan(1, 2, 3), false),
        ("NFlag", ScalarKind.Boolean, true, false),
        ("NSmall", ScalarKind.Int16, (short)-7, false),
        ("NNumber", ScalarKind.Int32, 123_456, false),
        ("NLarge", ScalarKind.Int64, 1L << 40, false),
        ("NReal", ScalarKind.Single, 1.5f, false),
        ("NWide", ScalarKind.Double, 2.25, false),
        ("NMoney", ScalarKind.Decimal, 12.34m, false),
        ("NId", ScalarKind.Guid, SampleGuid, false),
        ("NDay", ScalarKind.DateOnly, new DateOnly(2026, 12, 2), false),
        ("NClock", ScalarKind.TimeOnly, new TimeOnly(13, 14, 15), false),
        ("NStamp", ScalarKind.DateTime, SampleDateTime, false),
        ("NOffset", ScalarKind.DateTimeOffset, SampleOffset, false),
        ("NSpan", ScalarKind.TimeSpan, new TimeSpan(1, 2, 3), false),
        ("Text", ScalarKind.String, "text", false),
        ("Blob", ScalarKind.Bytes, new byte[] { 1, 2, 3 }, false),
        ("EByte", ScalarKind.Int16, (short)200, false),
        ("ESByte", ScalarKind.Int16, (short)-100, false),
        ("EShort", ScalarKind.Int16, short.MinValue, false),
        ("EUShort", ScalarKind.Int32, 60000, false),
        ("EInt", ScalarKind.Int32, -5, false),
        ("EUInt", ScalarKind.Int64, 4_000_000_000L, false),
        ("ELong", ScalarKind.Int64, long.MaxValue, false),
        ("NEByte", ScalarKind.Int16, (short)200, false),
        ("NESByte", ScalarKind.Int16, (short)-100, false),
        ("NEShort", ScalarKind.Int16, short.MinValue, false),
        ("NEUShort", ScalarKind.Int32, 60000, false),
        ("NEInt", ScalarKind.Int32, -5, false),
        ("NEUInt", ScalarKind.Int64, 4_000_000_000L, false),
        ("NELong", ScalarKind.Int64, long.MaxValue, false),
        ("EText", ScalarKind.String, "Green", true),
        ("NEText", ScalarKind.String, "Red", true),
    ];

    public static async Task Every_form_round_trips(DatabaseServer server, CancellationToken cancellation)
    {
        ColumnBinder<AllForms>[] binders = [.. Forms.Select(form => Binder(form.Name, form.AsText))];
        string[] names = [.. Forms.Select(form => form.Name)];
        RecordingParameterWriter recorder = new();

        foreach (ColumnBinder<AllForms> binder in binders)
            binder.Write(AllForms.Filled(), recorder);
        for (int i = 0; i < Forms.Length; i++)
        {
            Check.Equal(Forms[i].Kind, binders[i].Kind, $"{Forms[i].Name}: binder kind");
            Check.Equal(Forms[i].Kind, recorder.Written[i].Kind, $"{Forms[i].Name}: written kind");
            Check.True(Same(Forms[i].Value, recorder.Written[i].Value), $"{Forms[i].Name}: written value");
        }

        // Read the written values back into a fresh entity, and write it again.
        TestRowReader reader = new(
            names,
            [
                [.. Forms.Select(form => form.Value)],
            ]
        );
        Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the reader has its row");
        AllForms read = new();
        for (int i = 0; i < binders.Length; i++)
            binders[i].Read(reader, i, read);
        recorder.Clear();
        foreach (ColumnBinder<AllForms> binder in binders)
            binder.Write(read, recorder);
        for (int i = 0; i < Forms.Length; i++)
            Check.True(Same(Forms[i].Value, recorder.Written[i].Value), $"{Forms[i].Name}: value read back");

        // Every property whose type holds null writes NULL, and reads NULL back over a filled entity.
        int[] nullable = [.. Enumerable.Range(0, binders.Length).Where(i => binders[i].AcceptsNull)];
        // The thirteen Nullable<T> kinds, string, byte[], seven nullable enums and the nullable enum as text.
        Check.Equal(23, nullable.Length, "binders that accept null");
        TestRowReader nulls = new(
            names,
            [
                [.. Forms.Select((form, i) => nullable.Contains(i) ? null : form.Value)],
            ]
        );
        Check.True(await nulls.ReadAsync(cancellation).ConfigureAwait(false), "the null reader has its row");
        AllForms cleared = AllForms.Filled();
        foreach (int i in nullable)
            binders[i].Read(nulls, i, cleared);
        recorder.Clear();
        foreach (int i in nullable)
        {
            binders[i].Write(cleared, recorder);
            binders[i].Write(new AllForms(), recorder);
        }
        Check.True(
            recorder
                .Written.Select((written, i) => written.Kind == Forms[nullable[i / 2]].Kind && written.Value is null)
                .All(x => x),
            "a null writes AddNull of its kind"
        );

        // A non-nullable property refuses NULL.
        Check.True(
            Throws(() => binders[Index("Number")].Read(nulls, Index("NNumber"), read)) is InvalidOperationException,
            "NULL into an int throws InvalidOperationException"
        );

        // A nullable enum has no binder but the named one; the named path serves every other form too.
        foreach (string name in names.Where(name => name.StartsWith("NE", StringComparison.Ordinal)))
            Check.True(
                ColumnBinders.Create<AllForms>(Source<AllForms>(name, name == "NEText")) is null,
                $"{name}: Create gives null"
            );
        Check.Equal(
            ScalarKind.Int32,
            ColumnBinders.CreateNamed<AllForms, int>(Source<AllForms>("Number", false)).Kind,
            "CreateNamed of an int"
        );

        // A row version is a uint written and read as Int64; a read outside uint's range throws without the value.
        ColumnBinder<AllForms> rowVersion = ColumnBinders.RowVersion<AllForms>(Source<AllForms>(nameof(AllForms.Version), false));
        Check.Equal(ScalarKind.Int64, rowVersion.Kind, "the row version's kind");
        recorder.Clear();
        rowVersion.Write(new AllForms { Version = 4_000_000_000u }, recorder);
        Check.True(recorder.Written is [(ScalarKind.Int64, 4_000_000_000L)], "the row version writes an Int64");
        TestRowReader versions = new(
            ["Version"],
            [
                [4_000_000_000L],
                [4_294_967_296L],
            ]
        );
        Check.True(await versions.ReadAsync(cancellation).ConfigureAwait(false), "the row version reader has its row");
        AllForms versioned = new();
        rowVersion.Read(versions, 0, versioned);
        Check.Equal(4_000_000_000u, versioned.Version, "the row version read back");
        Check.True(await versions.ReadAsync(cancellation).ConfigureAwait(false), "the out-of-range row");
        foreach (
            Action outOfRange in new Action[]
            {
                () => rowVersion.Read(versions, 0, new AllForms()),
                () => rowVersion.ReadValue(versions, 0),
            }
        )
        {
            string? message = (Throws(outOfRange) as InvalidOperationException)?.Message;
            Check.Equal(
                "AllForms.Version: the row version read is outside the range of uint.",
                message,
                "a row version out of range"
            );
            Check.True(message?.Contains("4294967296", StringComparison.Ordinal) == false, "the failure holds no value");
        }
        Check.True(
            Throws(() => ColumnBinders.RowVersion<AllForms>(Source<AllForms>("Number", false))) is ArgumentException,
            "RowVersion over an int throws ArgumentException"
        );
    }

    public static async Task Narrowing_enum_reads_throw_without_the_value(DatabaseServer server, CancellationToken cancellation)
    {
        string[] names = ["EByte", "ESByte", "EUShort", "EUInt", "NEByte", "NESByte", "NEUShort", "NEUInt"];
        TestRowReader reader = new(
            names,
            [
                [(short)300, (short)-200, 70_000, 5_000_000_000L, (short)300, (short)-200, 70_000, 5_000_000_000L],
            ]
        );
        Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the reader has its row");
        (string Enum, string Underlying)[] types =
        [
            ("ByteBacked", "Byte"),
            ("SByteBacked", "SByte"),
            ("UShortBacked", "UInt16"),
            ("UIntBacked", "UInt32"),
        ];
        for (int i = 0; i < names.Length; i++)
        {
            ColumnBinder<AllForms> binder = Binder(names[i], false);
            (string Enum, string Underlying) type = types[i % types.Length];
            Exception? thrown = Throws(() => binder.Read(reader, i, new AllForms()));
            Check.Equal(
                $"AllForms.{names[i]}: the column holds a value outside the range of {type.Enum}'s underlying type {type.Underlying}.",
                (thrown as InvalidOperationException)?.Message,
                $"{names[i]}: the narrowing read's failure"
            );
            thrown = Throws(() => binder.ReadValue(reader, i));
            Check.True(thrown is InvalidOperationException, $"{names[i]}: the narrowing key read's failure");
        }
    }

    public static async Task Enum_text_is_exact(DatabaseServer server, CancellationToken cancellation)
    {
        ColumnBinder<TextForms> binder = ColumnBinders.Create<TextForms>(Source<TextForms>(nameof(TextForms.Value), true))!;
        Check.Equal(ScalarKind.String, binder.Kind, "an enum as text writes String");
        string[] texts = ["A", "Alias", "B", "5", "A, B", "a", "C"];
        TestRowReader reader = new(["Value"], [.. texts.Select(text => new object?[] { text })]);
        foreach ((string text, Aliased expected) in new[] { ("A", Aliased.A), ("Alias", Aliased.A), ("B", Aliased.B) })
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{text}: a row");
            TextForms read = new();
            binder.Read(reader, 0, read);
            Check.Equal(expected, read.Value, $"{text}: the value read");
        }
        foreach (string text in texts.Skip(3))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{text}: a row");
            Exception? thrown = Throws(() => binder.Read(reader, 0, new TextForms()));
            Check.Equal(
                "TextForms.Value: the column holds a text that names no member of Aliased.",
                (thrown as InvalidOperationException)?.Message,
                $"{text}: the unknown name's failure"
            );
        }

        RecordingParameterWriter recorder = new();
        binder.Write(new TextForms { Value = Aliased.Alias }, recorder);
        Check.True(recorder.Written is [(ScalarKind.String, "A")], "value 1 writes its ordinally smallest name");
        recorder.Clear();
        Exception? unnamed = Throws(() => binder.Write(new TextForms { Value = (Aliased)7 }, recorder));
        Check.Equal(
            "TextForms.Value: the value has no member name in Aliased, so it cannot be written as text.",
            (unnamed as InvalidOperationException)?.Message,
            "a value with no name"
        );
        Check.Equal(0, recorder.Written.Count, "values written after the failure");

        ColumnBinder<AllForms> nullable = Binder(nameof(AllForms.NEText), true);
        TestRowReader nullableReader = new(
            ["NEText"],
            [
                ["5"],
                ["Red, Green"],
                ["red"],
            ]
        );
        while (await nullableReader.ReadAsync(cancellation).ConfigureAwait(false))
        {
            foreach (
                Action read in new Action[]
                {
                    () => nullable.Read(nullableReader, 0, new AllForms()),
                    () => nullable.ReadValue(nullableReader, 0),
                }
            )
                Check.Equal(
                    "AllForms.NEText: the column holds a text that names no member of Colour.",
                    (Throws(read) as InvalidOperationException)?.Message,
                    "a nullable enum's unknown name"
                );
        }
        AllForms unnamedColour = new() { NEText = (Colour)42 };
        foreach (
            Action use in new Action[] { () => nullable.Write(unnamedColour, recorder), () => nullable.Snapshot(unnamedColour) }
        )
            Check.Equal(
                "AllForms.NEText: the value has no member name in Colour, so it cannot be written as text.",
                (Throws(use) as InvalidOperationException)?.Message,
                "a nullable enum value with no name"
            );
        Check.Equal(0, recorder.Written.Count, "values written after the nullable failure");
        Check.True(
            !nullable.Matches(unnamedColour, nullable.Snapshot(new AllForms { NEText = Colour.Red })),
            "a value with no name matches no snapshot"
        );
        Check.True(
            !nullable.Matches(unnamedColour, ScalarValue.Null(ScalarKind.String)),
            "a value with no name does not match null"
        );
        Check.True(EnumNames.IsFlags(typeof(Options)), "a [Flags] enum is flags");
        Check.True(!EnumNames.IsFlags(typeof(Aliased)), "a plain enum is not flags");
    }

    private static ColumnBinder<AllForms> Binder(string name, bool asText)
    {
        BinderSource source = Source<AllForms>(name, asText);
        return name switch
        {
            "NEByte" => ColumnBinders.CreateNamed<AllForms, ByteBacked?>(source),
            "NESByte" => ColumnBinders.CreateNamed<AllForms, SByteBacked?>(source),
            "NEShort" => ColumnBinders.CreateNamed<AllForms, ShortBacked?>(source),
            "NEUShort" => ColumnBinders.CreateNamed<AllForms, UShortBacked?>(source),
            "NEInt" => ColumnBinders.CreateNamed<AllForms, IntBacked?>(source),
            "NEUInt" => ColumnBinders.CreateNamed<AllForms, UIntBacked?>(source),
            "NELong" => ColumnBinders.CreateNamed<AllForms, LongBacked?>(source),
            "NEText" => ColumnBinders.CreateNamed<AllForms, Colour?>(source),
            _ => ColumnBinders.Create<AllForms>(source) ?? throw new BehaviourFailedException($"{name}: no binder"),
        };
    }

    private static BinderSource Source<TEntity>(string name, bool asText)
    {
        System.Reflection.PropertyInfo property =
            (typeof(TEntity) == typeof(AllForms) ? typeof(AllForms).GetProperty(name) : typeof(TextForms).GetProperty(name))
            ?? throw new BehaviourFailedException($"{typeof(TEntity).Name} has no property {name}");
        return new BinderSource(
            typeof(TEntity).Name,
            name,
            property.GetMethod!,
            property.SetMethod!,
            property.PropertyType,
            asText
        );
    }

    private static int Index(string name) => Array.FindIndex(Forms, form => form.Name == name);

    private static bool Same(object? expected, object? actual) =>
        expected is byte[] bytes ? actual is byte[] other && bytes.AsSpan().SequenceEqual(other) : Equals(expected, actual);

    private static Exception? Throws(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>An entity with a property of every form, set through public, private, protected and init setters.</summary>
    public class AllForms
    {
        public bool Flag { get; set; }
        public short Small { get; private set; }
        public int Number { get; protected set; }
        public long Large { get; init; }
        public float Real { get; set; }
        public double Wide { get; set; }
        public decimal Money { get; set; }
        public Guid Id { get; set; }
        public DateOnly Day { get; set; }
        public TimeOnly Clock { get; set; }
        public DateTime Stamp { get; set; }
        public DateTimeOffset Offset { get; set; }
        public TimeSpan Span { get; set; }
        public bool? NFlag { get; set; }
        public short? NSmall { get; private set; }
        public int? NNumber { get; protected set; }
        public long? NLarge { get; init; }
        public float? NReal { get; set; }
        public double? NWide { get; set; }
        public decimal? NMoney { get; set; }
        public Guid? NId { get; set; }
        public DateOnly? NDay { get; set; }
        public TimeOnly? NClock { get; set; }
        public DateTime? NStamp { get; set; }
        public DateTimeOffset? NOffset { get; set; }
        public TimeSpan? NSpan { get; set; }
        public string? Text { get; private set; }
        public byte[]? Blob { get; init; }
        public ByteBacked EByte { get; set; }
        public SByteBacked ESByte { get; private set; }
        public ShortBacked EShort { get; protected set; }
        public UShortBacked EUShort { get; init; }
        public IntBacked EInt { get; set; }
        public UIntBacked EUInt { get; set; }
        public LongBacked ELong { get; set; }
        public ByteBacked? NEByte { get; set; }
        public SByteBacked? NESByte { get; private set; }
        public ShortBacked? NEShort { get; protected set; }
        public UShortBacked? NEUShort { get; init; }
        public IntBacked? NEInt { get; set; }
        public UIntBacked? NEUInt { get; set; }
        public LongBacked? NELong { get; set; }
        public Colour EText { get; private set; }
        public Colour? NEText { get; init; }
        public uint Version { get; set; }

        public static AllForms Filled() =>
            new()
            {
                Flag = true,
                Small = -7,
                Number = 123_456,
                Large = 1L << 40,
                Real = 1.5f,
                Wide = 2.25,
                Money = 12.34m,
                Id = SampleGuid,
                Day = new DateOnly(2026, 12, 2),
                Clock = new TimeOnly(13, 14, 15),
                Stamp = SampleDateTime,
                Offset = SampleOffset,
                Span = new TimeSpan(1, 2, 3),
                NFlag = true,
                NSmall = -7,
                NNumber = 123_456,
                NLarge = 1L << 40,
                NReal = 1.5f,
                NWide = 2.25,
                NMoney = 12.34m,
                NId = SampleGuid,
                NDay = new DateOnly(2026, 12, 2),
                NClock = new TimeOnly(13, 14, 15),
                NStamp = SampleDateTime,
                NOffset = SampleOffset,
                NSpan = new TimeSpan(1, 2, 3),
                Text = "text",
                Blob = [1, 2, 3],
                EByte = ByteBacked.High,
                ESByte = SByteBacked.Negative,
                EShort = ShortBacked.Lowest,
                EUShort = UShortBacked.Big,
                EInt = IntBacked.Negative,
                EUInt = UIntBacked.Big,
                ELong = LongBacked.Big,
                NEByte = ByteBacked.High,
                NESByte = SByteBacked.Negative,
                NEShort = ShortBacked.Lowest,
                NEUShort = UShortBacked.Big,
                NEInt = IntBacked.Negative,
                NEUInt = UIntBacked.Big,
                NELong = LongBacked.Big,
                EText = Colour.Green,
                NEText = Colour.Red,
            };
    }

    /// <summary>An entity with one enum stored as text.</summary>
    public sealed class TextForms
    {
        public Aliased Value { get; set; }
    }
}
