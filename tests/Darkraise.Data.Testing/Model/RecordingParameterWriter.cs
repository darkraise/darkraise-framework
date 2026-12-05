using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Model;

/// <summary>A parameter writer that records each value with its kind; a NULL is recorded as <c>(kind, null)</c>.</summary>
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

    public override void AddArray<T>(ReadOnlySpan<T> values) =>
        throw new NotSupportedException("The recording writer takes no arrays.");

    public void Clear()
    {
        written.Clear();
        untyped.Clear();
    }
}
