using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Assets;

// Rendered thumbnails in a folder, one file each, so that an entry that did not change is not decoded again.
//
// A file is named by a hash of the entry's path, length and modification time, of the size asked for and of the version of
// the drawing, and sits in a subfolder named by the hash's first byte. It holds the magic, the int32 width and height (little endian), then the
// rows in AssetPreview.Format, deflated. The cache is best effort: a file that is missing or damaged is a miss, and a
// folder that cannot be written keeps nothing.
internal sealed class ThumbnailCache(string directory, long sizeLimit)
{
    private const string Extension = ".drt";
    private const int HeaderBytes = 12;

    // Raised when an unchanged file is drawn otherwise than before, so that what older versions kept is not found.
    private const int Drawing = 2;

    private readonly Lock _sizeGate = new();

    // The bytes the cache's files take; unknown until the first write lists the folder.
    private long _size = -1;

    private static ReadOnlySpan<byte> Magic => "DRTH"u8;

    /// <summary>The thumbnail kept for <paramref name="entry"/> at <paramref name="maxDimension"/>, or null when none is.</summary>
    public PixelBuffer? TryRead(AssetEntry entry, int maxDimension, string version = "")
    {
        string path = PathOf(entry, maxDimension, version);
        if (!File.Exists(path))
            return null;

        try
        {
            PixelBuffer pixels;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 14))
                pixels = Read(stream, maxDimension);
            // Eviction deletes the files written longest ago, so a file that is used counts as written now.
            Attempt(() => File.SetLastWriteTimeUtc(path, DateTime.UtcNow));
            return pixels;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Keeps <paramref name="pixels"/> for <paramref name="entry"/> at <paramref name="maxDimension"/>, if the folder can be written.</summary>
    public void Write(AssetEntry entry, int maxDimension, PixelBuffer pixels, string version = "")
    {
        string path = PathOf(entry, maxDimension, version);
        // Its own name per write: two workers may render the same entry at once.
        string temporary = path + "." + Path.GetRandomFileName() + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            long length;
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 14))
            {
                Span<byte> header = stackalloc byte[HeaderBytes];
                Magic.CopyTo(header);
                BinaryPrimitives.WriteInt32LittleEndian(header[4..], pixels.Width);
                BinaryPrimitives.WriteInt32LittleEndian(header[8..], pixels.Height);
                stream.Write(header);
                using (var deflater = new DeflateStream(stream, CompressionLevel.Fastest, leaveOpen: true))
                {
                    for (int y = 0; y < pixels.Height; y++)
                        deflater.Write(pixels.GetRow(0, y));
                }

                length = stream.Length;
            }

            // Moved into place, so a reader never sees half a file.
            File.Move(temporary, path, overwrite: true);
            Added(length);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Attempt(() => File.Delete(temporary));
        }
    }

    private static PixelBuffer Read(FileStream stream, int maxDimension)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        stream.ReadExactly(header);
        int width = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
        int height = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
        // The file is one anyone can edit: its size is checked before anything is allocated for it.
        if (!header[..4].SequenceEqual(Magic) || width < 1 || height < 1 || width > maxDimension || height > maxDimension)
            throw new InvalidDataException("Not a thumbnail of this size.");

        PixelBuffer pixels = PixelBuffer.Allocate(width, height, AssetPreview.Format);
        try
        {
            using var inflater = new DeflateStream(stream, CompressionMode.Decompress);
            for (int y = 0; y < height; y++)
                inflater.ReadExactly(pixels.GetRow(0, y));
            return pixels;
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }

    private void Added(long length)
    {
        lock (_sizeGate)
        {
            _size = _size < 0 ? Files().Sum(file => file.Length) : _size + length;
            if (_size > sizeLimit)
                Evict();
        }
    }

    // Deletes the files written longest ago until a tenth of the limit is free, so that the folder is not listed again
    // at every write. The listing also corrects the size for what another process added or removed.
    private void Evict()
    {
        FileInfo[] files = [.. Files().OrderBy(file => file.LastWriteTimeUtc)];
        long size = files.Sum(file => file.Length);
        long target = sizeLimit - (sizeLimit / 10);
        foreach (FileInfo file in files)
        {
            if (size <= target)
                break;
            long length = file.Length;
            if (Attempt(file.Delete))
                size -= length;
        }

        _size = size;
    }

    // Only the cache's own files: the folder is one a host names, and may hold others.
    private IEnumerable<FileInfo> Files()
    {
        var folder = new DirectoryInfo(directory);
        return folder.Exists
            ? folder.EnumerateFiles(
                "*" + Extension,
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }
            )
            : [];
    }

    private string PathOf(AssetEntry entry, int maxDimension, string version)
    {
        string key = string.Create(
            CultureInfo.InvariantCulture,
            $"{Drawing}|{maxDimension}|{entry.Length}|{entry.LastWriteTimeUtc.Ticks}|{entry.Path}"
        );
        if (version.Length > 0)
            key += "|" + version;
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), hash);
        string name = Convert.ToHexStringLower(hash[..16]);
        return Path.Combine(directory, name[..2], name[2..] + Extension);
    }

    private static bool Attempt(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
