using System.Buffers;
using System.Text;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web;

/// <summary>
/// What a form sends as bytes, in one of its three encodings (HTML §4.10.22.6 to 8) and byte for byte as Chrome writes it.
/// Past the limit nothing more is written.
/// </summary>
internal sealed class FormSubmissionBody(Encoding encoding, int maxBytes)
{
    // Characters encoded at a time: a text may be as large as a page may make it.
    private const int PieceLength = 4096;

    // Chrome's, whose 64 characters each stand for six random bits.
    private const string BoundaryCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789AB";

    private static readonly SearchValues<char> LineBreaks = SearchValues.Create("\r\n");

    private readonly ArrayBufferWriter<byte> _bytes = new();
    private readonly Encoder _encoder = encoding.GetEncoder();
    private readonly byte[] _piece = new byte[encoding.GetMaxByteCount(PieceLength)];

    internal bool IsTooLarge { get; private set; }

    internal ReadOnlyMemory<byte> Bytes => _bytes.WrittenMemory;

    internal static string NewBoundary(Action<Span<byte>> fillRandom)
    {
        Span<byte> random = stackalloc byte[16];
        fillRandom(random);
        var boundary = new StringBuilder("----WebKitFormBoundary");
        foreach (byte b in random)
            boundary.Append(BoundaryCharacters[b & 63]);
        return boundary.ToString();
    }

    // application/x-www-form-urlencoded: of a file its name.
    internal void WriteUrlEncoded(IReadOnlyList<FormEntry> entries)
    {
        for (int i = 0; i < entries.Count && !IsTooLarge; i++)
        {
            Heap.Step();
            if (i > 0)
                Append("&"u8);
            WriteEscaped(CarriageReturns(entries[i].Name));
            Append("="u8);
            WriteEscaped(CarriageReturns(entries[i].Value));
        }
    }

    internal void WritePlainText(IReadOnlyList<FormEntry> entries)
    {
        for (int i = 0; i < entries.Count && !IsTooLarge; i++)
        {
            Heap.Step();
            Write(CarriageReturns(entries[i].Name));
            Append("="u8);
            Write(CarriageReturns(entries[i].Value));
            Append("\r\n"u8);
        }
    }

    internal void WriteMultipart(IReadOnlyList<FormEntry> entries, string boundary)
    {
        byte[] mark = Encoding.ASCII.GetBytes($"--{boundary}");
        for (int i = 0; i < entries.Count && !IsTooLarge; i++)
        {
            Heap.Step();
            (string name, string value, FormFile? file) = entries[i];
            Append(mark);
            Append("\r\nContent-Disposition: form-data; name=\""u8);
            Write(Quoted(CarriageReturns(name)));
            if (file is null)
            {
                Append("\"\r\n\r\n"u8);
                Write(CarriageReturns(value));
            }
            else
            {
                Append("\"; filename=\""u8);
                Write(Quoted(value));
                Append("\"\r\nContent-Type: "u8);
                Write(file.Type.Length == 0 ? "application/octet-stream" : file.Type);
                Append("\r\n\r\n"u8);
                Append(file.Bytes.Span);
            }
            Append("\r\n"u8);
        }
        Append(mark);
        Append("--\r\n"u8);
    }

    // As application/x-www-form-urlencoded writes a name or a value.
    internal void WriteEscaped(string text) => Write(text, escapes: true);

    private void Write(string text, bool escapes = false)
    {
        for (int at = 0; at < text.Length && !IsTooLarge; at += PieceLength)
        {
            Heap.Step(16);
            ReadOnlySpan<char> piece = text.AsSpan(at, Math.Min(PieceLength, text.Length - at));
            Span<byte> encoded = _piece.AsSpan(0, _encoder.GetBytes(piece, _piece, flush: at + piece.Length == text.Length));
            if (escapes)
                AppendEscaped(encoded);
            else
                Append(encoded);
        }
    }

    private void AppendEscaped(ReadOnlySpan<byte> bytes)
    {
        Span<byte> escaped = stackalloc byte[3];
        escaped[0] = (byte)'%';
        while (!bytes.IsEmpty && !IsTooLarge)
        {
            int plain = 0;
            while (plain < bytes.Length && IsPlain(bytes[plain]))
                plain++;
            Append(bytes[..plain]);
            if (plain == bytes.Length)
                return;
            byte b = bytes[plain];
            bytes = bytes[(plain + 1)..];
            if (b == ' ')
            {
                Append("+"u8);
                continue;
            }
            escaped[1] = (byte)"0123456789ABCDEF"[b >> 4];
            escaped[2] = (byte)"0123456789ABCDEF"[b & 15];
            Append(escaped);
        }
    }

    private static bool IsPlain(byte b) =>
        char.IsAsciiLetterOrDigit((char)b) || b is (byte)'*' or (byte)'-' or (byte)'.' or (byte)'_';

    private void Append(ReadOnlySpan<byte> bytes)
    {
        if (IsTooLarge || bytes.Length > maxBytes - _bytes.WrittenCount)
        {
            IsTooLarge = true;
            return;
        }
        Heap.Allocate(bytes.Length);
        _bytes.Write(bytes);
    }

    // Every line break of a name or a value is sent as CR LF.
    private static string CarriageReturns(string text)
    {
        if (!text.AsSpan().ContainsAny(LineBreaks))
            return text;
        Heap.Allocate(2 * Heap.StringBytes(text.Length));
        return FormFieldState.LineFeeds(text).Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    private static string Quoted(string name) =>
        name.Replace("\r", "%0D", StringComparison.Ordinal)
            .Replace("\n", "%0A", StringComparison.Ordinal)
            .Replace("\"", "%22", StringComparison.Ordinal);
}
