using System.Text;

namespace Darkraise.Documents.Epub;

public static class EpubReader
{
    private static readonly EpubPackageOptions LegacyPackageOptions = new(
        MaxEntries: int.MaxValue,
        MaxEntryBytes: int.MaxValue,
        MaxExpandedBytes: long.MaxValue,
        MaxCompressionRatio: double.MaxValue
    );

    public static EpubBook Read(string filePath, Encoding? encoding = null)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        encoding ??= Format.Constants.DefaultEncoding;

        return !File.Exists(filePath)
            ? throw new FileNotFoundException("Specified epub file not found.", filePath)
            : Read(File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.Read), false, encoding);
    }

    public static EpubBook Read(byte[] epubData, Encoding? encoding = null)
    {
        ArgumentNullException.ThrowIfNull(epubData);
        encoding ??= Format.Constants.DefaultEncoding;
        return Read(new MemoryStream(epubData), false, encoding);
    }

    public static EpubBook Read(Stream stream, bool leaveOpen, Encoding? encoding = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        encoding ??= Format.Constants.DefaultEncoding;

        using var package = EpubPackage.Open(stream, leaveOpen, encoding, LegacyPackageOptions);
        return package.Materialize();
    }
}
