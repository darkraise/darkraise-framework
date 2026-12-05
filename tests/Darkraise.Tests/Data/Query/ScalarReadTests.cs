using Darkraise.Data.Query;
using Darkraise.Data.Testing.Model;
using Darkraise.Data.Testing.Query;
using Xunit;

namespace Darkraise.Tests.Data.Query;

public sealed class ScalarReadTests
{
    private enum Small : short
    {
        Zero,
        One,
    }

    private enum Tiny : byte
    {
        Zero,
    }

    private static readonly Guid Token = new([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
    private static readonly DateOnly Day = new(2026, 12, 3);
    private static readonly TimeOnly Clock = new(10, 30, 15);
    private static readonly DateTime Stamp = new(2026, 12, 3, 10, 30, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset Offset = new(2026, 12, 3, 10, 30, 0, TimeSpan.FromHours(7));
    private static readonly TimeSpan Span = TimeSpan.FromMinutes(90);
    private static readonly byte[] Blob = [7, 8, 9];

    private static readonly string[] Names =
    [
        "bool",
        "short",
        "int",
        "long",
        "float",
        "double",
        "decimal",
        "string",
        "bytes",
        "guid",
        "date",
        "time",
        "stamp",
        "offset",
        "span",
        "null",
        "two",
        "one",
    ];

    private const int Null = 15;
    private const int Two = 16;
    private const int One = 17;

    [Fact]
    public async Task Reads_every_kind_typed()
    {
        TestRowReader reader = await Row();

        Assert.True(ScalarRead<bool>.Read(reader, 0));
        Assert.Equal((short)-3, ScalarRead<short>.Read(reader, 1));
        Assert.Equal(41, ScalarRead<int>.Read(reader, 2));
        Assert.Equal(5_000_000_000L, ScalarRead<long>.Read(reader, 3));
        Assert.Equal(1.5f, ScalarRead<float>.Read(reader, 4));
        Assert.Equal(2.25d, ScalarRead<double>.Read(reader, 5));
        Assert.Equal(12.34m, ScalarRead<decimal>.Read(reader, 6));
        Assert.Equal("text", ScalarRead<string>.Read(reader, 7));
        Assert.Same(Blob, ScalarRead<byte[]>.Read(reader, 8));
        Assert.Equal(Token, ScalarRead<Guid>.Read(reader, 9));
        Assert.Equal(Day, ScalarRead<DateOnly>.Read(reader, 10));
        Assert.Equal(Clock, ScalarRead<TimeOnly>.Read(reader, 11));
        Assert.Equal(Stamp, ScalarRead<DateTime>.Read(reader, 12));
        Assert.Equal(Offset, ScalarRead<DateTimeOffset>.Read(reader, 13));
        Assert.Equal(Span, ScalarRead<TimeSpan>.Read(reader, 14));

        Assert.Equal(true, ScalarRead<bool?>.Read(reader, 0));
        Assert.Equal((short)-3, ScalarRead<short?>.Read(reader, 1));
        Assert.Equal(41, ScalarRead<int?>.Read(reader, 2));
        Assert.Equal(5_000_000_000L, ScalarRead<long?>.Read(reader, 3));
        Assert.Equal(1.5f, ScalarRead<float?>.Read(reader, 4));
        Assert.Equal(2.25d, ScalarRead<double?>.Read(reader, 5));
        Assert.Equal(12.34m, ScalarRead<decimal?>.Read(reader, 6));
        Assert.Equal(Token, ScalarRead<Guid?>.Read(reader, 9));
        Assert.Equal(Day, ScalarRead<DateOnly?>.Read(reader, 10));
        Assert.Equal(Clock, ScalarRead<TimeOnly?>.Read(reader, 11));
        Assert.Equal(Stamp, ScalarRead<DateTime?>.Read(reader, 12));
        Assert.Equal(Offset, ScalarRead<DateTimeOffset?>.Read(reader, 13));
        Assert.Equal(Span, ScalarRead<TimeSpan?>.Read(reader, 14));

        Assert.Null(ScalarRead<bool?>.Read(reader, Null));
        Assert.Null(ScalarRead<short?>.Read(reader, Null));
        Assert.Null(ScalarRead<int?>.Read(reader, Null));
        Assert.Null(ScalarRead<long?>.Read(reader, Null));
        Assert.Null(ScalarRead<float?>.Read(reader, Null));
        Assert.Null(ScalarRead<double?>.Read(reader, Null));
        Assert.Null(ScalarRead<decimal?>.Read(reader, Null));
        Assert.Null(ScalarRead<string>.Read(reader, Null));
        Assert.Null(ScalarRead<byte[]>.Read(reader, Null));
        Assert.Null(ScalarRead<Guid?>.Read(reader, Null));
        Assert.Null(ScalarRead<DateOnly?>.Read(reader, Null));
        Assert.Null(ScalarRead<TimeOnly?>.Read(reader, Null));
        Assert.Null(ScalarRead<DateTime?>.Read(reader, Null));
        Assert.Null(ScalarRead<DateTimeOffset?>.Read(reader, Null));
        Assert.Null(ScalarRead<TimeSpan?>.Read(reader, Null));

        Assert.Equal(Status.Silver, ScalarRead<Status>.Read(reader, Two));
        Assert.Equal(Status.Silver, ScalarRead<Status?>.Read(reader, Two));
        Assert.Null(ScalarRead<Status?>.Read(reader, Null));
        Assert.Equal(Small.One, ScalarRead<Small>.Read(reader, One));
        Assert.Equal(Small.One, ScalarRead<Small?>.Read(reader, One));
        Assert.Null(ScalarRead<Small?>.Read(reader, Null));
    }

    [Fact]
    public async Task An_enum_value_outside_its_underlying_type_throws_without_the_value()
    {
        TestRowReader reader = new(
            ["wide"],
            [
                [(short)300],
            ]
        );
        await reader.ReadAsync();

        InvalidOperationException plain = Assert.Throws<InvalidOperationException>(() => ScalarRead<Tiny>.Read(reader, 0));
        InvalidOperationException nullable = Assert.Throws<InvalidOperationException>(() => ScalarRead<Tiny?>.Read(reader, 0));

        Assert.Equal("The column holds a value outside the range of Tiny's underlying type Byte.", plain.Message);
        Assert.Equal(plain.Message, nullable.Message);
    }

    [Fact]
    public async Task A_type_the_model_does_not_map_is_refused_by_name()
    {
        TestRowReader reader = await Row();

        NotSupportedException exception = Assert.Throws<NotSupportedException>(() => ScalarRead<char>.Read(reader, 2));

        Assert.Equal("Char is not a scalar type a query reads.", exception.Message);
    }

    private static async Task<TestRowReader> Row()
    {
        TestRowReader reader = new(
            Names,
            [
                [
                    true,
                    (short)-3,
                    41,
                    5_000_000_000L,
                    1.5f,
                    2.25d,
                    12.34m,
                    "text",
                    Blob,
                    Token,
                    Day,
                    Clock,
                    Stamp,
                    Offset,
                    Span,
                    null,
                    2,
                    (short)1,
                ],
            ]
        );
        await reader.ReadAsync();
        return reader;
    }
}
