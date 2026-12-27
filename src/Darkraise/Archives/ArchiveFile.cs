using System.Diagnostics.CodeAnalysis;
using Darkraise.Archives.Compression;
using Darkraise.Archives.Rar;
using Darkraise.Archives.Reading;
using Darkraise.Archives.SevenZip;
using Darkraise.Archives.Tar;
using Darkraise.Archives.Zip;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives;

/// <summary>
/// An archive that is read without unpacking it: ZIP, 7z, RAR and tar. One thread uses it at a time, and one entry is
/// read at a time.
/// </summary>
public sealed class ArchiveFile : IDisposable
{
    private const int StartBytes = 512;

    /// <summary>How much of a program is searched for the archive that it unpacks.</summary>
    private const int MaxProgramBytes = 1 << 20;

    private readonly IReadOnlyList<IByteSource> _sources;
    private readonly ArchiveOptions _options;
    private readonly ArchiveReader _reader;
    private EntryStream? _open;
    private bool _isDisposed;

    private ArchiveFile(IReadOnlyList<IByteSource> sources, ArchiveOptions options)
    {
        _sources = sources;
        _options = options;
        _reader = Guard(() => ReaderFor(sources, options));
    }

    /// <summary>The format of the archive.</summary>
    public ArchiveFormat Format => _reader.Format;

    /// <summary>The entries in the order of the archive.</summary>
    public IReadOnlyList<ArchiveEntry> Entries => _reader.Entries;

    /// <summary>
    /// Whether entries are packed together. Such an archive is read fast in the order of its entries: one that lies
    /// before the last one makes the reader start again.
    /// </summary>
    public bool IsSolid => _reader.IsSolid;

    /// <summary>The comment of the archive; null when it has none.</summary>
    public string? Comment => _reader.Comment;

    /// <summary>
    /// Opens the archive in a file. When it was split, its other files are found beside it by their names, whichever of
    /// them is given.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="options">How it is read.</param>
    /// <exception cref="MalformedFileException">The archive is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">It is no archive, or one of a kind that is not read.</exception>
    /// <exception cref="ImageLimitExceededException">It needs more than the options allow.</exception>
    /// <exception cref="ArchivePasswordException">Its list is encrypted, and the password is missing or wrong.</exception>
    public static ArchiveFile Open(string path, ArchiveOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var sources = new List<IByteSource>();
        try
        {
            foreach (string volume in ArchiveVolumes.Find(path))
                sources.Add(ByteSource.FromFile(volume));
        }
        catch
        {
            sources.ForEach(source => source.Dispose());
            throw;
        }

        return Open(sources, options);
    }

    /// <summary>Opens the archive in a source, which the archive closes when it is disposed.</summary>
    /// <param name="source">The bytes of the archive.</param>
    /// <param name="options">How it is read.</param>
    /// <inheritdoc cref="Open(string, ArchiveOptions?)" path="/exception"/>
    public static ArchiveFile Open(IByteSource source, ArchiveOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Open([source], options);
    }

    /// <summary>
    /// Opens an archive that lies in several files: the volumes of a RAR archive, or any archive that was cut into
    /// pieces. The archive closes them when it is disposed.
    /// </summary>
    /// <param name="sources">The files in their order.</param>
    /// <param name="options">How it is read.</param>
    /// <inheritdoc cref="Open(string, ArchiveOptions?)" path="/exception"/>
    public static ArchiveFile Open(IReadOnlyList<IByteSource> sources, ArchiveOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentOutOfRangeException.ThrowIfZero(sources.Count);
        try
        {
            return new ArchiveFile(sources, options ?? new ArchiveOptions());
        }
        catch
        {
            foreach (IByteSource source in sources)
                source.Dispose();
            throw;
        }
    }

    /// <summary>The first entry with a path; the case of letters does not count.</summary>
    /// <param name="path">The path as <see cref="ArchiveEntry.Path"/> has it.</param>
    /// <param name="entry">The entry.</param>
    public bool TryGetEntry(string path, [NotNullWhen(true)] out ArchiveEntry? entry)
    {
        entry = Entries.FirstOrDefault(one => string.Equals(one.Path, path, StringComparison.OrdinalIgnoreCase));
        return entry is not null;
    }

