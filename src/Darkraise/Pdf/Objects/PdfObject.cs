using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Pdf.Objects;

/// <summary>A value of a PDF file. Values never change, and may be used by many threads at once.</summary>
internal abstract class PdfObject
{
    /// <summary>The value itself, or what a reference stands for; <see cref="PdfNull"/> when that is missing.</summary>
    internal virtual PdfObject Resolved => this;

    /// <summary>A dictionary, or the one of a stream; null for anything else.</summary>
    protected static PdfDictionary? ToDictionary(PdfObject value) => value as PdfDictionary ?? (value as PdfStream)?.Dictionary;
}

internal sealed class PdfNull : PdfObject
{
    internal static readonly PdfNull Instance = new();

    private PdfNull() { }
}

internal sealed class PdfBoolean : PdfObject
{
    internal static readonly PdfBoolean True = new(true);
    internal static readonly PdfBoolean False = new(false);

    private PdfBoolean(bool value) => Value = value;

    internal bool Value { get; }
}

internal sealed class PdfNumber : PdfObject
{
    private static readonly PdfNumber[] Small = [.. Enumerable.Range(0, 256).Select(i => new PdfNumber(i, true))];

    private PdfNumber(double value, bool isInteger) => (Value, IsInteger) = (value, isInteger);

    internal double Value { get; }

    /// <summary>Whether it is written without a decimal point.</summary>
    internal bool IsInteger { get; }

    /// <summary>The number without its fraction, or the nearest there is.</summary>
    internal int ToInt32() => (int)Math.Clamp(Value, int.MinValue, int.MaxValue);

    internal long ToInt64() => Value >= long.MaxValue ? long.MaxValue : (long)Math.Max(Value, long.MinValue);

    internal static PdfNumber Create(double value, bool isInteger) =>
        isInteger && value is >= 0 and < 256 ? Small[(int)value] : new PdfNumber(value, isInteger);

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A string, which is bytes: its text depends on where it is used.</summary>
internal sealed class PdfString(byte[] bytes, bool isHex) : PdfObject
{
    internal ReadOnlySpan<byte> Bytes => bytes;

    /// <summary>Whether it is written in hexadecimal digits.</summary>
    internal bool IsHex => isHex;
}

/// <summary>A name, each byte of it a character.</summary>
internal sealed class PdfName(string value) : PdfObject
{
    internal string Value => value;

    public override string ToString() => value;
}

internal sealed class PdfArray(List<PdfObject> items) : PdfObject
{
    internal static readonly PdfArray Empty = new([]);

    internal int Count => items.Count;

    /// <summary>The item, or what it refers to.</summary>
    internal PdfObject this[int index] => (uint)index < (uint)items.Count ? items[index].Resolved : PdfNull.Instance;

    /// <summary>The item as a dictionary, which may be a stream's; null when it is none.</summary>
    internal PdfDictionary? GetDictionary(int index) => ToDictionary(this[index]);

    /// <summary>The items as they are written.</summary>
    internal ReadOnlyCollection<PdfObject> Items { get; } = items.AsReadOnly();
}

internal sealed class PdfDictionary(Dictionary<string, PdfObject> entries) : PdfObject
{
    internal static readonly PdfDictionary Empty = new([]);

    internal int Count => entries.Count;

    /// <summary>The entries as they are written.</summary>
    internal IReadOnlyDictionary<string, PdfObject> Entries => entries;

    /// <summary>The value of an entry, or what it refers to; <see cref="PdfNull"/> when there is none.</summary>
    internal PdfObject this[string key] => entries.TryGetValue(key, out PdfObject? value) ? value.Resolved : PdfNull.Instance;

    /// <summary>The value of an entry as it is written.</summary>
    internal PdfObject? GetWritten(string key) => entries.GetValueOrDefault(key);

    internal bool TryGet<T>(string key, [NotNullWhen(true)] out T? value)
        where T : PdfObject
    {
        value = this[key] as T;
        return value is not null;
    }

    internal PdfDictionary? GetDictionary(string key) => ToDictionary(this[key]);

    internal PdfArray? GetArray(string key) => this[key] as PdfArray;

    internal string? GetName(string key) => (this[key] as PdfName)?.Value;

    internal int GetInt32(string key, int otherwise = 0) => this[key] is PdfNumber number ? number.ToInt32() : otherwise;

    internal bool GetBoolean(string key, bool otherwise) => this[key] is PdfBoolean flag ? flag.Value : otherwise;
}

/// <summary>A reference to an indirect object, which is read when it is asked for.</summary>
/// <param name="file">The file it is in; null in one that is being written.</param>
/// <param name="number">The number of the object.</param>
/// <param name="generation">How often the number was given to another object.</param>
internal sealed class PdfReference(PdfFile? file, int number, int generation) : PdfObject
{
    internal int Number => number;

    internal int Generation => generation;

    /// <summary>Whether the file that has it has no such object, so that a new one may get the number.</summary>
    internal bool IsMissing => file is not null && !file.Has(number);

    internal bool IsOf(PdfFile other) => file == other;

    internal override PdfObject Resolved => file?.Load(number) ?? PdfNull.Instance;
}
