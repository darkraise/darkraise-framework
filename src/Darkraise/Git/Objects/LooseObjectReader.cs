using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Darkraise.Git.Objects;

internal static class LooseObjectReader
{
    private const int MaxHeaderLength = 32;

    public static GitObject? TryRead(string objectsDirectory, string hex)
    {
        var path = Path.Combine(objectsDirectory, hex[..2], hex[2..]);
        FileStream file;
        try
        {
            // bufferSize 1 disables FileStream's buffer; ZLibStream reads in large chunks itself.
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }

        using (file)
        using (var zlib = new ZLibStream(file, CompressionMode.Decompress))
        {
            var (type, size) = ReadHeader(zlib, path);
            var content = new byte[size];
            try
            {
                zlib.ReadExactly(content);
            }
            catch (EndOfStreamException exception)
            {
                throw new InvalidDataException($"Loose object '{path}' is shorter than its header says.", exception);
            }
            if (zlib.ReadByte() != -1)
                throw new InvalidDataException($"Loose object '{path}' is longer than its header says.");
            return new GitObject(type, content);
        }
    }

    private static (GitObjectType Type, int Size) ReadHeader(Stream zlib, string path)
    {
        Span<byte> header = stackalloc byte[MaxHeaderLength];
        var length = 0;
        while (true)
        {
            var next = zlib.ReadByte();
            if (next < 0 || length == MaxHeaderLength)
                throw new InvalidDataException($"Loose object '{path}' has no valid header.");
            if (next == 0)
                break;
            header[length++] = (byte)next;
        }

        var text = Encoding.ASCII.GetString(header[..length]);
        var space = text.IndexOf(' ');
        if (space <= 0 || !int.TryParse(text.AsSpan(space + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var size))
            throw new InvalidDataException($"Loose object '{path}' has a malformed header '{text}'.");
        if (size > Array.MaxLength)
            throw new InvalidDataException($"Loose object '{path}' declares {size} bytes, more than an array can hold.");

        GitObjectType type = text[..space] switch
        {
            "commit" => GitObjectType.Commit,
            "tree" => GitObjectType.Tree,
            "blob" => GitObjectType.Blob,
            "tag" => GitObjectType.Tag,
            _ => throw new InvalidDataException($"Loose object '{path}' has an unknown type '{text[..space]}'."),
        };
        return (type, size);
    }
}
