using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Model;

/// <summary>A parameter writer that only counts what it is given, allocating nothing.</summary>
public sealed class CountingParameterWriter : ParameterWriter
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
