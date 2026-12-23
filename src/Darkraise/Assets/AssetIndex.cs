using System.Text;

namespace Darkraise.Assets;

// The catalogue's entries in one file, so that opening a scanned root lists it without reading the disk.
//
// The file: the magic, an int32 version, the root's path, an int32 count, then per entry its relative path, a kind
// byte, an int64 length, the modification time's int64 ticks, the int32 width and height, and the GUID a .meta file
// holds (empty for none). Integers are little endian and strings are as BinaryWriter writes them.
internal static class AssetIndex
{
    // Raised for a new layout and for files classified otherwise than before, since an unchanged file keeps its entry.
    private const int Version = 3;
    private const int MaxPreallocatedEntries = 1 << 20;

    private static ReadOnlySpan<byte> Magic => "DRAI"u8;

    /// <summary>
    /// The entries the index at <paramref name="path"/> holds for <paramref name="root"/>, in the catalogue's order; null
    /// when there is no index there, or it cannot be read, is damaged, or was written for another root.
    /// </summary>
    public static AssetEntry[]? TryRead(string path, string root)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            return Read(reader, root);
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Replaces the index at <paramref name="path"/>, creating its folder.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public static void Write(string path, string root, IReadOnlyList<AssetEntry> entries)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder)
            Directory.CreateDirectory(folder);

        // Written beside the index and moved over it, so a crash leaves the old index whole.
        string temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(root);
            writer.Write(entries.Count);
            foreach (AssetEntry entry in entries)
            {
                writer.Write(entry.RelativePath);
                writer.Write((byte)entry.Kind);
                writer.Write(entry.Length);
                writer.Write(entry.LastWriteTimeUtc.Ticks);
                writer.Write(entry.Width);
                writer.Write(entry.Height);
                writer.Write(entry.MetaGuid ?? "");
            }
        }

        File.Move(temporary, path, overwrite: true);
    }

    private static AssetEntry[] Read(BinaryReader reader, string root)
    {
        Span<byte> magic = stackalloc byte[Magic.Length];
        reader.BaseStream.ReadExactly(magic);
        if (!magic.SequenceEqual(Magic) || reader.ReadInt32() != Version || reader.ReadString() != root)
            throw new InvalidDataException("Not this root's index.");

        int count = reader.ReadInt32();
        if (count < 0)
            throw new InvalidDataException("The entry count is negative.");
        var entries = new List<AssetEntry>(Math.Min(count, MaxPreallocatedEntries));
        for (int i = 0; i < count; i++)
        {
            AssetEntry entry = ReadEntry(reader, root);
            // Strictly ascending: the catalogue relies on the order, and no path is listed twice.
            if (i > 0 && AssetOrder.ByName(entries[i - 1], entry) >= 0)
                throw new InvalidDataException("The entries are out of order.");
            entries.Add(entry);
        }

        return [.. entries];
    }

    private static AssetEntry ReadEntry(BinaryReader reader, string root)
    {
        string relativePath = reader.ReadString();
        var kind = (AssetKind)reader.ReadByte();
        long length = reader.ReadInt64();
        long ticks = reader.ReadInt64();
        int width = reader.ReadInt32();
        int height = reader.ReadInt32();
        string metaGuid = reader.ReadString();
        if (
            !IsBelowTheRoot(relativePath)
            || kind > AssetKind.Audio
            || length < 0
            || ticks < DateTime.MinValue.Ticks
            || ticks > DateTime.MaxValue.Ticks
            || width < 0
            || height < 0
            || (metaGuid.Length > 0 && (!UnityMeta.IsGuid(metaGuid) || !UnityMeta.IsMeta(relativePath)))
        )
            throw new InvalidDataException("An entry is not one a scan writes.");

        string path = Path.Join(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        return new AssetEntry(path, relativePath, kind, length, new DateTime(ticks, DateTimeKind.Utc))
        {
            Width = width,
            Height = height,
            MetaGuid = metaGuid.Length > 0 ? metaGuid : null,
        };
    }

    // An index is a file anyone can edit, and a preview opens the path an entry names.
    private static bool IsBelowTheRoot(string relativePath)
    {
        // A backslash is part of a file name where it does not separate folders.
        bool hasForeignSeparator = Path.DirectorySeparatorChar == '\\' && relativePath.Contains('\\');
        if (relativePath.Length == 0 || hasForeignSeparator || Path.IsPathRooted(relativePath))
            return false;
        foreach (Range part in relativePath.AsSpan().Split('/'))
        {
            ReadOnlySpan<char> name = relativePath.AsSpan(part);
            if (name.IsEmpty || name is "." or "..")
                return false;
        }

        return true;
    }
}
