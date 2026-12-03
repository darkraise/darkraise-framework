using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>
/// One value of a column kind, or the null of a kind, held without boxing: value kinds in a 16-byte payload, a
/// <see cref="string"/> or <see cref="byte"/> array by reference. Equality follows each type's own <c>Equals</c>, except
/// a byte array, compared by content; a null equals only the null of the same kind.
/// </summary>
[Experimental("DRDATA001")]
internal readonly struct ScalarValue : IEquatable<ScalarValue>
{
    private readonly Payload payload;
    private readonly object? reference;
    private readonly bool hasValue;

    private ScalarValue(ScalarKind kind, Payload payload, object? reference, bool hasValue)
    {
        Kind = kind;
        this.payload = payload;
        this.reference = reference;
        this.hasValue = hasValue;
    }

    public ScalarKind Kind { get; }

    public bool IsNull => !hasValue;

    public static ScalarValue Null(ScalarKind kind) => new(kind, default, null, hasValue: false);

    public static ScalarValue From(bool value) => Of(ScalarKind.Boolean, value);

    public static ScalarValue From(short value) => Of(ScalarKind.Int16, value);

    public static ScalarValue From(int value) => Of(ScalarKind.Int32, value);

    public static ScalarValue From(long value) => Of(ScalarKind.Int64, value);

    public static ScalarValue From(float value) => Of(ScalarKind.Single, value);

    public static ScalarValue From(double value) => Of(ScalarKind.Double, value);

    public static ScalarValue From(decimal value) => Of(ScalarKind.Decimal, value);

    /// <summary>The value, or the null of <see cref="ScalarKind.String"/> for null.</summary>
    public static ScalarValue From(string? value) =>
        value is null ? Null(ScalarKind.String) : new(ScalarKind.String, default, value, hasValue: true);

    /// <summary>The array itself, not a copy, or the null of <see cref="ScalarKind.Bytes"/> for null.</summary>
    public static ScalarValue From(byte[]? value) =>
        value is null ? Null(ScalarKind.Bytes) : new(ScalarKind.Bytes, default, value, hasValue: true);

    public static ScalarValue From(Guid value) => Of(ScalarKind.Guid, value);

    public static ScalarValue From(DateOnly value) => Of(ScalarKind.DateOnly, value);

    public static ScalarValue From(TimeOnly value) => Of(ScalarKind.TimeOnly, value);

    public static ScalarValue From(DateTime value) => Of(ScalarKind.DateTime, value);

    public static ScalarValue From(DateTimeOffset value) => Of(ScalarKind.DateTimeOffset, value);

    public static ScalarValue From(TimeSpan value) => Of(ScalarKind.TimeSpan, value);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public bool AsBoolean() => Get<bool>(ScalarKind.Boolean);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public short AsInt16() => Get<short>(ScalarKind.Int16);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public int AsInt32() => Get<int>(ScalarKind.Int32);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public long AsInt64() => Get<long>(ScalarKind.Int64);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public float AsSingle() => Get<float>(ScalarKind.Single);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public double AsDouble() => Get<double>(ScalarKind.Double);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public decimal AsDecimal() => Get<decimal>(ScalarKind.Decimal);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public string AsString() => (string)Reference(ScalarKind.String);

    /// <summary>The array the value holds, not a copy.</summary>
    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public byte[] AsBytes() => (byte[])Reference(ScalarKind.Bytes);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public Guid AsGuid() => Get<Guid>(ScalarKind.Guid);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public DateOnly AsDateOnly() => Get<DateOnly>(ScalarKind.DateOnly);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public TimeOnly AsTimeOnly() => Get<TimeOnly>(ScalarKind.TimeOnly);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public DateTime AsDateTime() => Get<DateTime>(ScalarKind.DateTime);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public DateTimeOffset AsDateTimeOffset() => Get<DateTimeOffset>(ScalarKind.DateTimeOffset);

    /// <exception cref="InvalidOperationException">The value is null or of another kind.</exception>
    public TimeSpan AsTimeSpan() => Get<TimeSpan>(ScalarKind.TimeSpan);

    /// <summary>Reads the column at <paramref name="ordinal"/> of the reader's current row as a value of <paramref name="kind"/>.</summary>
    public static ScalarValue Read(RowReader reader, int ordinal, ScalarKind kind)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (reader.IsNull(ordinal))
            return Null(kind);
        return kind switch
        {
            ScalarKind.Boolean => From(reader.GetBoolean(ordinal)),
            ScalarKind.Int16 => From(reader.GetInt16(ordinal)),
            ScalarKind.Int32 => From(reader.GetInt32(ordinal)),
            ScalarKind.Int64 => From(reader.GetInt64(ordinal)),
            ScalarKind.Single => From(reader.GetSingle(ordinal)),
            ScalarKind.Double => From(reader.GetDouble(ordinal)),
            ScalarKind.Decimal => From(reader.GetDecimal(ordinal)),
            ScalarKind.String => From(reader.GetString(ordinal)),
            ScalarKind.Bytes => From(reader.GetBytes(ordinal)),
            ScalarKind.Guid => From(reader.GetGuid(ordinal)),
            ScalarKind.DateOnly => From(reader.GetDateOnly(ordinal)),
            ScalarKind.TimeOnly => From(reader.GetTimeOnly(ordinal)),
            ScalarKind.DateTime => From(reader.GetDateTime(ordinal)),
            ScalarKind.DateTimeOffset => From(reader.GetDateTimeOffset(ordinal)),
            _ => From(reader.GetTimeSpan(ordinal)),
        };
    }

    private const int MaxQuotedChars = 256;

    /// <summary>
    /// The value as invariant text for a message that may quote it: <c>NULL</c>, a number, or a quoted string escaped and
    /// capped as the command log quotes it.
    /// </summary>
    public string ToInvariantText()
    {
        if (!hasValue)
            return "NULL";
        return Kind switch
        {
            ScalarKind.Boolean => AsBoolean() ? "true" : "false",
            ScalarKind.Int16 => AsInt16().ToString(CultureInfo.InvariantCulture),
            ScalarKind.Int32 => AsInt32().ToString(CultureInfo.InvariantCulture),
            ScalarKind.Int64 => AsInt64().ToString(CultureInfo.InvariantCulture),
            ScalarKind.Single => AsSingle().ToString(CultureInfo.InvariantCulture),
            ScalarKind.Double => AsDouble().ToString(CultureInfo.InvariantCulture),
            ScalarKind.Decimal => AsDecimal().ToString(CultureInfo.InvariantCulture),
            ScalarKind.String => Quoted(AsString()),
            ScalarKind.Bytes => $"<{AsBytes().Length} bytes>",
            ScalarKind.Guid => AsGuid().ToString(),
            ScalarKind.DateOnly => AsDateOnly().ToString("O", CultureInfo.InvariantCulture),
            ScalarKind.TimeOnly => AsTimeOnly().ToString("O", CultureInfo.InvariantCulture),
            ScalarKind.DateTime => AsDateTime().ToString("O", CultureInfo.InvariantCulture),
            ScalarKind.DateTimeOffset => AsDateTimeOffset().ToString("O", CultureInfo.InvariantCulture),
            _ => AsTimeSpan().ToString("c", CultureInfo.InvariantCulture),
        };
    }

    private static string Quoted(string value)
    {
        var text = new StringBuilder();
        LogText.AppendQuoted(text, value, MaxQuotedChars);
        return text.ToString();
    }

    /// <summary>Appends the value as a parameter of its kind, or a NULL of its kind.</summary>
    public void WriteTo(ParameterWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (!hasValue)
        {
            writer.AddNull(Kind);
            return;
        }

        switch (Kind)
        {
            case ScalarKind.Boolean:
                writer.Add(AsBoolean());
                break;
            case ScalarKind.Int16:
                writer.Add(AsInt16());
                break;
            case ScalarKind.Int32:
                writer.Add(AsInt32());
                break;
            case ScalarKind.Int64:
                writer.Add(AsInt64());
                break;
            case ScalarKind.Single:
                writer.Add(AsSingle());
                break;
            case ScalarKind.Double:
                writer.Add(AsDouble());
                break;
            case ScalarKind.Decimal:
                writer.Add(AsDecimal());
                break;
            case ScalarKind.String:
                writer.Add(AsString());
                break;
            case ScalarKind.Bytes:
                writer.Add(AsBytes());
                break;
            case ScalarKind.Guid:
                writer.Add(AsGuid());
                break;
            case ScalarKind.DateOnly:
                writer.Add(AsDateOnly());
                break;
            case ScalarKind.TimeOnly:
                writer.Add(AsTimeOnly());
                break;
            case ScalarKind.DateTime:
                writer.Add(AsDateTime());
                break;
            case ScalarKind.DateTimeOffset:
                writer.Add(AsDateTimeOffset());
                break;
            case ScalarKind.TimeSpan:
                writer.Add(AsTimeSpan());
                break;
        }
    }

    public bool Equals(ScalarValue other)
    {
        if (Kind != other.Kind || hasValue != other.hasValue)
            return false;
        if (!hasValue)
            return true;
        return Kind switch
        {
            ScalarKind.Boolean => Same<bool>(other),
            ScalarKind.Int16 => Same<short>(other),
            ScalarKind.Int32 => Same<int>(other),
            ScalarKind.Int64 => Same<long>(other),
            ScalarKind.Single => Same<float>(other),
            ScalarKind.Double => Same<double>(other),
            ScalarKind.Decimal => Same<decimal>(other),
            ScalarKind.String => string.Equals((string)reference!, (string)other.reference!, StringComparison.Ordinal),
            ScalarKind.Bytes => ((byte[])reference!).AsSpan().SequenceEqual((byte[])other.reference!),
            ScalarKind.Guid => Same<Guid>(other),
            ScalarKind.DateOnly => Same<DateOnly>(other),
            ScalarKind.TimeOnly => Same<TimeOnly>(other),
            ScalarKind.DateTime => Same<DateTime>(other),
            ScalarKind.DateTimeOffset => Same<DateTimeOffset>(other),
            ScalarKind.TimeSpan => Same<TimeSpan>(other),
            _ => false,
        };
    }

    public override bool Equals(object? obj) => obj is ScalarValue other && Equals(other);

    public override int GetHashCode()
    {
        if (!hasValue)
            return HashCode.Combine(Kind, false);
        int value = Kind switch
        {
            ScalarKind.Boolean => Hash<bool>(),
            ScalarKind.Int16 => Hash<short>(),
            ScalarKind.Int32 => Hash<int>(),
            ScalarKind.Int64 => Hash<long>(),
            ScalarKind.Single => Hash<float>(),
            ScalarKind.Double => Hash<double>(),
            ScalarKind.Decimal => Hash<decimal>(),
            ScalarKind.String => ((string)reference!).GetHashCode(StringComparison.Ordinal),
            ScalarKind.Bytes => ContentHash((byte[])reference!),
            ScalarKind.Guid => Hash<Guid>(),
            ScalarKind.DateOnly => Hash<DateOnly>(),
            ScalarKind.TimeOnly => Hash<TimeOnly>(),
            ScalarKind.DateTime => Hash<DateTime>(),
            ScalarKind.DateTimeOffset => Hash<DateTimeOffset>(),
            ScalarKind.TimeSpan => Hash<TimeSpan>(),
            _ => 0,
        };
        return HashCode.Combine(Kind, value);
    }

    public static bool operator ==(ScalarValue left, ScalarValue right) => left.Equals(right);

    public static bool operator !=(ScalarValue left, ScalarValue right) => !left.Equals(right);

    private static ScalarValue Of<T>(ScalarKind kind, T value)
        where T : unmanaged
    {
        Payload payload = default;
        Unsafe.As<Payload, T>(ref payload) = value;
        return new ScalarValue(kind, payload, null, hasValue: true);
    }

    private T Get<T>(ScalarKind kind)
        where T : unmanaged
    {
        Check(kind);
        return Unpack<T>();
    }

    private object Reference(ScalarKind kind)
    {
        Check(kind);
        return reference!;
    }

    // Names kinds only, never the value.
    private void Check(ScalarKind kind)
    {
        if (Kind != kind)
            throw new InvalidOperationException($"The value is of kind {Kind}, not {kind}.");
        if (!hasValue)
            throw new InvalidOperationException($"The value is the null of {Kind}.");
    }

    private T Unpack<T>()
        where T : unmanaged
    {
        Payload copy = payload;
        return Unsafe.As<Payload, T>(ref copy);
    }

    private bool Same<T>(ScalarValue other)
        where T : unmanaged, IEquatable<T> => Unpack<T>().Equals(other.Unpack<T>());

    private int Hash<T>()
        where T : unmanaged => Unpack<T>().GetHashCode();

    private static int ContentHash(byte[] bytes)
    {
        HashCode hash = default;
        hash.AddBytes(bytes);
        return hash.ToHashCode();
    }

    // 16 bytes: the size of decimal, Guid and DateTimeOffset, the largest value kinds.
    private struct Payload
    {
#pragma warning disable CS0169 // Read and written only through Unsafe.As.
        private long low;
        private long high;
#pragma warning restore CS0169
    }
}
