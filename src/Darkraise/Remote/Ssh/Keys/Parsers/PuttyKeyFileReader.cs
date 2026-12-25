using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// Goes through a PuTTY key file line by line. LF, CR LF, CR or the end of the file ends a line, and a header is a name, a colon,
// a space and a value of any bytes. Each header is asked for by its name, in the order in which PuTTYgen writes them, so one that
// is missing, stands twice or stands elsewhere is refused. The spans it returns are parts of the file.
[Experimental("DRREMOTE001")]
internal ref struct PuttyKeyFileReader
{
    private const int MaxLineLength = 64;
    private const int MaxLineBytes = MaxLineLength / 4 * 3;

    // The platform's decoder passes over white space, which no line has.
    private static readonly SearchValues<byte> Base64Characters = SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/="u8
    );

    private ReadOnlySpan<byte> _rest;

    public PuttyKeyFileReader(ReadOnlySpan<byte> file) => _rest = file;

    // What the first line of every version starts with. The number of the version follows.
    public static ReadOnlySpan<byte> Prefix => "PuTTY-User-Key-File-"u8;

    // The version, 2 or 3, and the key algorithm behind it.
    public int ReadVersion(out ReadOnlySpan<byte> algorithm)
    {
        _ = TryReadLine(out ReadOnlySpan<byte> line);
        int colon = line.IndexOf(": "u8);
        if (!line.StartsWith(Prefix) || colon < 0)
        {
            throw KeyFileErrors.Malformed("The first line of the PuTTY key file does not name its version and its algorithm.");
        }

        ReadOnlySpan<byte> version = line[Prefix.Length..colon];
        algorithm = line[(colon + 2)..];
        if (version.SequenceEqual("2"u8))
        {
            return 2;
        }

        if (version.SequenceEqual("3"u8))
        {
            return 3;
        }

        if (version.IsEmpty || version[0] == '0' || version.ContainsAnyExceptInRange((byte)'0', (byte)'9'))
        {
            throw KeyFileErrors.Malformed("The version of the PuTTY key file is not a number.");
        }

        throw KeyFileErrors.Unsupported(
            "The version of the PuTTY key file",
            version,
            version.SequenceEqual("1"u8)
                ? "Only snapshots of PuTTY before 0.52 wrote it. Load the file in PuTTYgen and save it again."
                : "Load the file in PuTTYgen and save it again in version 3, which its parameters for saving key files offer."
        );
    }

    public ReadOnlySpan<byte> ReadHeader(string name)
    {
        return
            TryReadLine(out ReadOnlySpan<byte> line)
            && line.Length >= name.Length + 2
            && Ascii.Equals(line[..name.Length], name)
            && line[name.Length..].StartsWith(": "u8)
            ? line[(name.Length + 2)..]
            : throw KeyFileErrors.Malformed($"The PuTTY key file has no line {name} where one belongs.");
    }

    public uint ReadNumber(string name)
    {
        ReadOnlySpan<byte> digits = ReadHeader(name);
        return
            !digits.ContainsAnyExceptInRange((byte)'0', (byte)'9')
            && uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out uint number)
            ? number
            : throw KeyFileErrors.Malformed($"The {name} of the PuTTY key file is not a number of 32 bits.");
    }

    // Returns how many bytes stood there in hexadecimal digits. More than `bytes` takes are refused.
    public int ReadHex(string name, scoped Span<byte> bytes)
    {
        ReadOnlySpan<byte> digits = ReadHeader(name);
        return
            digits.Length <= 2 * bytes.Length
            && Convert.FromHexString(digits, bytes, out _, out int written) == OperationStatus.Done
            ? written
            : throw KeyFileErrors.Malformed($"The {name} of the PuTTY key file is too long or not hexadecimal.");
    }

    // A header with a count, and that many lines of base64, of which each stands for itself and the last alone may be padded.
    // The buffer is never larger than the rest of the file, whatever the count says.
    public SecretBuffer ReadLines(string name)
    {
        uint count = ReadNumber(name);
        var content = new SecretBuffer((int)Math.Min((long)count * MaxLineBytes, _rest.Length));
        int filled = 0;
        for (uint i = 0; i < count; i++)
        {
            if (
                !TryReadLine(out ReadOnlySpan<byte> line)
                || line.Length > MaxLineLength
                || line.ContainsAnyExcept(Base64Characters)
                || (i + 1 < count && line.Contains((byte)'='))
                || Base64.DecodeFromUtf8(line, content.Span[filled..], out _, out int written) != OperationStatus.Done
            )
            {
                content.Dispose();
                throw KeyFileErrors.Malformed($"The {name} of the PuTTY key file are not as many lines of base64 as they say.");
            }

            filled += written;
        }

        content.Shorten(filled);
        return content;
    }

    // False at the end of the file.
    private bool TryReadLine(out ReadOnlySpan<byte> line)
    {
        if (_rest.IsEmpty)
        {
            line = [];
            return false;
        }

        int end = _rest.IndexOfAny((byte)'\r', (byte)'\n');
        if (end < 0)
        {
            line = _rest;
            _rest = [];
            return true;
        }

        line = _rest[..end];
        _rest = _rest[(end + (_rest[end..].StartsWith("\r\n"u8) ? 2 : 1))..];
        return true;
    }
}
