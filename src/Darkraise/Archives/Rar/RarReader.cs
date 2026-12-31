using System.Text;
using Darkraise.Archives.Compression;
using Darkraise.Archives.Reading;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.Rar;

/// <summary>Reads RAR archives of the versions 2.9 to 5, in one file or in several volumes.</summary>
internal sealed class RarReader : ArchiveReader
{
    private const int MaxComment = 1 << 18;

    private readonly ArchiveOptions _options;
    private readonly RarHeaders _headers;
    private readonly List<RarFile> _files;

    // For each file, the one its run of solid files starts with; -1 when there is none.
    private readonly int[] _firsts;
    private readonly WorkBudget _work;
    private RarDecoder? _decoder;
    private int _next = -1;
    private RunStream? _open;

    internal RarReader(
        IReadOnlyList<IByteSource> volumes,
        bool isRar5,
        ArchiveOptions options,
        CancellationToken cancellationToken
    )
    {
        _options = options;
        _work = new WorkBudget(options.MaxExpandedBytes);
        _headers = isRar5 ? new Rar5Headers(options, cancellationToken) : new Rar4Headers(options, cancellationToken);
        foreach (IByteSource volume in volumes)
        {
            if (!_headers.Read(volume))
                break;
        }

        _files = _headers.Files;
        Format = isRar5 ? ArchiveFormat.Rar5 : ArchiveFormat.Rar4;
        Entries = [.. _files.Select(EntryOf)];
        _firsts = new int[_files.Count];
        int last = -1;
        for (int i = 0; i < _files.Count; i++)
        {
            // A stored file leaves the dictionary as it is.
            if (_files[i].Method != 0 && !_files[i].IsSolid)
                last = i;
            _firsts[i] = last;
        }
    }

    internal static ReadOnlySpan<byte> Mark4 => [(byte)'R', (byte)'a', (byte)'r', (byte)'!', 0x1A, 0x07, 0x00];

    internal static ReadOnlySpan<byte> Mark5 => [(byte)'R', (byte)'a', (byte)'r', (byte)'!', 0x1A, 0x07, 0x01, 0x00];

    internal override ArchiveFormat Format { get; }

    internal override bool IsSolid => _files.Exists(file => file.IsSolid);

    internal override string? Comment
    {
        get
        {
            if (_headers.Comment is not { IsEncrypted: false, Refusal: null, IsCut: false, Length: <= MaxComment } file)
                return null;
            try
            {
                byte[] text = new byte[file.Length.Value];
                Stream content = file.Method == 0 ? Packed(file) : new RarStream(NewDecoder(file.Dictionary), file, false);
                content.ReadExactly(text);
                return _headers.CommentOf(text);
            }
            catch (Exception error) when (error is FileFormatException or EndOfStreamException)
            {
                return null;
            }
        }
    }

    internal override OpenedEntry Open(ArchiveEntry entry, CancellationToken cancellationToken)
    {
        RarFile file = _files[entry.Index];
        CheckReadable(file);
        Checksum? checksum = file.Digest is { } digest ? new Blake2sp(digest) : Checksum.OfCrc(file.Crc);
        if (file.Method == 0)
        {
            var work = new WorkBudget(_options.MaxExpandedBytes, cancellationToken);
            return new OpenedEntry(Packed(file, work), file.Length, checksum);
        }

        _work.Renew(cancellationToken);

        int first = _firsts[entry.Index],
            start = first;
        long left = _options.MaxExpandedBytes;
        if (first < 0)
            throw new MalformedFileException("The solid RAR archive has no first file.");
        if (_decoder is not null && _open?.IsLost == false && _next > first && _next <= entry.Index)
        {
            Skip(_open, long.MaxValue, ref left, cancellationToken);
            start = _next;
        }
        else
        {
            StartRun(first);
        }

        _next = -1;
        for (int index = start; index <= entry.Index; index++)
        {
            RarFile one = _files[index];
            if (one.Method == 0)
                continue;
            CheckReadable(one);
            if (one.Length > left)
                throw ArchiveFile.TooLarge(_options);
            _open = new RunStream(new RarStream(_decoder!, one, one.IsSolid, _work));
            if (index != entry.Index)
                Skip(_open, long.MaxValue, ref left, cancellationToken);
        }

        _next = entry.Index + 1;
        return new OpenedEntry(_open!, file.Length, checksum, IsShared: true);
    }

