using Darkraise.Data.Drivers;
using Darkraise.Data.Query;

namespace Darkraise.Tests.Data.Query;

public sealed class RawHoleTests
{
    private const string Source = "Hole 0 of the SQL text";

    public enum Shelf : short
    {
        Top = 3,
    }

    [Theory]
    [InlineData("int")]
    [InlineData("long")]
    [InlineData("string")]
    [InlineData("Guid")]
    [InlineData("DateOnly")]
    [InlineData("decimal")]
    [InlineData("enum")]
    [InlineData("bool")]
    public void Scalar_holes_typed_by_value(string name)
    {
        Guid id = Guid.Parse("6f1c1f5e-0b8e-4f53-9d0e-2f4b8f4c2a11");
        (object value, ScalarKind kind, object written) = name switch
        {
            "int" => (7, ScalarKind.Int32, 7),
            "long" => (7L, ScalarKind.Int64, 7L),
            "string" => ("a", ScalarKind.String, "a"),
            "Guid" => (id, ScalarKind.Guid, id),
            "DateOnly" => (new DateOnly(2026, 12, 5), ScalarKind.DateOnly, new DateOnly(2026, 12, 5)),
            "decimal" => (1.5m, ScalarKind.Decimal, 1.5m),
            "enum" => (Shelf.Top, ScalarKind.Int16, (short)3),
            _ => ((object)true, ScalarKind.Boolean, (object)true),
        };
        ParameterPlan plan = ParameterPlan.ForRawHole(0, value.GetType(), Source);
        var writer = new Writer();

        plan.Check([value], sensitive: false);
        plan.Write(writer, [value], sensitive: false);

        Assert.True(plan.IsRawHole);
        Assert.Equal(kind, plan.Kind);
        Assert.Equal("", plan.StoreType);
        Assert.Null(plan.ColumnKind);
        Assert.Equal([(kind, written)], writer.Scalars);
        Assert.Equal(0, writer.UntypedNulls);
    }

    [Fact]
    public void Null_hole_is_untyped()
    {
        ParameterPlan plan = ParameterPlan.ForRawHole(0, typeof(object), Source);
        var writer = new Writer();

        plan.Check([null], sensitive: false);
        plan.Write(writer, [null], sensitive: false);

        Assert.Equal(1, writer.UntypedNulls);
        Assert.Empty(writer.Scalars);
        Assert.Empty(writer.Arrays);
    }

    [Fact]
    public void Array_hole_keeps_nulls()
    {
        var writer = new Writer();

        foreach (
            object array in new object[]
            {
                new int?[] { 1, null, 3 },
                new string?[] { "a", null },
                new[] { 4, 5 },
                new[] { Shelf.Top },
            }
        )
        {
            ParameterPlan plan = ParameterPlan.ForRawHole(0, array.GetType(), Source);
            Assert.True(plan.IsCollection);
            Assert.True(plan.KeepsNullElements);
            plan.Check([array], sensitive: false);
            plan.Write(writer, [array], sensitive: false);
        }

        Assert.Equal(4, writer.Arrays.Count);
        Assert.Equal(typeof(int?), writer.Arrays[0].Element);
        Assert.Equal([1, null, 3], writer.Arrays[0].Values);
        Assert.Equal(typeof(string), writer.Arrays[1].Element);
        Assert.Equal(["a", null], writer.Arrays[1].Values);
        Assert.Equal(typeof(int?), writer.Arrays[2].Element);
        Assert.Equal([4, 5], writer.Arrays[2].Values);
        Assert.Equal(typeof(short?), writer.Arrays[3].Element);
        Assert.Equal([(short)3], writer.Arrays[3].Values);
        Assert.Empty(writer.Scalars);
    }

    [Theory]
    [InlineData("List<int>")]
    [InlineData("object")]
    [InlineData("Local DateTime")]
    [InlineData("Local DateTime element")]
    [InlineData("Utc and Unspecified elements")]
    public void Refusals_before_io(string name)
    {
        var utc = new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc);
        var unspecified = new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Unspecified);
        var local = new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Local);
        const string unsupported =
            ", which is not a supported parameter type; pass a scalar, an enum or an array of them (a List<T> as .ToArray()).";

        if (name == "List<int>")
        {
            NotSupportedException listError = Assert.Throws<NotSupportedException>(() =>
                ParameterPlan.ForRawHole(0, typeof(List<int>), Source)
            );
            Assert.Equal(Source + " is a List<Int32>" + unsupported, listError.Message);
            return;
        }

        object value = name switch
        {
            "object" => new object(),
            "Local DateTime" => local,
            "Local DateTime element" => new DateTime?[] { utc, local },
            _ => new[] { utc, unspecified },
        };
        ParameterPlan plan = ParameterPlan.ForRawHole(0, value.GetType(), Source);

        Exception error = Assert.ThrowsAny<Exception>(() => plan.Check([value], sensitive: false));

        string expected = name switch
        {
            "object" => Source + " is a Object" + unsupported,
            "Utc and Unspecified elements" => Source
                + ": the array mixes DateTime values of Kind Utc and Unspecified, which are different store types; give every element the same Kind.",
            _ => Source
                + ": a DateTime of Kind Local cannot be sent; convert it with ToUniversalTime() or give it Kind Unspecified.",
        };
        Assert.Equal(expected, error.Message);
        Assert.IsType(name == "object" ? typeof(NotSupportedException) : typeof(ArgumentException), error);
    }

    private sealed class Writer : ParameterWriter
    {
        public List<(ScalarKind Kind, object Value)> Scalars { get; } = [];

        public List<(Type Element, object?[] Values)> Arrays { get; } = [];

        public int UntypedNulls { get; private set; }

        public override void Add(bool value) => Scalars.Add((ScalarKind.Boolean, value));

        public override void Add(short value) => Scalars.Add((ScalarKind.Int16, value));

        public override void Add(int value) => Scalars.Add((ScalarKind.Int32, value));

        public override void Add(long value) => Scalars.Add((ScalarKind.Int64, value));

        public override void Add(float value) => Scalars.Add((ScalarKind.Single, value));

        public override void Add(double value) => Scalars.Add((ScalarKind.Double, value));

        public override void Add(decimal value) => Scalars.Add((ScalarKind.Decimal, value));

        public override void Add(string value) => Scalars.Add((ScalarKind.String, value));

        public override void Add(byte[] value) => Scalars.Add((ScalarKind.Bytes, value));

        public override void Add(Guid value) => Scalars.Add((ScalarKind.Guid, value));

        public override void Add(DateOnly value) => Scalars.Add((ScalarKind.DateOnly, value));

        public override void Add(TimeOnly value) => Scalars.Add((ScalarKind.TimeOnly, value));

        public override void Add(DateTime value) => Scalars.Add((ScalarKind.DateTime, value));

        public override void Add(DateTimeOffset value) => Scalars.Add((ScalarKind.DateTimeOffset, value));

        public override void Add(TimeSpan value) => Scalars.Add((ScalarKind.TimeSpan, value));

        public override void AddNull(ScalarKind kind) => throw new InvalidOperationException("A raw hole's NULL is untyped.");

        public override void AddNull() => UntypedNulls++;

        public override void AddArray<T>(ReadOnlySpan<T> values)
        {
            object?[] boxed = new object?[values.Length];
            for (int i = 0; i < values.Length; i++)
                boxed[i] = values[i];
            Arrays.Add((typeof(T), boxed));
        }
    }
}
