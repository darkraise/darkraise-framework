using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class ScalarValueTests
{
    public static TheoryData<ScalarKind> Kinds => new(Enum.GetValues<ScalarKind>());

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Round_trips(ScalarKind kind)
    {
        object edge = Edge(kind);
        ScalarValue value = From(kind, edge);
        Assert.Equal((kind, false), (value.Kind, value.IsNull));
        Assert.Equal(Exact(edge), Exact(Read(value, kind)));

        ScalarValue none = ScalarValue.Null(kind);
        Assert.Equal((kind, true), (none.Kind, none.IsNull));
        Assert.Throws<InvalidOperationException>(() => Read(none, kind));

        ScalarKind other = kind == ScalarKind.Int32 ? ScalarKind.Int64 : ScalarKind.Int32;
        Assert.Throws<InvalidOperationException>(() => Read(value, other));
    }

    [Fact]
    public void Equality()
    {
        Same(ScalarValue.From(1.0m), ScalarValue.From(1.00m));
        Same(
            ScalarValue.From(new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc)),
            ScalarValue.From(new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Unspecified))
        );
        Same(ScalarValue.From(double.NaN), ScalarValue.From(double.NaN));
        Same(ScalarValue.From(new byte[] { 1, 2 }), ScalarValue.From(new byte[] { 1, 2 }));
        Assert.NotEqual(ScalarValue.From(new byte[] { 1, 2 }), ScalarValue.From(new byte[] { 1, 3 }));
        Same(ScalarValue.From("é"), ScalarValue.From(new string('é', 1)));
        Assert.NotEqual(ScalarValue.From("a"), ScalarValue.From("A"));
        Same(ScalarValue.Null(ScalarKind.Int32), ScalarValue.Null(ScalarKind.Int32));
        Assert.True(ScalarValue.Null(ScalarKind.Int32) != ScalarValue.Null(ScalarKind.Int64));
        Assert.True(ScalarValue.Null(ScalarKind.Int32) != ScalarValue.From(0));
        Assert.True(ScalarValue.From(0) != ScalarValue.From(0L));
        Assert.Equal(ScalarValue.Null(ScalarKind.String), ScalarValue.From((string?)null));
        Assert.Equal(ScalarValue.Null(ScalarKind.Bytes), ScalarValue.From((byte[]?)null));

        CompositeKey first = new([ScalarValue.From(7), ScalarValue.From(new byte[] { 1, 2 }), ScalarValue.From(1.0m)]);
        CompositeKey second = new([ScalarValue.From(7), ScalarValue.From(new byte[] { 1, 2 }), ScalarValue.From(1.00m)]);
        CompositeKey third = new([ScalarValue.From(7), ScalarValue.From(new byte[] { 1, 2 }), ScalarValue.From(2m)]);
        Assert.True(first == second);
        Assert.True(first != third);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.Equal((3, ScalarValue.From(7)), (first.Count, first[0]));
        Dictionary<CompositeKey, int> keys = new() { [first] = 1, [third] = 3 };
        Assert.Equal(1, keys[second]);
        Assert.Equal(2, keys.Count);
    }

    private static void Same(ScalarValue left, ScalarValue right)
    {
        Assert.True(left == right);
        Assert.False(left != right);
        Assert.True(left.Equals((object)right));
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
    }

    private static object Edge(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => true,
            ScalarKind.Int16 => short.MinValue,
            ScalarKind.Int32 => int.MinValue,
            ScalarKind.Int64 => long.MaxValue,
            ScalarKind.Single => float.Epsilon,
            ScalarKind.Double => -double.MaxValue,
            ScalarKind.Decimal => decimal.MaxValue,
            ScalarKind.String => "é",
            ScalarKind.Bytes => new byte[] { 0, 255 },
            ScalarKind.Guid => new Guid([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]),
            ScalarKind.DateOnly => DateOnly.MaxValue,
            ScalarKind.TimeOnly => TimeOnly.MaxValue,
            ScalarKind.DateTime => DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc),
            ScalarKind.DateTimeOffset => new DateTimeOffset(2026, 12, 2, 10, 30, 15, 123, TimeSpan.FromMinutes(330)),
            ScalarKind.TimeSpan => TimeSpan.MinValue,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private static ScalarValue From(ScalarKind kind, object value) =>
        kind switch
        {
            ScalarKind.Boolean => ScalarValue.From((bool)value),
            ScalarKind.Int16 => ScalarValue.From((short)value),
            ScalarKind.Int32 => ScalarValue.From((int)value),
            ScalarKind.Int64 => ScalarValue.From((long)value),
            ScalarKind.Single => ScalarValue.From((float)value),
            ScalarKind.Double => ScalarValue.From((double)value),
            ScalarKind.Decimal => ScalarValue.From((decimal)value),
            ScalarKind.String => ScalarValue.From((string)value),
            ScalarKind.Bytes => ScalarValue.From((byte[])value),
            ScalarKind.Guid => ScalarValue.From((Guid)value),
            ScalarKind.DateOnly => ScalarValue.From((DateOnly)value),
            ScalarKind.TimeOnly => ScalarValue.From((TimeOnly)value),
            ScalarKind.DateTime => ScalarValue.From((DateTime)value),
            ScalarKind.DateTimeOffset => ScalarValue.From((DateTimeOffset)value),
            ScalarKind.TimeSpan => ScalarValue.From((TimeSpan)value),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private static object Read(ScalarValue value, ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => value.AsBoolean(),
            ScalarKind.Int16 => value.AsInt16(),
            ScalarKind.Int32 => value.AsInt32(),
            ScalarKind.Int64 => value.AsInt64(),
            ScalarKind.Single => value.AsSingle(),
            ScalarKind.Double => value.AsDouble(),
            ScalarKind.Decimal => value.AsDecimal(),
            ScalarKind.String => value.AsString(),
            ScalarKind.Bytes => value.AsBytes(),
            ScalarKind.Guid => value.AsGuid(),
            ScalarKind.DateOnly => value.AsDateOnly(),
            ScalarKind.TimeOnly => value.AsTimeOnly(),
            ScalarKind.DateTime => value.AsDateTime(),
            ScalarKind.DateTimeOffset => value.AsDateTimeOffset(),
            ScalarKind.TimeSpan => value.AsTimeSpan(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    // Every bit a value carries, so a round trip that drops a DateTime's Kind, an offset or a decimal's scale fails.
    private static string Exact(object value) =>
        value switch
        {
            float single => $"float {BitConverter.SingleToInt32Bits(single)}",
            double number => $"double {BitConverter.DoubleToInt64Bits(number)}",
            decimal money => $"decimal {string.Join(",", decimal.GetBits(money))}",
            byte[] bytes => $"bytes {Convert.ToHexString(bytes)}",
            DateTime time => $"DateTime {time.Ticks} {time.Kind}",
            DateTimeOffset time => $"DateTimeOffset {time.Ticks} {time.Offset}",
            _ => $"{value.GetType().Name} {value}",
        };
}
