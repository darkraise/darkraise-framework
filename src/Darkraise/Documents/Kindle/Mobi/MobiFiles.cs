using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>The pictures, fonts and sounds of a book, which are records behind its text.</summary>
internal sealed class MobiFiles
{
    private const int FontHeaderBytes = 24;
    private const int SoundHeaderBytes = 12;
    private const int StartBytes = 2048;

    private readonly PalmDatabase _database;
    private readonly long _maxBytes;
    private readonly long _first;
    private readonly Dictionary<int, BookResource> _byPlace = [];
    private readonly Dictionary<string, int> _byPath = new(StringComparer.Ordinal);

    internal MobiFiles(PalmDatabase database, MobiHeader header, KindleOptions options)
    {
        (_database, _maxBytes, _first) = (database, options.MaxResourceBytes, header.Files);
        for (long i = _first; i < database.Count; i++)
        {
            byte[] start = database.StartOf((int)i, StartBytes);
            // Behind this one stands a second book.
            if (start.AsSpan().StartsWith("BOUNDARY"u8))
                break;
            if (Identify(start) is not { } kind)
                continue;
            int place = (int)(i - _first);
            string path = string.Create(CultureInfo.InvariantCulture, $"{kind.Name}{place + 1:0000}.{kind.Extension}");
            _byPlace.Add(place, new BookResource(path, kind.Type));
            _byPath.Add(path, place);
        }
    }

    internal IEnumerable<BookResource> Resources => _byPlace.Values;

    /// <summary>A file by its place, from 0 on; null when there is none.</summary>
    internal BookResource? Find(long place) => place is >= 0 and <= int.MaxValue ? _byPlace.GetValueOrDefault((int)place) : null;

    internal byte[]? Read(string path)
    {
        if (!_byPath.TryGetValue(path, out int place))
            return null;
        int index = (int)(_first + place);
        if (_database.LengthOf(index) > _maxBytes)
            throw TooLong();
        byte[] record = _database.Record(index);
        if (record.AsSpan().StartsWith("FONT"u8))
            return ReadFont(record);
        return IsSound(record) ? record[SoundHeaderBytes..] : record;
    }

    private static bool IsSound(ReadOnlySpan<byte> record) =>
        record.Length > SoundHeaderBytes && (record.StartsWith("AUDI"u8) || record.StartsWith("VIDE"u8));

    private static (string Name, string Extension, string Type)? Identify(byte[] start)
    {
        if (MediaTypes.ImageOf(start) is { } image)
            return ("images/image", image["image/".Length..].Replace("jpeg", "jpg", StringComparison.Ordinal), image);
        if (start is [(byte)'B', (byte)'M', _, _, _, _, 0, 0, 0, 0, ..])
            return ("images/image", "bmp", "image/bmp");
        if (IsSound(start))
        {
            return start[0] == 'V' ? ("media/video", "mp4", "video/mp4") : ("media/audio", "mp3", "audio/mpeg");
        }

        if (!start.AsSpan().StartsWith("FONT"u8))
            return null;
        byte[] mark = new byte[4];
        try
        {
            using Stream font = OpenFont(start);
            font.ReadExactly(mark);
        }
        catch (Exception error) when (error is EndOfStreamException or InvalidDataException or MalformedFileException)
        {
            return null;
        }

        return mark switch
        {
            [(byte)'O', (byte)'T', (byte)'T', (byte)'O'] => ("fonts/font", "otf", "font/otf"),
            [0, 1, 0, 0] or [(byte)'t', (byte)'r', (byte)'u', (byte)'e'] => ("fonts/font", "ttf", "font/ttf"),
            [(byte)'w', (byte)'O', (byte)'F', (byte)'F'] => ("fonts/font", "woff", "font/woff"),
            [(byte)'w', (byte)'O', (byte)'F', (byte)'2'] => ("fonts/font", "woff2", "font/woff2"),
            _ => null,
        };
    }

    private static Stream OpenFont(byte[] record)
    {
        if (record.Length < FontHeaderBytes)
            throw PalmDatabase.Damaged("a font has no header");
        uint flags = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(8)),
            start = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(12)),
            keyLength = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(16)),
            keyStart = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(20));
        if (start > record.Length)
            throw PalmDatabase.Damaged("a font has no content");
        byte[] font = record[(int)start..];
        if ((flags & 2) != 0)
        {
            if (keyLength == 0 || keyStart > record.Length || keyLength > record.Length - keyStart)
                throw PalmDatabase.Damaged("a font has no key");
            ReadOnlySpan<byte> key = record.AsSpan((int)keyStart, (int)keyLength);
            int count = Math.Min(key.Length == 16 ? 1024 : 1040, font.Length);
            for (int i = 0; i < count; i++)
                font[i] ^= key[i % key.Length];
        }

        // A preset dictionary, which no reader has: .NET reports it as a failure to read the file.
        if ((flags & 1) != 0 && font.Length > 1 && (font[1] & 0x20) != 0)
            throw PalmDatabase.Damaged("a font is packed in an unknown way");
        var stream = new MemoryStream(font);
        return (flags & 1) != 0 ? new ZLibStream(stream, CompressionMode.Decompress) : stream;
    }

    private byte[] ReadFont(byte[] record)
    {
        try
        {
            using Stream font = OpenFont(record);
            using var bytes = new MemoryStream();
            byte[] buffer = new byte[1 << 16];
            while (font.Read(buffer) is > 0 and var count)
            {
                bytes.Write(buffer, 0, count);
                if (bytes.Length > _maxBytes)
                    throw TooLong();
            }

            return bytes.ToArray();
        }
        catch (InvalidDataException error)
        {
            throw new MalformedFileException("A font of the Kindle book is damaged.", error);
        }
    }

    private LimitExceededException TooLong() => new($"A file of the book has more than {_maxBytes} bytes.");
}
