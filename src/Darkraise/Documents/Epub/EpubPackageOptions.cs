namespace Darkraise.Documents.Epub;

public sealed record EpubPackageOptions(
    int MaxEntries = 10_000,
    long MaxEntryBytes = 64L * 1024 * 1024,
    long MaxExpandedBytes = 512L * 1024 * 1024,
    double MaxCompressionRatio = 200
);
