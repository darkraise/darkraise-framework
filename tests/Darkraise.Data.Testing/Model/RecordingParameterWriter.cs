using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Model;

/// <summary>
/// A parameter writer that records each value with its kind; a NULL is recorded as <c>(kind, null)</c>, an array as
/// <c>(element kind, copy of the elements)</c>.
/// </summary>
public sealed class RecordingParameterWriter : ParameterWriter
{
    private readonly List<(ScalarKind Kind, object? Value)> written = [];

    private readonly List<int> untyped = [];

    public IReadOnlyList<(ScalarKind Kind, object? Value)> Written => written;

    /// <summary>The positions in <see cref="Written"/> before which an untyped NULL was written.</summary>
    public IReadOnlyList<int> Untyped => untyped;

    public override void Add(bool value) => written.Add((ScalarKind.Boolean, value));

    public override void Add(short value) => written.Add((ScalarKind.Int16, value));

    public override void Add(int value) => written.Add((ScalarKind.Int32, value));

    public override void Add(long value) => written.Add((ScalarKind.Int64, value));

    public override void Add(float value) => written.Add((ScalarKind.Single, value));

    public override void Add(double value) => written.Add((ScalarKind.Double, value));

    public override void Add(decimal value) => written.Add((ScalarKind.Decimal, value));

    public override void Add(string value) => written.Add((ScalarKind.String, value));

    public override void Add(byte[] value) => written.Add((ScalarKind.Bytes, value));

    public override void Add(Guid value) => written.Add((ScalarKind.Guid, value));

    public override void Add(DateOnly value) => written.Add((ScalarKind.DateOnly, value));

    public override void Add(TimeOnly value) => written.Add((ScalarKind.TimeOnly, value));

    public override void Add(DateTime value) => written.Add((ScalarKind.DateTime, value));

    public override void Add(DateTimeOffset value) => written.Add((ScalarKind.DateTimeOffset, value));

    public override void Add(TimeSpan value) => written.Add((ScalarKind.TimeSpan, value));

    public override void AddNull(ScalarKind kind) => written.Add((kind, null));

    /// <summary>Records an untyped NULL by its position in <see cref="Written"/>.</summary>
    public override void AddNull() => untyped.Add(written.Count);

    /// <summary>Records an array as its element kind and a copy of its elements.</summary>
    public override void AddArray<T>(ReadOnlySpan<T> values) => written.Add((ElementKind(typeof(T)), values.ToArray()));

    private static ScalarKind ElementKind(Type type) =>
        (Nullable.GetUnderlyingType(type) ?? type) switch
        {
            Type t when t == typeof(bool) => ScalarKind.Boolean,
            Type t when t == typeof(short) => ScalarKind.Int16,
            Type t when t == typeof(int) => ScalarKind.Int32,
            Type t when t == typeof(long) => ScalarKind.Int64,
            Type t when t == typeof(float) => ScalarKind.Single,
            Type t when t == typeof(double) => ScalarKind.Double,
            Type t when t == typeof(decimal) => ScalarKind.Decimal,
            Type t when t == typeof(string) => ScalarKind.String,
            Type t when t == typeof(byte[]) => ScalarKind.Bytes,
            Type t when t == typeof(Guid) => ScalarKind.Guid,
            Type t when t == typeof(DateOnly) => ScalarKind.DateOnly,
            Type t when t == typeof(TimeOnly) => ScalarKind.TimeOnly,
            Type t when t == typeof(DateTime) => ScalarKind.DateTime,
            Type t when t == typeof(DateTimeOffset) => ScalarKind.DateTimeOffset,
            Type t when t == typeof(TimeSpan) => ScalarKind.TimeSpan,
            _ => throw new NotSupportedException($"The recording writer takes no array of {type.Name}."),
        };

    public void Clear()
    {
        written.Clear();
        untyped.Clear();
    }
}
