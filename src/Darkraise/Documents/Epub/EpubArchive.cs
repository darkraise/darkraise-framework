using System;
using System.IO;
using System.IO.Compression;
using Darkraise.Documents.Epub.Format;

namespace Darkraise.Documents.Epub;

/// <summary>
/// Reads the entries of an EPUB file. A file is opened for reading with <see cref="FileShare.Read"/>, so other readers
/// can open it at the same time; a stream that is not a ZIP archive is disposed again unless it was to be left open.
/// </summary>
public class EpubArchive : IDisposable
{
    private readonly ZipArchive archive;
    private bool _disposed;

    /// <summary>Opens the EPUB file at <paramref name="filePath"/> for reading with <see cref="FileShare.Read"/>.</summary>
    /// <param name="filePath">The path of the EPUB file.</param>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="InvalidDataException">The file is not a ZIP archive; the file is closed again.</exception>
    public EpubArchive(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Specified epub file not found.", filePath);
        }

        archive = Open(File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.Read), false);
    }

    /// <summary>Opens an EPUB file held in memory.</summary>
    /// <param name="epubData">The bytes of the EPUB file.</param>
    /// <exception cref="ArgumentNullException"><paramref name="epubData"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">The bytes are not a ZIP archive.</exception>
    public EpubArchive(byte[] epubData)
    {
        ArgumentNullException.ThrowIfNull(epubData);
        archive = Open(new MemoryStream(epubData), false);
    }

    /// <summary>Opens the EPUB file held in <paramref name="stream"/>.</summary>
    /// <param name="stream">The stream holding the EPUB file.</param>
    /// <param name="leaveOpen">
    /// <see langword="true"/> to leave <paramref name="stream"/> open when the archive is disposed or the stream is refused.
    /// </param>
    /// <exception cref="InvalidDataException">
    /// The stream is not a ZIP archive; the stream is disposed unless <paramref name="leaveOpen"/> is set.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    public EpubArchive(Stream stream, bool leaveOpen)
    {
        ArgumentNullException.ThrowIfNull(stream);
        archive = Open(stream, leaveOpen);
    }

    private static ZipArchive Open(Stream stream, bool leaveOpen)
    {
        try
        {
            return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen, Format.Constants.DefaultEncoding);
        }
        catch
        {
            if (!leaveOpen)
            {
                stream.Dispose();
            }

            throw;
        }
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
