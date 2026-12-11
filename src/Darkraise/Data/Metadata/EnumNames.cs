using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata;

/// <summary>The member names of an enum and their values, widened to <see cref="long"/>, for enums stored as text.</summary>
[Experimental("DRDATA001")]
internal sealed class EnumNames
{
    private readonly Dictionary<string, long> values;
    private readonly Dictionary<long, string> names;

    private EnumNames(Dictionary<string, long> values, Dictionary<long, string> names)
    {
        this.values = values;
        this.names = names;
    }

    public static EnumNames For(Type enumType)
    {
        ArgumentNullException.ThrowIfNull(enumType);
        string[] declared = Enum.GetNames(enumType);
        long[] widened = Widen(Enum.GetValuesAsUnderlyingType(enumType), enumType.GetEnumUnderlyingType());
        Dictionary<string, long> values = new(declared.Length, StringComparer.Ordinal);
        Dictionary<long, string> names = new(declared.Length);
        for (int i = 0; i < declared.Length; i++)
        {
            values[declared[i]] = widened[i];
            // Members sharing a value write the ordinally smallest name, whatever their declaration order.
            if (!names.TryGetValue(widened[i], out string? name) || string.CompareOrdinal(declared[i], name) < 0)
                names[widened[i]] = declared[i];
        }
        return new EnumNames(values, names);
    }

    public bool TryGetValue(string name, out long value) => values.TryGetValue(name, out value);

    public bool TryGetName(long value, [NotNullWhen(true)] out string? name) => names.TryGetValue(value, out name);

    /// <summary>The name a value written as <paramref name="name"/> is written back as, so an alias gives its value's name.</summary>
    public bool TryGetWrittenName(string name, [NotNullWhen(true)] out string? written)
    {
        written = null;
        return values.TryGetValue(name, out long value) && names.TryGetValue(value, out written);
    }

    public static bool IsFlags(Type enumType)
    {
        ArgumentNullException.ThrowIfNull(enumType);
        return enumType.IsDefined(typeof(FlagsAttribute), inherit: false);
    }

    // Enum.GetNames and Enum.GetValuesAsUnderlyingType list the members in the same order.
    private static long[] Widen(Array values, Type underlying) =>
        Type.GetTypeCode(underlying) switch
        {
            TypeCode.Byte => [.. ((byte[])values).Select(value => (long)value)],
            TypeCode.SByte => [.. ((sbyte[])values).Select(value => (long)value)],
            TypeCode.Int16 => [.. ((short[])values).Select(value => (long)value)],
            TypeCode.UInt16 => [.. ((ushort[])values).Select(value => (long)value)],
            TypeCode.Int32 => [.. ((int[])values).Select(value => (long)value)],
            TypeCode.UInt32 => [.. ((uint[])values).Select(value => (long)value)],
            TypeCode.Int64 => (long[])values,
            _ => throw new NotSupportedException($"An enum over {underlying.Name} cannot be stored as text."),
        };
}
