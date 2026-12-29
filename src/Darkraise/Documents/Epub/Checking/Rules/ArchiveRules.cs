using System.Buffers.Binary;

namespace Darkraise.Documents.Epub.Checking.Rules;

/// <summary>
/// Reports entries a reader cannot safely inflate and flags them, so no later rule opens them. Runs before every
/// other rule. Sizes come from the central directory; nothing is inflated to measure it.
/// </summary>
internal sealed class BoundsRule : IEpubCheckRule
{
    private static readonly HashSet<string> XmlExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xml",
        ".opf",
        ".ncx",
        ".xhtml",
        ".xht",
        ".html",
        ".htm",
        ".svg",
        ".smil",
    };

    public string Name => "Bounds";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        var options = context.Options;
        var entries = context.Entries;
        if (entries.Count > options.MaxEntries)
        {
            FlagAll(context, "entries", $"The archive has {entries.Count} entries, more than {options.MaxEntries}.");
            return;
        }

        var total = TotalSize(entries);
        if (total > options.MaxTotalUncompressedBytes)
        {
            FlagAll(context, "total", $"The archive inflates to {total} bytes, more than {options.MaxTotalUncompressedBytes}.");
            return;
        }

        foreach (var entry in entries)
        {
            if (IsBomb(entry, options.MaxCompressionRatio))
            {
                context.Flag(entry.Name);
                context.Report(
                    EpubCheckCodes.ZipBombSuspected,
                    EpubCheckSeverity.Warning,
                    new EpubCheckLocation(entry.Name, null, null),
                    $"Entry {entry.Name} inflates more than {options.MaxCompressionRatio} times its size; it was not checked.",
                    new Dictionary<string, string> { ["limit"] = "ratio" }
                );
            }
            else if (
                entry.UncompressedSize > options.MaxEntryUncompressedBytes
                && XmlExtensions.Contains(Path.GetExtension(entry.Name))
            )
            {
                context.Flag(entry.Name);
                context.Report(
                    EpubCheckCodes.EntryTooLarge,
                    EpubCheckSeverity.Warning,
                    new EpubCheckLocation(entry.Name, null, null),
                    $"Entry {entry.Name} is larger than {options.MaxEntryUncompressedBytes} bytes; it was not checked.",
                    new Dictionary<string, string> { ["limit"] = "entry" }
                );
            }
        }
    }

    // The archive declares these sizes, so their sum can pass what a long holds.
    private static long TotalSize(IReadOnlyList<EpubEntryInfo> entries)
    {
        var total = 0L;
        foreach (var entry in entries)
        {
            if (entry.UncompressedSize < 0 || entry.UncompressedSize > long.MaxValue - total)
            {
                return long.MaxValue;
            }

            total += entry.UncompressedSize;
        }

        return total;
    }

    private static bool IsBomb(EpubEntryInfo entry, int maxRatio) =>
        entry.UncompressedSize > 0
        && (entry.CompressedSize <= 0 || entry.UncompressedSize / (double)entry.CompressedSize > maxRatio);

    /// <summary>A package-wide bound: no entry of an archive this size is safe to inflate.</summary>
    private static void FlagAll(EpubCheckContext context, string limit, string message)
    {
        foreach (var entry in context.Entries)
        {
            context.Flag(entry.Name);
        }

        context.Report(
            EpubCheckCodes.ZipBombSuspected,
            EpubCheckSeverity.Warning,
            EpubCheckLocation.None,
            message + " No entry was checked.",
            new Dictionary<string, string> { ["limit"] = limit }
        );
    }
}

/// <summary>The OCF <c>mimetype</c> entry: present, first, stored, and exactly <c>application/epub+zip</c>.</summary>
internal sealed class MimetypeRule : IEpubCheckRule
{
    private const string EntryName = "mimetype";
    private const ushort Stored = 0;

    private static readonly byte[] Expected = "application/epub+zip"u8.ToArray();
    private static readonly EpubCheckLocation Location = new(EntryName, null, null);

    public string Name => "Mimetype";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        var index = -1;
        for (var position = 0; position < context.Entries.Count; position++)
        {
            if (context.Entries[position].Name == EntryName)
            {
                index = position;
                break;
            }
        }

        if (index < 0)
        {
            context.Report(EpubCheckCodes.MimetypeMissing, EpubCheckSeverity.Warning, Location, "The mimetype entry is missing.");
            return;
        }

        if (index > 0)
        {
            context.Report(
                EpubCheckCodes.MimetypeNotFirst,
                EpubCheckSeverity.Warning,
                Location,
                "The mimetype entry is not the first entry in the archive."
            );
        }

        if (context.CompressionMethods is { } methods && methods[index] != Stored)
        {
            context.Report(
                EpubCheckCodes.MimetypeCompressed,
                EpubCheckSeverity.Warning,
                Location,
                "The mimetype entry is compressed; it must be stored."
            );
        }

        using var content = context.OpenEntry(EntryName);
        if (content is null)
        {
            return;
        }

