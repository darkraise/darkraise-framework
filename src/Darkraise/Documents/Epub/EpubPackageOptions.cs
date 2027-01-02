namespace Darkraise.Documents.Epub;

/// <summary>
/// The limits of a book, which are checked against what its archive declares when it is opened. A book over one of them is refused
/// with an <see cref="EpubParseException"/>, and no file gives more bytes than were declared. How often the files of an open book
/// are read is not limited.
/// </summary>
/// <param name="MaxEntries">The most files and folders in the archive.</param>
/// <param name="MaxEntryBytes">The most bytes of one unpacked file.</param>
/// <param name="MaxExpandedBytes">The most bytes of all unpacked files together.</param>
/// <param name="MaxCompressionRatio">How many times larger than in the archive one file may be when it is unpacked.</param>
public sealed record EpubPackageOptions(
    int MaxEntries = 10_000,
    long MaxEntryBytes = 64L * 1024 * 1024,
    long MaxExpandedBytes = 512L * 1024 * 1024,
    double MaxCompressionRatio = 200
);
