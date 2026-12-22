using System.Text;

namespace Darkraise.Documents.Epub;

public static class EpubReader
{
    /// <summary>Reads the EPUB file at <paramref name="filePath"/>, opened for reading with <see cref="FileShare.Read"/>.</summary>
    /// <param name="filePath">The path of the EPUB file.</param>
    /// <param name="encoding">The encoding of entry names; <see langword="null"/> for the default.</param>
    /// <param name="options">
    /// The package limits; <see langword="null"/> for the defaults: 10,000 entries, 64 MiB an entry, 512 MiB expanded in
    /// total and a compression ratio of 200. A caller reading a larger book passes its own options.
    /// </param>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="EpubParseException">The package is over a limit or is not a valid EPUB.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A limit of <paramref name="options"/> is not positive; the file is closed.</exception>
    public static EpubBook Read(string filePath, Encoding? encoding = null, EpubPackageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        encoding ??= Format.Constants.DefaultEncoding;

        return !File.Exists(filePath)
            ? throw new FileNotFoundException("Specified epub file not found.", filePath)
            : Read(File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.Read), false, encoding, options);
    }

    /// <summary>Reads an EPUB package held in memory.</summary>
    /// <param name="epubData">The bytes of the EPUB package.</param>
    /// <param name="encoding">The encoding of entry names; <see langword="null"/> for the default.</param>
    /// <param name="options">
    /// The package limits; <see langword="null"/> for the defaults: 10,000 entries, 64 MiB an entry, 512 MiB expanded in
    /// total and a compression ratio of 200. A caller reading a larger book passes its own options.
    /// </param>
    /// <exception cref="EpubParseException">The package is over a limit or is not a valid EPUB.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A limit of <paramref name="options"/> is not positive.</exception>
    public static EpubBook Read(byte[] epubData, Encoding? encoding = null, EpubPackageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(epubData);
        encoding ??= Format.Constants.DefaultEncoding;
        return Read(new MemoryStream(epubData), false, encoding, options);
    }

    /// <summary>Reads an EPUB package from <paramref name="stream"/>.</summary>
    /// <param name="stream">The stream holding the EPUB package.</param>
    /// <param name="leaveOpen"><see langword="true"/> to leave <paramref name="stream"/> open after reading or a failure.</param>
    /// <param name="encoding">The encoding of entry names; <see langword="null"/> for the default.</param>
    /// <param name="options">
    /// The package limits; <see langword="null"/> for the defaults: 10,000 entries, 64 MiB an entry, 512 MiB expanded in
    /// total and a compression ratio of 200. A caller reading a larger book passes its own options.
    /// </param>
    /// <exception cref="EpubParseException">The package is over a limit or is not a valid EPUB.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A limit of <paramref name="options"/> is not positive.</exception>
    public static EpubBook Read(Stream stream, bool leaveOpen, Encoding? encoding = null, EpubPackageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        encoding ??= Format.Constants.DefaultEncoding;

        using var package = EpubPackage.Open(stream, leaveOpen, encoding, options ?? new EpubPackageOptions());
        return package.Materialize();
    }
}