        using var bytes = new MemoryStream();
        content.CopyTo(bytes);
        if (!bytes.ToArray().AsSpan().SequenceEqual(Expected))
        {
            context.Report(
                EpubCheckCodes.MimetypeContent,
                EpubCheckSeverity.Warning,
                Location,
                "The mimetype entry does not contain exactly application/epub+zip."
            );
        }
    }
}

/// <summary>Entry names must use <c>/</c>; readers resolve a <c>\</c> name as one literal file name.</summary>
internal sealed class BackslashRule : IEpubCheckRule
{
    public string Name => "Backslash";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        foreach (var entry in context.Entries)
        {
            if (entry.Name.Contains('\\', StringComparison.Ordinal))
            {
                context.Report(
                    EpubCheckCodes.BackslashEntryNames,
                    EpubCheckSeverity.Warning,
                    new EpubCheckLocation(entry.Name, null, null),
                    $"Entry {entry.Name} uses a backslash in its name.",
                    // A rename breaks the CipherReference URIs of obfuscated fonts, so the repair needs to know.
                    new Dictionary<string, string>
                    {
                        ["fontsObfuscated"] = context.ObfuscatedEntries.Count > 0 ? "true" : "false",
                    }
                );
            }
        }
    }
}

/// <summary>
/// Reads each entry's compression method from the central directory, which <see cref="System.IO.Compression.ZipArchive"/>
/// does not expose.
/// </summary>
internal static class ZipCentralDirectory
{
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint HeaderSignature = 0x02014b50;
    private const int EndLength = 22;
    private const int HeaderLength = 46;

    /// <summary>
    /// The compression methods in central-directory order, or null when the stream cannot be sought or its directory
    /// does not hold <paramref name="expectedCount"/> well-formed headers.
    /// </summary>
    public static IReadOnlyList<ushort>? ReadMethods(Stream stream, int expectedCount)
    {
        if (!stream.CanSeek || stream.Length < EndLength)
        {
            return null;
        }

        var tailLength = (int)Math.Min(stream.Length, EndLength + ushort.MaxValue);
        var tail = ReadAt(stream, stream.Length - tailLength, tailLength);
        var end = -1;
        for (var position = tailLength - EndLength; position >= 0; position--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(position)) == EndSignature)
            {
                end = position;
                break;
            }
        }

        if (end < 0)
        {
            return null;
        }

        long count = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 10));
        long size = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 12));
        long offset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16));
        if (count == ushort.MaxValue || size == uint.MaxValue || offset == uint.MaxValue)
        {
            var locator = stream.Length - tailLength + end - 20;
            if (locator < 0 || !TryReadZip64End(stream, locator, out count, out size, out offset))
            {
                return null;
            }
        }

        if (count != expectedCount || offset < 0 || size < 0 || offset + size > stream.Length || size > int.MaxValue)
        {
            return null;
        }

        var directory = ReadAt(stream, offset, (int)size);
        var methods = new ushort[count];
        var cursor = 0;
        for (var index = 0; index < count; index++)
        {
            if (
                cursor + HeaderLength > directory.Length
                || BinaryPrimitives.ReadUInt32LittleEndian(directory.AsSpan(cursor)) != HeaderSignature
            )
            {
                return null;
            }

            methods[index] = BinaryPrimitives.ReadUInt16LittleEndian(directory.AsSpan(cursor + 10));
            cursor +=
                HeaderLength
                + BinaryPrimitives.ReadUInt16LittleEndian(directory.AsSpan(cursor + 28))
                + BinaryPrimitives.ReadUInt16LittleEndian(directory.AsSpan(cursor + 30))
                + BinaryPrimitives.ReadUInt16LittleEndian(directory.AsSpan(cursor + 32));
        }

        return methods;
    }

    private static bool TryReadZip64End(Stream stream, long locator, out long count, out long size, out long offset)
    {
        count = size = offset = 0;
        var locatorBytes = ReadAt(stream, locator, 20);
        if (BinaryPrimitives.ReadUInt32LittleEndian(locatorBytes) != Zip64LocatorSignature)
        {
            return false;
        }

        var endOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(locatorBytes.AsSpan(8));
        if (endOffset < 0 || endOffset + 56 > stream.Length)
        {
            return false;
        }

        var end = ReadAt(stream, endOffset, 56);
        if (BinaryPrimitives.ReadUInt32LittleEndian(end) != Zip64EndSignature)
        {
            return false;
        }

        count = (long)BinaryPrimitives.ReadUInt64LittleEndian(end.AsSpan(32));
        size = (long)BinaryPrimitives.ReadUInt64LittleEndian(end.AsSpan(40));
        offset = (long)BinaryPrimitives.ReadUInt64LittleEndian(end.AsSpan(48));
        return true;
    }

    private static byte[] ReadAt(Stream stream, long position, int length)
    {
        stream.Position = position;
        var buffer = new byte[length];
        stream.ReadExactly(buffer);
        return buffer;
    }
}
