using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres.Types;

// text in both formats (the binary form is the UTF-8 bytes). Strict UTF-8 both ways; no message repeats the value or
// the decoder's own exception, whose message names the offending bytes.
[Experimental("DRDATA001")]
internal static class TextCodec
{
    public static bool Reads(uint oid) =>
        oid is TypeOids.Text or TypeOids.Varchar or TypeOids.Bpchar or TypeOids.Name or TypeOids.Unknown;

    // Checks the value before anything is written and returns its encoded length.
    public static int ByteCount(string value)
    {
        if (value.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("A string parameter contains U+0000, which PostgreSQL text cannot store.", nameof(value));
        }

        try
        {
            return BackendMessage.StrictUtf8.GetByteCount(value);
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException(
                "A string parameter is not valid UTF-16 text (it holds a lone surrogate).",
                nameof(value)
            );
        }
    }

    public static void Write(MessageWriter writer, string value, int byteCount) =>
        BackendMessage.StrictUtf8.GetBytes(value, writer.WriteBindValue(byteCount));

    public static string Read(ReadOnlySpan<byte> data)
    {
        try
        {
            return BackendMessage.StrictUtf8.GetString(data);
        }
        catch (DecoderFallbackException)
        {
            throw new DatabaseProtocolException("The server sent a text value that is not valid UTF-8.");
        }
    }
}
