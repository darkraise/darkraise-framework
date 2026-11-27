using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats;

internal enum DocumentKind
{
    Dfp,
    Psd,
    CameraRaw,
    Other,
}

// The formats a document opens from before any image codec is asked: the app's own DFP, PSD, and camera raw, which
// every vendor except Adobe wraps in TIFF magic, so the codec registry would call it TIFF.
internal static class DocumentFormatSniffer
{
    // Extensions whose bytes are TIFF but whose content is a camera's sensor data. The list is what
    // separates a raw from a genuine TIFF for every vendor except Adobe, whose DNG says so in its own
    // bytes and is recognised without it.
    private static readonly string[] RawExtensions =
    [
        ".arw",
        ".cr2",
        ".cr3",
        ".crw",
        ".dng",
        ".erf",
        ".nef",
        ".nrw",
        ".orf",
        ".pef",
        ".raf",
        ".raw",
        ".rw2",
        ".sr2",
        ".srf",
        ".srw",
        ".x3f",
    ];

    private const ushort TagMake = 0x010F;
    private const ushort TagDngVersion = 0xC612;

    // How far into the file IFD0's entries may sit before the probe stops looking. IFD0 is at the very
    // front of every raw this build targets; the bound exists so a hostile file cannot make the probe
    // read its way through gigabytes (NFR-10).
    private const int RawInspectionBytes = 64 * 1024;

    // ⚠ "Extension plus IFD inspection", and both halves are load-bearing. Magic alone cannot separate a
    // raw from a real TIFF, and extension alone would call a renamed TIFF a raw — so a file is camera raw
    // when it is a TIFF that either DECLARES itself a DNG (content alone) or carries a camera Make tag
    // AND wears a raw extension. A genuine TIFF from an editor has no Make tag and no raw extension, so
    // it fails both.
    internal static DocumentKind Sniff(IByteSource source, string extension)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(extension);
        Span<byte> header = stackalloc byte[4];
        int read = source.ReadAt(0, header);
        header = header[..read];
        if (header.SequenceEqual("8BPS"u8))
            return DocumentKind.Psd;
        if (header.SequenceEqual((ReadOnlySpan<byte>)[0x50, 0x4B, 0x03, 0x04]))
            return DocumentKind.Dfp;
        bool little = header.SequenceEqual("II*\0"u8);
        if (!little && !header.SequenceEqual("MM\0*"u8))
            return DocumentKind.Other;

        var front = new byte[(int)Math.Min(source.Length, RawInspectionBytes)];
        int got = source.ReadAt(0, front);
        var (hasMake, isDng) = ReadIfd0Markers(front.AsSpan(0, got), !little);
        bool raw = isDng || (hasMake && RawExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
        return raw ? DocumentKind.CameraRaw : DocumentKind.Other;
    }

    // Walks IFD0's entry list for the two tags that decide it. A declared entry count that runs past what
    // was read treats the file as an ordinary TIFF — a truncated or hostile file must fall back to TIFF, never throw out
    // of a probe.
    private static (bool HasMake, bool IsDng) ReadIfd0Markers(ReadOnlySpan<byte> front, bool bigEndian)
    {
        if (front.Length < 8)
            return (false, false);
        long ifd0 = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(front[4..]) : BinaryPrimitives.ReadUInt32LittleEndian(front[4..]);
        if (ifd0 < 8 || ifd0 + 2 > front.Length)
            return (false, false);
        ReadOnlySpan<byte> entries = front[(int)ifd0..];
        int count = bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(entries) : BinaryPrimitives.ReadUInt16LittleEndian(entries);
        bool hasMake = false;
        bool isDng = false;
        for (int i = 0; i < count; i++)
        {
            int at = 2 + (i * 12);
            if (at + 12 > entries.Length)
                return (false, false);
            ushort tag = bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(entries[at..]) : BinaryPrimitives.ReadUInt16LittleEndian(entries[at..]);
            hasMake |= tag == TagMake;
            isDng |= tag == TagDngVersion;
        }
        return (hasMake, isDng);
    }
}
