// Origin: https://github.com/fonttools/fonttools/blob/4.69.1/Lib/fontTools/t1Lib/__init__.py
// Version: fontTools 4.69.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Type1;

// The ways a Type1 font is stored: plain text with an encrypted part, as bytes or as hexadecimal digits (PFA, and what
// PDF embeds), or the same cut into segments (PFB).
internal static class Type1Data
{
    private const int SegmentHeaderBytes = 6;
    private const byte SegmentMarker = 0x80;
    private const byte TextSegment = 1;
    private const byte BinarySegment = 2;
    private const byte EndSegment = 3;

    private const int PrivateKey = 55_665;
    private const int ProgramKey = 4_330;
    private const int PrivatePaddingBytes = 4;
    private const int BytesPerTokenCheck = 1_048_576;

    private static readonly SearchValues<byte> HexDigits = SearchValues.Create("0123456789ABCDEFabcdef"u8);

    // How many of the first bytes tell a Type1 font.
    public static int SignatureBytes => AdobeSignature.Length;

    private static ReadOnlySpan<byte> AdobeSignature => "%!PS-AdobeFont"u8;

    private static ReadOnlySpan<byte> PlainSignature => "%!FontType1"u8;

    public static bool IsType1(ReadOnlySpan<byte> start) =>
        IsSegmented(start) || start.StartsWith(AdobeSignature) || start.StartsWith(PlainSignature);

    // The font without the headers of its segments, if it has any.
    public static ReadOnlyMemory<byte> Join(ReadOnlyMemory<byte> file, LoadContext context)
    {
        if (!IsSegmented(file.Span))
        {
            return file;
        }

        context.Charge(file.Length, "PFB font");
        byte[] joined = AllocationHook.Allocate<byte>(file.Length);
        int length = 0;
        ReadOnlySpan<byte> rest = file.Span;

        // A font that ends without the closing segment is read too.
        while (rest.Length > 0)
        {
            if (rest[0] != SegmentMarker || rest.Length < 2)
            {
                throw new MalformedFileException($"The PFB font has no segment at {file.Length - rest.Length}.");
            }

            int kind = rest[1];
            if (kind == EndSegment)
            {
                break;
            }

            if (kind is not (TextSegment or BinarySegment) || rest.Length < SegmentHeaderBytes)
            {
                throw new MalformedFileException($"The PFB font has a damaged segment at {file.Length - rest.Length}.");
            }

            uint bytes = BinaryPrimitives.ReadUInt32LittleEndian(rest[2..]);
            rest = rest[SegmentHeaderBytes..];
            if (bytes > rest.Length)
            {
                throw new MalformedFileException($"A segment of the PFB font has {bytes} bytes; {rest.Length} are left.");
            }

            rest[..(int)bytes].CopyTo(joined.AsSpan(length));
            length += (int)bytes;
            rest = rest[(int)bytes..];
            context.CancellationToken.ThrowIfCancellationRequested();
        }

        return joined.AsMemory(0, length);
    }

    // The text of the encrypted part, which starts after the operator `eexec`. What follows the part is turned into
    // nonsense, because only its own text says where it ends.
    public static Memory<byte> DecryptPrivate(ReadOnlySpan<byte> afterOperator, LoadContext context)
    {
        // White space never starts the encrypted bytes, so any number of line ends may stand before them.
        ReadOnlySpan<byte> cipher = afterOperator.TrimStart(" \t\r\n"u8);
        bool isHex = cipher.Length >= PrivatePaddingBytes && !cipher[..PrivatePaddingBytes].ContainsAnyExcept(HexDigits);
        int most = isHex ? cipher.Length / 2 : cipher.Length;
        context.Charge(most, "encrypted part of the Type1 font");
        byte[] text = AllocationHook.Allocate<byte>(most);
        int length = isHex ? ReadHex(cipher, text, context) : cipher.Length;
        if (!isHex)
        {
            cipher.CopyTo(text);
        }

        if (length < PrivatePaddingBytes)
        {
            throw new MalformedFileException("The Type1 font ends before its encrypted part.");
        }

        ushort key = PrivateKey;
        for (int start = 0; start < length; start += BytesPerTokenCheck)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            Decrypt(text.AsSpan(start, Math.Min(BytesPerTokenCheck, length - start)), ref key);
        }

        return text.AsMemory(PrivatePaddingBytes, length - PrivatePaddingBytes);
    }

    // Decrypts a glyph program or a subroutine where it lies. `padding` is the font's lenIV: how many bytes of no meaning
    // come first, or -1 for a program that is not encrypted.
    public static ReadOnlyMemory<byte> DecryptProgram(Memory<byte> program, int padding)
    {
        if (padding < 0)
        {
            return program;
        }

        if (program.Length < padding)
        {
            throw new MalformedFileException($"A program of the Type1 font has {program.Length} bytes, fewer than its padding.");
        }

        ushort key = ProgramKey;
        Decrypt(program.Span, ref key);
        return program[padding..];
    }

    private static bool IsSegmented(ReadOnlySpan<byte> start) => start is [SegmentMarker, TextSegment, ..];

    private static void Decrypt(Span<byte> bytes, ref ushort key)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            byte cipher = bytes[i];
            bytes[i] = (byte)(cipher ^ (key >> 8));
            key = (ushort)(((cipher + key) * 52_845) + 22_719);
        }
    }

    // Reads pairs of digits with white space anywhere between them, up to the first other character.
    private static int ReadHex(ReadOnlySpan<byte> digits, Span<byte> bytes, LoadContext context)
    {
        int length = 0;
        int high = -1;
        for (int i = 0; i < digits.Length; i++)
        {
            if (i % BytesPerTokenCheck == 0)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
            }

            if (PostScriptScanner.IsBlank(digits[i]))
            {
                continue;
            }

            int digit = PostScriptScanner.DigitOf(digits[i]);
            if (digit is < 0 or > 15)
            {
                break;
            }

            if (high < 0)
            {
                high = digit;
                continue;
            }

            bytes[length++] = (byte)((high << 4) | digit);
            high = -1;
        }

        return length;
    }
}
