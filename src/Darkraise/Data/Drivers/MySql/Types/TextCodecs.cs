using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql.Types;

// The values of text-protocol rows (spec §3.6), read by COM_QUERY statements: every field is its value's text, in the
// session's utf8mb4. Strings are strict UTF-8 both ways.
[Experimental("DRDATA001")]
internal static class TextCodecs
{
    internal static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // False when the value lies outside long's range; an unsigned column's text is read as ulong first.
    public static bool TryReadInt64(ReadOnlySpan<byte> data, bool unsigned, out long value)
    {
        if (unsigned)
        {
            if (!Utf8Parser.TryParse(data, out ulong wide, out int read) || read != data.Length)
            {
                throw Malformed("an integer");
            }

            value = (long)wide;
            return wide <= long.MaxValue;
        }

        if (!Utf8Parser.TryParse(data, out value, out int consumed) || consumed != data.Length)
        {
            throw Malformed("an integer");
        }

        return true;
    }

    public static string ReadString(ReadOnlySpan<byte> data)
    {
        try
        {
            return StrictUtf8.GetString(data);
        }
        catch (ArgumentException)
        {
            throw new DatabaseProtocolException("The server sent a string value that is not valid UTF-8.");
        }
    }

    // The UTF-8 bytes of a parameter or a statement; a lone surrogate throws before anything is written.
    public static byte[] Encode(string value, string what)
    {
        try
        {
            return StrictUtf8.GetBytes(value);
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException($"{what} is not valid UTF-16 text (it holds a lone surrogate).", nameof(value));
        }
    }

    private static DatabaseProtocolException Malformed(string what) =>
        new($"The server sent a text-protocol value that is not {what}.");

    // The column types whose values are text the String getter reads: the character types and TEXT (a BLOB type with a
    // non-binary collation), ENUM, SET and JSON.
    public static bool IsString(ColumnDefinition column) =>
        column.Type == ColumnTypes.Json
        || (
            column.CharacterSet != BinaryCodecs.BinaryCharacterSet
            && column.Type
                is ColumnTypes.VarChar
                    or ColumnTypes.VarString
                    or ColumnTypes.String
                    or ColumnTypes.TinyBlob
                    or ColumnTypes.MediumBlob
                    or ColumnTypes.LongBlob
                    or ColumnTypes.Blob
                    or ColumnTypes.Enum
                    or ColumnTypes.Set
        );
}
