using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>The directories of a DNG: the first one, its SubIFDs, and theirs.</summary>
internal sealed class DngFile
{
    internal const int MaxDirectories = 64;
    private const int MaxEntries = 4096;
    private const int SubIfdLevels = 2;

    /// <summary>The newest version of the format this reader follows: 1.7.1.0.</summary>
    internal const uint NewestVersion = 0x0107_0100;

    private readonly TiffReader _reader;
    private readonly List<DngDirectory> _directories = [];
    private readonly HashSet<long> _seen = [];

    // The first directory that could not be read. A damaged one matters only when the raw picture is not in another.
    private FileFormatException? _damage;

    private DngFile(TiffReader reader)
    {
        _reader = reader;
    }

    public DngDirectory First => _directories[0];

    public IReadOnlyList<DngDirectory> Directories => _directories;

    /// <summary>DNGVersion, one byte a part: 1.7.1.0 is 0x01070100.</summary>
    public uint Version { get; private init; }

    /// <summary>The EXIF orientation of every picture in the file, 1-8; 1 for a number that means nothing.</summary>
    public int Orientation => First.Integer(DngTags.Orientation) is >= 1 and <= 8 and var turn ? (int)turn : 1;

    /// <exception cref="UnsupportedFormatException">The file needs a reader of a later version than 1.7.1.0.</exception>
    /// <exception cref="MalformedFileException">The file is not a DNG, or its first directory is damaged.</exception>
    public static DngFile Open(IByteSource source, RawDecodeContext context)
    {
        long most = context.Limits.MaxDecompressedBytes;
        TiffReader reader = TiffReader.Open(
            source,
            0,
            new ContainerLimits(SubIfdLevels, MaxDirectories, most, most, MaxEntries),
            TiffHeaderRules.Tiff,
            context.CancellationToken
        );
        var first = new DngDirectory(reader, reader.ReadIfd(reader.FirstIfdOffset));
        uint version =
            VersionOf(first, DngTags.DngVersion) ?? throw new MalformedFileException("The TIFF file has no DNGVersion.");
        uint needed = VersionOf(first, DngTags.DngBackwardVersion) ?? version & 0xFFFF_0000;
        if (needed > NewestVersion)
        {
            throw new UnsupportedFormatException(
                $"The DNG needs a reader of version {needed >> 24}.{needed >> 16 & 255}.{needed >> 8 & 255}.{needed & 255}; this one reads up to 1.7.1.0."
            );
        }

        var file = new DngFile(reader) { Version = version };
        file._directories.Add(first);
        file._seen.Add(reader.FirstIfdOffset);
        file.ReadSubIfds();
        return file;
    }

    /// <summary>
    /// The raw picture's directory: the largest with NewSubFileType 0 and a photometric interpretation of raw samples, so not
    /// a reduced or enhanced picture, a mask or a depth map.
    /// </summary>
    /// <exception cref="UnsupportedFormatException">There is none.</exception>
    public DngDirectory FindRaw()
    {
        DngDirectory? raw = null;
        double pixels = -1;
        foreach (DngDirectory directory in _directories)
        {
            try
            {
                if ((directory.Integer(DngTags.NewSubFileType) ?? 0) != 0)
                    continue;
                if (directory.Integer(DngTags.Photometric) is not (DngPicture.ColorFilterArray or DngPicture.LinearRaw))
                    continue;

                double size =
                    (double)(directory.Integer(DngTags.ImageWidth) ?? 0) * (directory.Integer(DngTags.ImageLength) ?? 0);
                if (size > pixels)
                    (raw, pixels) = (directory, size);
            }
            catch (FileFormatException damage)
            {
                _damage ??= damage;
            }
        }

        return raw
            ?? throw (
                _damage
                ?? new UnsupportedFormatException(
                    "The DNG has no directory of a raw picture: NewSubFileType 0 and samples of a colour filter array or linear raw."
                )
            );
    }

    private void ReadSubIfds()
    {
        int parent = 0;
        for (int level = 0; level < SubIfdLevels; level++)
        {
            for (int end = _directories.Count; parent < end; parent++)
                ReadSubIfds(_directories[parent]);
        }
    }

    private void ReadSubIfds(DngDirectory parent)
    {
        try
        {
            ulong count = parent.Count(DngTags.SubIfds);
            if (count > MaxDirectories)
                throw TooMany(count);

            foreach (long offset in parent.Integers(DngTags.SubIfds, MaxDirectories))
                ReadSubIfd(offset);
        }
        catch (MalformedFileException damage)
        {
            _damage ??= damage;
        }
    }

    private void ReadSubIfd(long offset)
    {
        if (offset == 0 || !_seen.Add(offset))
            return;
        if (_seen.Count > MaxDirectories)
            throw TooMany((ulong)_seen.Count);

        try
        {
            _directories.Add(new DngDirectory(_reader, _reader.ReadIfd(offset)));
        }
        catch (FileFormatException damage)
        {
            _damage ??= damage;
        }
    }

    private static ImageLimitExceededException TooMany(ulong count) =>
        new($"The DNG has {count} directories; the limit is {MaxDirectories}.");

    private static uint? VersionOf(DngDirectory first, ushort tag)
    {
        long[] parts = first.Integers(tag, 4);
        if (parts.Length == 0)
            return null;
        if (parts.Length < 4 || parts.AsSpan().IndexOfAnyExceptInRange(0, 255) >= 0)
            throw new MalformedFileException($"The version in tag {tag} is not four bytes.");

        return (uint)(parts[0] << 24 | parts[1] << 16 | parts[2] << 8 | parts[3]);
    }
}
