using System.Buffers;
using System.Globalization;
using System.Text;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Security;

namespace Darkraise.Pdf.Writing;

/// <summary>Writes the values of PDF, and the operators of a page. Every token is followed by a blank.</summary>
internal sealed class SyntaxWriter
{
    private const string HexDigits = "0123456789ABCDEF";

    private readonly ArrayBufferWriter<byte> _bytes = new();

    internal int Length => _bytes.WrittenCount;

    internal ReadOnlyMemory<byte> Written => _bytes.WrittenMemory;

    internal void Clear() => _bytes.ResetWrittenCount();

    /// <summary>Writes characters below 256 as they are.</summary>
    internal SyntaxWriter Raw(ReadOnlySpan<char> text)
    {
        Encoding.Latin1.GetBytes(text, _bytes);
        return this;
    }

    internal SyntaxWriter Raw(ReadOnlySpan<byte> bytes)
    {
        _bytes.Write(bytes);
        return this;
    }

    /// <summary>Ends what a page's operator takes.</summary>
    internal SyntaxWriter Operator(string name) => Raw(name).Raw("\n");

    internal SyntaxWriter Integer(long value)
    {
        Span<byte> digits = _bytes.GetSpan(24);
        value.TryFormat(digits, out int length, default, CultureInfo.InvariantCulture);
        _bytes.Advance(length);
        return Raw(" ");
    }

    /// <summary>Writes a number with at most so many digits after its point, since PDF knows no exponents.</summary>
    internal SyntaxWriter Number(double value, string format = "0.#####")
    {
        const int MostDigits = 400;
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "PDF has only finite numbers.");
        Span<byte> digits = stackalloc byte[MostDigits];
        value.TryFormat(digits, out int length, format, CultureInfo.InvariantCulture);
        return Raw(digits[..length].SequenceEqual("-0"u8) ? "0"u8 : digits[..length]).Raw(" ");
    }

    internal SyntaxWriter Matrix(in Matrix3x2D m) =>
        Number(m.M11, "0.########")
            .Number(m.M21, "0.########")
            .Number(m.M12, "0.########")
            .Number(m.M22, "0.########")
            .Number(m.Tx)
            .Number(m.Ty);

    internal SyntaxWriter Name(string name)
    {
        Raw("/");
        foreach (char one in name)
        {
            if (one is > ' ' and <= '~' && !"()<>[]{}/%#".Contains(one))
                Raw([one]);
            else
                Raw(['#', HexDigits[one >> 4 & 15], HexDigits[one & 15]]);
        }

        return Raw(" ");
    }

    internal SyntaxWriter Hex(ReadOnlySpan<byte> bytes) => Raw("<").Raw(Convert.ToHexString(bytes)).Raw("> ");

    /// <summary>Writes a value. What it refers to stays a reference.</summary>
    /// <param name="value">The value.</param>
    /// <param name="cipher">What its strings are encrypted with.</param>
    /// <param name="keepsGenerations">Whether references name the generation they had.</param>
    internal SyntaxWriter Value(PdfObject value, PdfCipher? cipher = null, bool keepsGenerations = true)
    {
        switch (value)
        {
            case PdfBoolean flag:
                return Raw(flag.Value ? "true " : "false ");
            case PdfNumber { IsInteger: true } number:
                return Number(number.Value, "0");
            case PdfNumber number:
                return Number(number.Value, "0.##########");
            case PdfName name:
                return Name(name.Value);
            case PdfString text:
                return cipher is null && !text.IsHex
                    ? Literal(text.Bytes)
                    : Hex(cipher is null ? text.Bytes : cipher.Encrypt(text.Bytes));
            case PdfReference { IsMissing: true }:
                return Raw("null ");
            case PdfReference reference:
                return Integer(reference.Number).Integer(keepsGenerations ? reference.Generation : 0).Raw("R ");
            case PdfArray array:
                Raw("[");
                foreach (PdfObject item in array.Items)
                    Value(item, cipher, keepsGenerations);
                return Raw("] ");
            case PdfDictionary dictionary:
                Raw("<<");
                foreach ((string key, PdfObject entry) in dictionary.Entries)
                    Name(key).Value(entry, cipher, keepsGenerations);
                return Raw(">> ");
            case PdfStream:
                throw new InvalidOperationException("A stream is an object of its own.");
            default:
                return Raw("null ");
        }
    }

    private SyntaxWriter Literal(ReadOnlySpan<byte> bytes)
    {
        Raw("(");
        foreach (byte one in bytes)
        {
            if (one is (byte)'(' or (byte)')' or (byte)'\\')
                Raw("\\"u8);
            if (one == '\r')
                Raw("\\r"u8);
            else
                Raw([one]);
        }

        return Raw(") ");
    }
}
