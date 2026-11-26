using System;
using System.IO;
using System.IO.Compression;
using Darkraise.Documents.Epub.Format;

namespace Darkraise.Documents.Epub;

public class EpubArchive : IDisposable
{
    private readonly ZipArchive archive;
    private bool _disposed;

    public EpubArchive(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Specified epub file not found.", filePath);
        }

        archive = Open(File.Open(filePath, FileMode.Open, FileAccess.Read), false);
    }

    public EpubArchive(byte[] epubData)
    {
        archive = Open(new MemoryStream(epubData), false);
    }

    public EpubArchive(Stream stream, bool leaveOpen)
    {
        archive = Open(stream, leaveOpen);
    }

    private static ZipArchive Open(Stream stream, bool leaveOpen)
    {
        return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen, Format.Constants.DefaultEncoding);
    }

    /// <summary>
    /// Returns an archive entry or null if not found.
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    public ZipArchiveEntry? FindEntry(string path)
    {
        return string.IsNullOrWhiteSpace(path)
            ? throw new ArgumentNullException(nameof(path))
            : archive.TryGetEntryImproved(path);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            archive.Dispose();
        }

        GC.SuppressFinalize(this);
    }
}
