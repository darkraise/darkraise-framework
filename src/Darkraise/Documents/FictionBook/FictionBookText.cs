using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Imaging;

namespace Darkraise.Documents.FictionBook;

/// <summary>Gets the text of a FictionBook out of its file, an archive or not, in whatever encoding it is.</summary>
internal static partial class FictionBookText
{
    /// <summary>Reads the text of a book.</summary>
    /// <exception cref="FileFormatException">The archive is damaged or has no book, or the book is over a limit.</exception>
    internal static string Read(byte[] bytes, FictionBookOptions options, CancellationToken cancellationToken)
    {
        if (bytes is [(byte)'P', (byte)'K', 3 or 5, 4 or 6, ..])
            bytes = Unpack(bytes, options, cancellationToken);
        if (bytes.Length > options.MaxBytes)
            throw TooLarge(options);
        return Decode(bytes);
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
            using Stream stream = entry.Open();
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

    /// <summary>The text of a file, in the encoding it has.</summary>
    internal static string Decode(byte[] bytes)
    {
        switch (bytes)
        {
            case [0xEF, 0xBB, 0xBF, ..]:
                return Encoding.UTF8.GetString(bytes.AsSpan(3));
            case [0xFF, 0xFE, ..]:
                return Encoding.Unicode.GetString(bytes.AsSpan(2));
            case [0xFE, 0xFF, ..]:
                return Encoding.BigEndianUnicode.GetString(bytes.AsSpan(2));
            case [(byte)'<', 0, ..]:
                return Encoding.Unicode.GetString(bytes);
            case [0, (byte)'<', ..]:
                return Encoding.BigEndianUnicode.GetString(bytes);
        }

        Match declared = EncodingPattern().Match(Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 256)));
        if (declared.Success && Find(declared.Groups[1].Value) is { } encoding)
            return encoding.GetString(bytes);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // Most old books are Russian, and their files say UTF-8 when a program did not know better.
            return Find("windows-1251")!.GetString(bytes);
        }
    }

    // Null for UTF-8, which is checked, and for a name nobody knows.
    private static Encoding? Find(string name)
    {
        try
        {
            Encoding? found = CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);
            return found.IsSingleByte || found.CodePage is 932 or 936 or 949 or 950 or 54936 ? found : null;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    [GeneratedRegex("""^\s*<\?xml[^>]*?encoding\s*=\s*["']([^"']+)["']""")]
    private static partial Regex EncodingPattern();
}