    private static void CheckReadable(RarFile file)
    {
        if (file.IsEncrypted)
            throw new UnsupportedFormatException("The entry is encrypted, which is not read in a RAR archive.");
        if (file.Refusal is not null)
            throw new UnsupportedFormatException(file.Refusal);
        if (file.IsCut)
            throw new MalformedFileException("The entry goes on in a volume of the RAR archive that is missing.");
    }

    // The files of one run may name dictionaries of different sizes; the largest one holds for all.
    private void StartRun(int first)
    {
        long size = 1 << 18;
        for (
            int index = first;
            index < _files.Count && (index == first || _files[index].IsSolid || _files[index].Method == 0);
            index++
        )
            size = Math.Max(size, _files[index].Dictionary);
        if (_decoder?.WindowSize == size)
            return;
        _decoder = null;
        _decoder = NewDecoder(size);
    }

    private RarDecoder NewDecoder(long size) =>
        Format == ArchiveFormat.Rar4
            ? new Rar4Decoder(_options.MaxDictionaryBytes)
            : new Rar5Decoder(new DictionaryBudget(_options.MaxDictionaryBytes).Take(Math.Max(size, 1 << 18)));

    private static JoinedStream Packed(RarFile file, WorkBudget? work = null) =>
        new(file.Parts.Select(part => new SourceStream(part.Source, part.At, part.Length, work)));

    private static ArchiveEntry EntryOf(RarFile file, int index) =>
        new(index, file.Path)
        {
            Kind = file.Kind,
            Length = file.Length,
            Modified = file.Modified,
            IsEncrypted = file.IsEncrypted,
            LinkTarget = file.LinkTarget,
        };

    private sealed class RarStream : DecodingStream
    {
        private readonly RarDecoder _decoder;

        internal RarStream(RarDecoder decoder, RarFile file, bool isSolid, WorkBudget? work = null)
        {
            _decoder = decoder;
            decoder.Start(Packed(file, work), file.Length, isSolid);
        }

        public override int Read(Span<byte> buffer) => _decoder.Read(buffer);
    }
}

/// <summary>Reads the headers of a RAR archive, one volume after the other.</summary>
internal abstract class RarHeaders(ArchiveOptions options, CancellationToken cancellationToken)
{
    private RarFile? _split;
    private long _headerBytes;

    internal List<RarFile> Files { get; } = [];

    internal RarFile? Comment { get; private protected set; }

    /// <summary>Reads a volume; false when no other belongs to the archive.</summary>
    internal abstract bool Read(IByteSource source);

    internal abstract string CommentOf(byte[] text);

    private protected ArchiveOptions Options { get; } = options;

    private protected bool IgnoresChecksums => Options.IgnoresHeaderChecksums;

    private protected void Account(int size)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _headerBytes += size;
        if (_headerBytes > Options.MaxHeaderBytes)
            throw ArchiveFile.TooManyHeaders(Options);
    }

    private protected static MalformedFileException Damaged() => new("A header of the RAR archive is damaged.");

    private protected static UnsupportedFormatException Encrypted() =>
        new("The list of the RAR archive is encrypted, which is not read.");

    /// <summary>Adds a file, or a part to the one that the volume before it left open.</summary>
    private protected void Add(RarFile file, IByteSource source, long at, long length, bool isContinued, bool goesOn)
    {
        if (length < 0 || at > source.Length)
            throw Damaged();
        // The last file of a truncated archive is read as far as it goes.
        length = Math.Min(length, source.Length - at);
        if (isContinued)
        {
            // Without the volume before it nothing can be done with the part.
            if (_split is null || _split.Path != file.Path)
                return;
            (_split.Crc, _split.Digest) = (file.Crc, file.Digest);
            file = _split;
        }
        else
        {
            if (Files.Count == Options.MaxEntries)
                throw new ImageLimitExceededException($"The archive has more than {Options.MaxEntries} entries.");
            Files.Add(file);
        }

        file.Parts.Add((source, at, length));
        file.IsCut = goesOn;
        _split = goesOn ? file : null;
    }
}
