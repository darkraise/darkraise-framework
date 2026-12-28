using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Tiff;

// The pages of a file (D2): the directories of the main chain, in order, as libtiff counts them; SubIFDs are not pages.
// A loop ends the chain where it closes. A later directory that cannot be read, holds no entry or claims more than
// MaxEntries ends it as damage, keeping the pages before it, because libtiff's TIFFReadDirectory fails on each of them;
// the first such directory fails the file. Every directory read counts against MaxFrames, empty ones included, and its
// entry table against MaxMetadataBytes for the whole walk, so directories that overlap cannot multiply the work. Only
// the pages' offsets are kept, and the first page's directory.
internal sealed class TiffChain
{
    // libtiff's TIFFFetchDirectory refuses a larger entry count as "probably not a valid IFD offset".
    internal const int MaxEntries = 4096;

    private TiffChain(TiffReader reader, long[] pages, TiffIfd first, string? damage)
    {
        Reader = reader;
        Pages = pages;
        First = first;
        Damage = damage;
    }

    public TiffReader Reader { get; }

    // Each page's directory offset, page 0 first.
    public IReadOnlyList<long> Pages { get; }

    public TiffIfd First { get; }

    // Why the directory after the last page could not be read, or null when the chain ended at a zero offset or a loop.
    public string? Damage { get; }

    public static TiffChain Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        var containerLimits = new ContainerLimits(
            MaxNestingDepth: limits.MaxNestingDepth,
            MaxChainLength: limits.MaxFrames,
            MaxValueBytes: long.MaxValue,
            MaxTotalBytes: long.MaxValue,
            MaxEntries: MaxEntries
        );
        TiffReader reader = TiffReader.Open(source, 0, containerLimits, TiffHeaderRules.Tiff, cancellationToken);
        int entrySize = reader.IsBigTiff ? 20 : 12;
        var pages = new List<long>();
        var seen = new HashSet<long>();
        TiffIfd? first = null;
        string? damage = null;
        long parsed = 0;
        long offset = reader.FirstIfdOffset;
        if (offset == 0)
        {
            throw new MalformedFileException("The TIFF header names no first directory (offset 0).");
        }

        while (offset != 0 && seen.Add(offset))
        {
            TiffCheckpoints.Check(TiffCheckpoint.Directory, pages.Count, cancellationToken);
            TiffIfd directory;
            try
            {
                directory = reader.ReadIfd(offset);
            }
            catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException && pages.Count > 0)
            {
                damage = $"directory {pages.Count} at {offset}: {e.Message}";
                break;
            }

            if (seen.Count > limits.MaxFrames)
            {
                throw new ImageLimitExceededException(
                    $"The TIFF chain reaches {seen.Count} directories at {offset}; the MaxFrames limit is {limits.MaxFrames}."
                );
            }

            parsed += (long)directory.Entries.Count * entrySize;
            if (parsed > limits.MaxMetadataBytes)
            {
                throw new ImageLimitExceededException(
                    $"The TIFF directories read up to {offset} hold {parsed} bytes of entries; the MaxMetadataBytes limit is {limits.MaxMetadataBytes}."
                );
            }

            if (directory.Entries.Count == 0)
            {
                string message = $"directory {pages.Count} at {offset} holds no entry";
                if (pages.Count == 0)
                {
                    throw new MalformedFileException($"The TIFF {message}.");
                }

                damage = message;
                break;
            }

            first ??= directory;
            pages.Add(offset);
            offset = directory.NextOffset;
        }

        return new TiffChain(reader, [.. pages], first!, damage);
    }
}
