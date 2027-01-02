using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Archives.Compression;
using Darkraise.Archives.Reading;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.SevenZip;

/// <summary>Reads 7z archives.</summary>
internal sealed class SevenZipReader : ArchiveReader
{
    private const int StartBytes = 32;

    private readonly IByteSource _source;
    private readonly ArchiveOptions _options;
    private readonly SevenZipCrypto _crypto;
    private readonly SevenZipHeader _header;
    private readonly long[] _packedAt;
    private readonly WorkBudget _work;
    private RunStream? _output;
    private int _folder = -1;
    private int _part;
    private ExactStream? _open;

    internal SevenZipReader(IByteSource source, ArchiveOptions options, CancellationToken cancellationToken)
    {
        _source = source;
        _options = options;
        _work = new WorkBudget(options.MaxExpandedBytes);
        _crypto = new SevenZipCrypto(options.Password);
        _header = ReadHeader(cancellationToken);
        _packedAt = PlacesOf(_header);
        Entries = [.. _header.Files.Select(EntryOf)];
    }

    internal static ReadOnlySpan<byte> Mark => [(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C];

    internal override ArchiveFormat Format => ArchiveFormat.SevenZip;

    internal override bool IsSolid => _header.Folders.Any(folder => folder.PartSizes.Length > 1);

    internal override OpenedEntry Open(ArchiveEntry entry, CancellationToken cancellationToken)
    {
        SevenZipFile file = _header.Files[entry.Index];
        if (file.Folder < 0)
            return new OpenedEntry(Stream.Null, 0, null);

        SevenZipFolder folder = _header.Folders[file.Folder];
        long size = folder.PartSizes[file.Part],
            left = _options.MaxExpandedBytes;
        _work.Renew(cancellationToken);
        try
        {
            if (_folder != file.Folder || _part > file.Part || _output?.IsLost != false)
            {
                _output?.Dispose();
                _folder = -1;
                _output = new RunStream(OpenFolder(_header, _packedAt, file.Folder, _work));
                (_folder, _part, _open) = (file.Folder, 0, null);
            }

            long before = 0;
            for (int i = _part; i < file.Part; i++)
                before = checked(before + folder.PartSizes[i]);
            if (before > _options.MaxExpandedBytes - Math.Min(size, _options.MaxExpandedBytes))
                throw ArchiveFile.TooLarge(_options);
            Skip(_open, long.MaxValue, ref left, cancellationToken);
            _open = null;
            // Where a search that does not come to its end leaves the stream is not known.
            _folder = -1;
            Skip(_output, before, ref left, cancellationToken);
            _folder = file.Folder;
        }
        catch (Exception error)
            when (folder.IsEncrypted && error is (MalformedFileException or InvalidDataException or EndOfStreamException))
        {
            throw ArchivePasswordException.Of(_options.Password);
        }

        _part = file.Part + 1;
        _open = new ExactStream(_output, size);
        return new OpenedEntry(_open, size, Checksum.OfCrc(folder.PartCrcs[file.Part]), folder.IsEncrypted, IsShared: true);
    }

    public override void Dispose()
    {
        _open?.Dispose();
        _output?.Dispose();
        base.Dispose();
    }

    private ArchiveEntry EntryOf(SevenZipFile file, int index)
    {
        // The upper half holds the mode when a Unix system wrote the archive.
        uint attributes = file.Attributes ?? 0,
            mode = (attributes & 0x8000) != 0 ? attributes >> 28 : 0;
        SevenZipFolder? folder = file.Folder < 0 ? null : _header.Folders[file.Folder];
        return new ArchiveEntry(index, file.Name)
        {
            Kind =
                file.IsDirectory || (attributes & 0x10) != 0 ? ArchiveEntryKind.Folder
                : mode == 0xA || (attributes & 0x400) != 0 ? ArchiveEntryKind.Link
                : ArchiveEntryKind.File,
            Length = folder?.PartSizes[file.Part] ?? 0,
            Modified = file.Modified,
            IsEncrypted = folder?.IsEncrypted == true,
        };
    }

    private SevenZipHeader ReadHeader(CancellationToken cancellationToken)
    {
        byte[] start = new byte[StartBytes];
        Fill(start, 0);
        var reader = new HeaderReader(start);
        reader.Take(8);
        uint startCrc = reader.UInt32();
        if (Crc32.Compute(start.AsSpan(12)) != startCrc && !_options.IgnoresHeaderChecksums)
            throw new MalformedFileException("The start of the 7z archive is damaged.");
        ulong offset = reader.UInt64(),
            size = reader.UInt64();
        uint crc = reader.UInt32();
        if (size == 0)
            return new SevenZipHeader();
        if (
            size > (ulong)_source.Length
            || offset > (ulong)_source.Length - size
            || StartBytes + offset + size > (ulong)_source.Length
        )
            throw new MalformedFileException("The 7z archive is not whole: its list lies behind its end.");
        byte[] data = new byte[HeaderSize((long)size)];
        Fill(data, StartBytes + (long)offset);
        if (Crc32.Compute(data) != crc && !_options.IgnoresHeaderChecksums)
            throw new MalformedFileException("The list of the 7z archive is damaged.");

        for (int depth = 0; depth < 5; depth++)
        {
            var header = new SevenZipHeader();
            var content = new HeaderReader(data);
            ulong id = content.SevenZipNumber();
            if (id == 1)
            {
                header.ReadHeader(ref content, _options.MaxEntries);
                return header;
            }

            if (id != 0x17)
                break;
            header.ReadStreams(ref content, _options.MaxEntries);
            if (header.Folders.Length == 0)
                return header;
            data = Unpack(header, cancellationToken);
        }

        throw new MalformedFileException("The list of the 7z archive is damaged.");
    }

    private int HeaderSize(long size) =>
        size <= _options.MaxHeaderBytes
            ? (int)size
            : throw new ImageLimitExceededException(
                $"The list of the archive has {size} bytes, and {_options.MaxHeaderBytes} are allowed."
            );

    private byte[] Unpack(SevenZipHeader header, CancellationToken cancellationToken)
    {
        SevenZipFolder folder = header.Folders[0];
        byte[] data = new byte[HeaderSize(folder.Size)];
        try
        {
            var work = new WorkBudget(_options.MaxHeaderBytes, cancellationToken);
            using Stream output = OpenFolder(header, PlacesOf(header), 0, work);
            output.ReadExactly(data);
        }
        catch (Exception error) when (folder.IsEncrypted && error is MalformedFileException or EndOfStreamException)
        {
            throw ArchivePasswordException.Of(_options.Password);
        }

        if (folder.Crc is { } crc && Crc32.Compute(data) != crc && !_options.IgnoresHeaderChecksums)
        {
            throw folder.IsEncrypted
                ? ArchivePasswordException.Of(_options.Password)
                : new MalformedFileException("The list of the 7z archive is damaged.");
        }

        return data;
    }

    private void Fill(Span<byte> buffer, long offset)
    {
        if (_source.ReadAt(offset, buffer) != buffer.Length)
            throw new MalformedFileException("The 7z archive is not whole.");
    }

    private long[] PlacesOf(SevenZipHeader header)
    {
        long[] places = new long[header.PackedSizes.Length];
        long at = StartBytes;
        if (header.PackedAt > _source.Length - at)
            throw new MalformedFileException("The 7z archive is not whole.");
        at += header.PackedAt;
        for (int i = 0; i < places.Length; i++)
        {
            places[i] = at;
            if (header.PackedSizes[i] > _source.Length - at)
                throw new MalformedFileException("The 7z archive is not whole.");
            at += header.PackedSizes[i];
        }

        return places;
    }

    private FolderStream OpenFolder(SevenZipHeader header, long[] places, int index, WorkBudget work)
    {
        SevenZipFolder folder = header.Folders[index];
        bool[] isOpen = new bool[folder.Coders.Length];
        var memory = new DictionaryBudget(_options.MaxDictionaryBytes);
        var decoders = new List<Stream>();
        try
        {
            return new FolderStream(OpenOutput(folder.MainOutput), decoders);
        }
        catch
        {
            decoders.ForEach(decoder => decoder.Dispose());
            throw;
        }

        Stream OpenOutput(int output)
        {
            int place = Array.FindLastIndex(folder.Coders, coder => coder.FirstOutput <= output);
            SevenZipCoder coder = folder.Coders[place];
            if (coder.Outputs != 1 || isOpen[place])
                throw new UnsupportedFormatException("The 7z archive binds its decoders in a way that is not known.");
            isOpen[place] = true;
            var inputs = new Stream[coder.Inputs];
            for (int i = 0; i < inputs.Length; i++)
                inputs[i] = OpenInput(coder.FirstInput + i);
            Stream decoder = Decoder(coder, inputs, folder.Sizes[output], memory, work);
            decoders.Add(decoder);
            return new ExactStream(decoder, folder.Sizes[output]);
        }

        Stream OpenInput(int input)
        {
            if (folder.Bound[input] >= 0)
                return new CountedStream(OpenOutput(folder.Bound[input]), work);
            int packed = folder.FirstPacked + Array.IndexOf(folder.Packed, input);
            return new SourceStream(_source, places[packed], header.PackedSizes[packed], work);
        }
    }

    private Stream Decoder(SevenZipCoder coder, Stream[] inputs, long size, DictionaryBudget memory, WorkBudget work)
    {
        if (coder.Inputs != (coder.Method == 0x0303011B ? 4 : 1))
            throw new MalformedFileException("The 7z archive gives a decoder a wrong number of streams.");
        Stream input = inputs[0];
        byte[] properties = coder.Properties;
        return coder.Method switch
        {
            0x00 => input,
            0x21 when properties.Length == 1 => new Lzma2Stream(input, properties[0], size, memory),
            0x030101 => new LzmaStream(input, properties, size, memory),
            0x030401 when properties.Length >= 5 => new Ppmd7Stream(
                input,
                properties[0],
                BinaryPrimitives.ReadUInt32LittleEndian(properties.AsSpan(1)),
                size,
                memory
            ),
            0x040108 => new DeflateStream(input, CompressionMode.Decompress),
            0x040109 => new Deflate64Stream(input),
            0x040202 => new BZip2Stream(input),
            SevenZipFolder.AesMethod => _crypto.Open(input, properties, work),
            0x03 => new DeltaStream(input, (properties.Length > 0 ? properties[0] : 0) + 1),
            0x0303011B => new Bcj2Stream(inputs[0], inputs[1], inputs[2], inputs[3], size),
            0x04 or 0x03030103 => Branch(BranchKind.X86),
            0x05 or 0x03030205 => Branch(BranchKind.PowerPc),
            0x06 or 0x03030401 => Branch(BranchKind.Itanium),
            0x07 or 0x03030501 => Branch(BranchKind.Arm),
            0x08 or 0x03030701 => Branch(BranchKind.Thumb),
            0x09 or 0x03030805 => Branch(BranchKind.Sparc),
            0x0A => Branch(BranchKind.Arm64),
            0x0B => Branch(BranchKind.RiscV),
            _ => throw new UnsupportedFormatException($"The 7z archive uses method {coder.Method:X}, which is not known."),
        };

        BranchStream Branch(BranchKind kind) =>
            new(input, new BranchFilter(kind, properties.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(properties) : 0));
    }

    /// <summary>What a folder gives, with all of its decoders, some of which hold memory that is not managed.</summary>
    internal sealed class FolderStream(Stream output, List<Stream> decoders) : DecodingStream
    {
        public override int Read(Span<byte> buffer) => output.Read(buffer);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                decoders.ForEach(decoder => decoder.Dispose());
            base.Dispose(disposing);
        }
    }
}