    /// <summary>
    /// Opens the content of an entry. The stream is read from its start to its end, where its length and checksum are
    /// tested; opening another entry ends it.
    /// </summary>
    /// <param name="entry">An entry of this archive.</param>
    /// <exception cref="ArgumentException">The entry is of another archive, or no file.</exception>
    /// <inheritdoc cref="Open(string, ArchiveOptions?)" path="/exception"/>
    public Stream OpenEntry(ArchiveEntry entry)
    {
        Check(entry);
        _open?.End();
        _open = null;
        return _open = Start(entry);
    }

    /// <summary>
    /// Opens the content of an entry of a ZIP archive, whose entries do not depend on each other: those that are open stay so.
    /// The stream must not be used after the archive was closed.
    /// </summary>
    internal Stream OpenBeside(ArchiveEntry entry)
    {
        Check(entry);
        return Format is ArchiveFormat.Zip ? Start(entry) : throw new InvalidOperationException("The archive is no ZIP archive.");
    }

    private EntryStream Start(ArchiveEntry entry) => new(Guard(() => _reader.Open(entry)), _options);

    private void Check(ArchiveEntry entry)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Index >= Entries.Count || !ReferenceEquals(Entries[entry.Index], entry))
            throw new ArgumentException("The entry is not one of this archive.", nameof(entry));
        if (entry.Kind is ArchiveEntryKind.Folder or ArchiveEntryKind.Other)
            throw new ArgumentException("The entry has no content.", nameof(entry));
        if (entry.Length > _options.MaxExpandedBytes)
            throw TooLarge(_options);
    }

    /// <summary>Reads the content of an entry.</summary>
    /// <param name="entry">An entry of this archive.</param>
    /// <param name="maxBytes">The most bytes it may have.</param>
    /// <inheritdoc cref="OpenEntry" path="/exception"/>
    public byte[] ReadEntry(ArchiveEntry entry, int maxBytes = 256 << 20)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Length > maxBytes)
            throw TooLong(maxBytes);
        using Stream stream = Format is ArchiveFormat.Zip ? OpenBeside(entry) : OpenEntry(entry);
        // The told length may be a lie, so that memory is taken only as the content comes.
        int expected = (int)Math.Min(entry.Length ?? maxBytes, maxBytes),
            length = 0;
        byte[] content = new byte[Math.Min(expected, 1 << 20)];
        while (true)
        {
            int read = stream.Read(content, length, content.Length - length);
            length += read;
            if (length < content.Length && read > 0)
                continue;
            if (read == 0 && length < content.Length)
                break;
            if (length == expected)
            {
                if (stream.ReadByte() >= 0)
                    throw TooLong(maxBytes);
                break;
            }

            Array.Resize(ref content, (int)Math.Min(expected, content.Length * 2L));
        }

        Array.Resize(ref content, length);
        return content;
    }

    /// <summary>Closes the archive.</summary>
    public void Dispose()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;
        _open?.End();
        _reader.Dispose();
        foreach (IByteSource source in _sources)
            source.Dispose();
    }

    internal static ImageLimitExceededException TooLarge(ArchiveOptions options) =>
        new($"More than {options.MaxExpandedBytes} bytes would have to be decoded for one entry.");

    internal static ImageLimitExceededException TooManyHeaders(ArchiveOptions options) =>
        new($"The headers of the archive have more than the {options.MaxHeaderBytes} bytes that are allowed.");

    private static ImageLimitExceededException TooLong(int max) => new($"The entry has more than {max} bytes.");

    private static ArchiveReader ReaderFor(IReadOnlyList<IByteSource> sources, ArchiveOptions options)
    {
        IByteSource first = sources[0];
        byte[] start = new byte[StartBytes];
        ReadOnlySpan<byte> bytes = start.AsSpan(0, first.ReadAt(0, start));
        long skipped = bytes.StartsWith("MZ"u8) || bytes.StartsWith("\u007FELF"u8) ? FindArchive(first) : 0;
        if (skipped > 0)
        {
            first = new TailSource(first, skipped);
            bytes = start.AsSpan(0, first.ReadAt(0, start));
        }

        if (bytes.StartsWith(RarReader.Mark5) || bytes.StartsWith(RarReader.Mark4))
            return new RarReader([first, .. sources.Skip(1)], bytes.StartsWith(RarReader.Mark5), options);
        IByteSource whole = sources.Count == 1 ? first : new JoinedSource([first, .. sources.Skip(1)]);
        if (bytes.StartsWith(SevenZipReader.Mark))
            return new SevenZipReader(whole, options);
        if (TarReader.IsTar(bytes))
            return new TarReader(whole, options);
        if (ZipReader.IsZip(whole, bytes))
            return new ZipReader(whole, options);
        throw new UnsupportedFormatException("The file is no archive of a kind that is known.");
    }

    // A program that unpacks itself holds the archive behind its own code; ZIP is found from the end instead.
    private static long FindArchive(IByteSource source)
    {
        byte[] program = new byte[(int)Math.Min(source.Length, MaxProgramBytes)];
        ReadOnlySpan<byte> bytes = program.AsSpan(0, source.ReadAt(0, program));
        int found = int.MaxValue;
        foreach (
            byte[] mark in (byte[][])
                [
                    [.. RarReader.Mark5],
                    [.. RarReader.Mark4],
                    [.. SevenZipReader.Mark],
                ]
        )
        {
            int at = bytes.IndexOf(mark);
            if (at >= 0)
                found = Math.Min(found, at);
        }

        // A program that unpacks a ZIP archive may well hold another archive, as an entry of it.
        return found == int.MaxValue || ZipReader.IsAtEnd(source) ? 0 : found;
    }

    // The decoders of .NET report damage in types of their own.
    private static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or OverflowException)
        {
            throw new MalformedFileException("The archive is damaged.", error);
        }
    }

    private sealed class EntryStream(OpenedEntry entry, ArchiveOptions options) : DecodingStream
    {
        private long _length;
        private bool _isEnded;
        private bool _isClosed;

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_isClosed, this);
            if (_isEnded || buffer.IsEmpty)
                return 0;
            int read;
            try
            {
                if (entry.Length - _length is { } left && left < buffer.Length)
                    buffer = buffer[..(int)left];
                read = buffer.IsEmpty ? 0 : entry.Content.Read(buffer);
            }
            catch (Exception error) when (error is InvalidDataException or EndOfStreamException or MalformedFileException)
            {
                throw entry.IsEncrypted
                    ? ArchivePasswordException.Of("")
                    : error as MalformedFileException ?? new MalformedFileException("The entry is damaged.", error);
            }

            _length += read;
            if (_length > options.MaxExpandedBytes)
                throw TooLarge(options);
            entry.Checksum?.Append(buffer[..read]);
            if (read == 0 || _length == entry.Length)
                Finish();
            return read;
        }

        internal void End() => _isClosed = true;

        protected override void Dispose(bool disposing)
        {
            _isClosed = true;
            base.Dispose(disposing);
        }

        private void Finish()
        {
            _isEnded = true;
            if (_length == entry.Length && HasMore())
                throw new MalformedFileException("The entry is damaged: it has more bytes than the archive says.");
            if (_length == (entry.Length ?? _length) && entry.Checksum?.Matches() != false)
                return;
            throw entry.IsEncrypted
                ? ArchivePasswordException.Of("")
                : new MalformedFileException("The entry is damaged: its length or its checksum is wrong.");
        }

        private bool HasMore()
        {
            try
            {
                return entry.Content.ReadByte() >= 0;
            }
            catch (Exception error) when (error is InvalidDataException or EndOfStreamException or MalformedFileException)
            {
                // All bytes were there; what is wrong behind them does not matter.
                return false;
            }
        }
    }
}
