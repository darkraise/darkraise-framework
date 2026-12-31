using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.FictionBook;

/// <summary>Gets the text of a FictionBook out of its file, an archive or not, in whatever encoding it is.</summary>
internal static class FictionBookText
{
    /// <summary>Reads the text of a book.</summary>
    /// <exception cref="FileFormatException">The archive is damaged or has no book, or the book is over a limit.</exception>
    internal static string Read(byte[] bytes, FictionBookOptions options, CancellationToken cancellationToken)
    {
        if (bytes is [(byte)'P', (byte)'K', 3 or 5, 4 or 6, ..])
            bytes = Unpack(bytes, options, cancellationToken);
        if (bytes.Length > options.MaxBytes)
            throw TooLarge(options);
        return XmlText.Decode(bytes);
    }

    private static byte[] Unpack(byte[] archive, FictionBookOptions options, CancellationToken cancellationToken)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
            ZipArchiveEntry entry =
                zip.Entries.FirstOrDefault(one => one.Name.EndsWith(".fb2", StringComparison.OrdinalIgnoreCase))
                ?? (zip.Entries.Count == 1 ? zip.Entries[0] : null)
                ?? throw new MalformedFileException("The archive has no file that ends in \".fb2\".");
            if (entry.Length > options.MaxBytes)
                throw TooLarge(options);
            using Stream stream = entry.OpenRead();
            // The size an archive states need not be right, and no memory is taken for what is not there.
            using var book = new MemoryStream();
            byte[] buffer = new byte[1 << 16];
            while (stream.Read(buffer) is > 0 and var count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (book.Length + count > options.MaxBytes)
                    throw TooLarge(options);
                book.Write(buffer, 0, count);
            }

            return book.ToArray();
        }
        catch (InvalidDataException error)
        {
            throw new MalformedFileException($"The archive is damaged: {error.Message}", error);
        }
    }

    private static ImageLimitExceededException TooLarge(FictionBookOptions options) =>
        new($"The book has more than {options.MaxBytes} bytes.");
}
