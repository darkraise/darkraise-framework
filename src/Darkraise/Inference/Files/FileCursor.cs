using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>Reads the header fields of a file with weights one after the other, all little-endian, and passes over the weights.</summary>
/// <param name="file">The file.</param>
/// <param name="position">Where to start.</param>
/// <param name="kind">What the file is, for the errors, such as <c>CTranslate2 model</c>.</param>
/// <param name="maxHeaderBytes">The most bytes that all fields together may have.</param>
internal sealed class FileCursor(MappedFile file, long position, string kind, long maxHeaderBytes)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private long _headerBytes;

    internal long Position { get; private set; } = position;

    internal long Left => file.Length - Position;

    internal byte ReadByte(string what) => Read(sizeof(byte), what)[0];

    internal ushort ReadUInt16(string what) => BinaryPrimitives.ReadUInt16LittleEndian(Read(sizeof(ushort), what));

    internal uint ReadUInt32(string what) => BinaryPrimitives.ReadUInt32LittleEndian(Read(sizeof(uint), what));

    internal ulong ReadUInt64(string what) => BinaryPrimitives.ReadUInt64LittleEndian(Read(sizeof(ulong), what));

    internal ReadOnlySpan<byte> Read(int length, string what)
    {
        long start = Position;
        Pass(length, what);
        return file.Slice(start, length);
    }

    /// <summary>Passes over a part of the header, which counts as if it had been read.</summary>
    internal void Pass(long length, string what)
    {
        Require(length, what);
        _headerBytes += length;
        if (_headerBytes > maxHeaderBytes)
            throw new InferenceLimitExceededException(
                $"The header of the {kind} is longer than the {maxHeaderBytes} bytes allowed."
            );
        Position += length;
    }

    /// <summary>Passes over the numbers of a weight.</summary>
    internal void Skip(long length, string what)
    {
        Require(length, what);
        Position += length;
    }

    internal MalformedFileException Damaged(string why, Exception? inner = null) => new($"The {kind} is damaged: {why}.", inner);

    internal string Text(ReadOnlySpan<byte> bytes, string what)
    {
        try
        {
            return Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException e)
        {
            throw Damaged($"{what} is not UTF-8", e);
        }
    }

    /// <summary>A text of a file as an error may show it: short, and without control characters.</summary>
    internal static string Quote(string text)
    {
        const int longest = 80;
        string shown = text.Length > longest ? text[..longest] + "…" : text;
        return $"'{string.Create(shown.Length, shown, static (span, s) =>
        {
            for (int i = 0; i < span.Length; i++)
                span[i] = char.IsControl(s[i]) ? '?' : s[i];
        })}'";
    }

    private void Require(long length, string what)
    {
        if (length > Left)
            throw Damaged($"{what} needs {length} bytes at byte {Position}, and {Left} are left");
    }
}
