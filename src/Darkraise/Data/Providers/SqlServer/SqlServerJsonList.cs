using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.SqlServer;

/// <summary>
/// A list as one JSON text: an array of groups, each the array of the values <c>OPENJSON</c> reads in one type. The type
/// is the value's own, never the column's, so a long list matches what a list of placeholders does.
/// </summary>
/// <remarks>
/// A text above 4,000 characters and bytes above 8,000 are read as <c>max</c> types, because <c>OPENJSON</c> cuts a value
/// to its type without an error; the others are read in the type a placeholder has. A C# decimal has 29 digits at a scale
/// of 0 to 28, which no single SQL Server decimal holds: three do.
/// </remarks>
[Experimental("DRDATA001")]
internal sealed class SqlServerJsonList : PackedList
{
    private const int MaxInlineChars = 4000;
    private const int MaxInlineBytes = 8000;

    private static readonly SearchValues<char> Escaped = SearchValues.Create([
        .. Enumerable.Range(0, ' ').Select(code => (char)code),
        '"',
        '\\',
    ]);

    private readonly StringBuilder?[] groups = new StringBuilder?[3];

    /// <inheritdoc/>
    public override int Groups
    {
        get
        {
            int bits = 0;
            for (int i = 0; i < groups.Length; i++)
                bits |= groups[i] is null ? 0 : 1 << i;
            return bits;
        }
    }

    /// <inheritdoc/>
    public override string Text
    {
        get
        {
            var text = new StringBuilder("[");
            foreach (StringBuilder group in groups.OfType<StringBuilder>())
                text.Append(text.Length == 1 ? "[" : ",[").Append(group).Append(']');
            return text.Append(']').ToString();
        }
    }

    /// <summary>The paths and types of a packed list's groups, in the order <see cref="Text"/> writes them.</summary>
    public static IEnumerable<(string Path, string Type)> Reads(ScalarKind kind, int groups)
    {
        int index = 0;
        for (int rest = groups; rest != 0; rest &= rest - 1)
        {
            string path = "$[" + index++.ToString(CultureInfo.InvariantCulture) + "]";
            yield return (path, TypeOf(kind, BitOperations.TrailingZeroCount(rest)));
        }
    }

    private static string TypeOf(ScalarKind kind, int group) =>
        (kind, group) switch
        {
            (ScalarKind.String, 0) => "nvarchar(4000)",
            (ScalarKind.Bytes, 0) => "varbinary(8000)",
            (ScalarKind.Decimal, 0) => "decimal(38,9)",
            (ScalarKind.Decimal, 1) => "decimal(38,18)",
            (ScalarKind.Decimal, _) => "decimal(38,28)",
            _ => SqlServerTypeNames.Written(kind),
        };

    public override void Add(bool value) => Append(value ? "1" : "0");

    public override void Add(short value) => Append(value.ToString(CultureInfo.InvariantCulture));

    public override void Add(int value) => Append(value.ToString(CultureInfo.InvariantCulture));

    public override void Add(long value) => Append(value.ToString(CultureInfo.InvariantCulture));

    public override void Add(float value) =>
        AppendReal(value == 0 || float.IsNormal(value), value.ToString("R", CultureInfo.InvariantCulture));

    public override void Add(double value) =>
        AppendReal(value == 0 || double.IsNormal(value), value.ToString("R", CultureInfo.InvariantCulture));

    public override void Add(decimal value) =>
        Quote(
            value.ToString(CultureInfo.InvariantCulture),
            value.Scale switch
            {
                <= 9 => 0,
                <= 18 => 1,
                _ => 2,
            }
        );

    public override void Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Quote(value, value.Length > MaxInlineChars ? 1 : 0);
    }

    public override void Add(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Quote(Convert.ToBase64String(value), value.Length > MaxInlineBytes ? 1 : 0);
    }

    public override void Add(Guid value) => Quote(value.ToString());

    public override void Add(DateOnly value) => Quote(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    public override void Add(TimeOnly value) => Quote(value.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture));

    public override void Add(TimeSpan value)
    {
        if (value < TimeSpan.Zero || value.Ticks >= TimeSpan.TicksPerDay)
        {
            throw new ArgumentException(
                "SQL Server sends a TimeSpan as time(7), which holds only values from 00:00:00 up to, but not including, one day.",
                nameof(value)
            );
        }

        Add(TimeOnly.FromTimeSpan(value));
    }

    public override void Add(DateTime value) =>
        Quote(value.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture));

    public override void Add(DateTimeOffset value) =>
        Quote(value.ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture));

    public override void AddNull(ScalarKind kind) => throw new UnreachableException("A list is packed without its nulls.");

    public override void AddNull() => throw new UnreachableException("A list is packed without its nulls.");

    public override void AddArray<T>(ReadOnlySpan<T> values) => throw new UnreachableException("A list holds scalars.");

    // The server reads a subnormal number's text as 0, which would match a row that holds 0.
    private void AppendReal(bool holds, string text)
    {
        if (!holds)
        {
            throw new NotSupportedException(
                "A list Contains too long for a parameter per value cannot send a floating-point value that is not a number, "
                    + "infinite or subnormal to SQL Server; split the list."
            );
        }

        Quote(text);
    }

    private void Append(string text) => Next(0).Append(text);

    private void Quote(string text, int group = 0)
    {
        StringBuilder json = Next(group).Append('"');
        ReadOnlySpan<char> rest = text;
        while (rest.IndexOfAny(Escaped) is >= 0 and int at)
        {
            json.Append(rest[..at]).Append(CultureInfo.InvariantCulture, $"\\u{(int)rest[at]:x4}");
            rest = rest[(at + 1)..];
        }

        json.Append(rest).Append('"');
    }

    private StringBuilder Next(int group)
    {
        if (groups[group] is { } values)
            return values.Append(',');
        return groups[group] = new StringBuilder();
    }
}
