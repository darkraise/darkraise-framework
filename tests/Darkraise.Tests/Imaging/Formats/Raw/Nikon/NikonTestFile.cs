using System.Buffers.Binary;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Nikon;

// A NEF with nothing in it but what the reader looks at.
internal sealed class NikonTestFile
{
    // The bytes of an element of each type.
    private static readonly Dictionary<ushort, int> s_sizes = new()
    {
        [2] = 1,
        [3] = 2,
        [4] = 4,
        [5] = 8,
        [7] = 1,
    };

    private readonly List<(ushort Tag, ushort Type, byte[] Value)> _note = [];

    public string Model { get; init; } = "NIKON TEST";

    public required int Width { get; init; }

    public required int Height { get; init; }

    // Fujifilm's two tags for the size count in any file.
    public ushort WidthTag { get; init; } = 256;

    public ushort HeightTag { get; init; } = 257;

    public int Bits { get; init; } = 12;

    public int Compression { get; init; } = 34713;

    public int Samples { get; init; } = 1;

    public bool Little { get; init; } = true;

    public required byte[][] Strips { get; init; }

    public byte[]? Pattern { get; init; } = [0, 1, 1, 2];

    // Where the first directory says that a JPEG preview lies.
    public (int Offset, int Length)? Preview { get; init; }

    // The value as hexadecimal digits, in the file's order.
    public NikonTestFile Note(ushort tag, ushort type, string value)
    {
        _note.Add((tag, type, Hex(value)));
        return this;
    }

    public byte[] Build()
    {
        var tiff = new TiffTestFile(Little);
        TiffTestDirectory raw = tiff.NewDirectory()
            .Long(WidthTag, (uint)Width)
            .Long(HeightTag, (uint)Height)
            .Short(258, Bits)
            .Short(259, Compression)
            .Short(277, Samples)
            .Segments(Strips);
        if (Pattern is not null)
            raw.Bytes(33422, 1, Pattern);

        TiffTestDirectory first = tiff.Add(tiff.NewDirectory()).Ascii(271, "NIKON CORPORATION").Ascii(272, Model);
        first.Pointer(330, raw);
        if (Preview is { } preview)
            first.Long(513, (uint)preview.Offset).Long(514, (uint)preview.Length);
        if (_note.Count != 0)
            first.Bytes(37500, 7, BuildNote());
        return tiff.Build();
    }

    // A TIFF structure of its own, ten bytes behind a signature.
    private byte[] BuildNote()
    {
        const int Structure = 10;
        const int Directory = 8;
        const int EntryBytes = 12;
        int data = Directory + 2 + _note.Count * EntryBytes + 4;
        byte[] note = new byte[Structure + data + _note.Sum(entry => entry.Value.Length + 1)];
        "Nikon\0\u0002\u0010\0\0"u8.CopyTo(note);
        Span<byte> tiff = note.AsSpan(Structure);
        (Little ? "II*\0"u8 : "MM\0*"u8).CopyTo(tiff);
        Write32(tiff[4..], Directory);
        Write16(tiff[Directory..], (ushort)_note.Count);
        for (int i = 0; i < _note.Count; i++)
        {
            (ushort tag, ushort type, byte[] value) = _note[i];
            Span<byte> entry = tiff.Slice(Directory + 2 + i * EntryBytes, EntryBytes);
            Write16(entry, tag);
            Write16(entry[2..], type);
            Write32(entry[4..], (uint)(value.Length / s_sizes[type]));
            if (value.Length <= 4)
            {
                value.CopyTo(entry[8..]);
                continue;
            }

            Write32(entry[8..], (uint)data);
            value.CopyTo(tiff[data..]);
            data += value.Length;
        }

        return note;
    }

    private void Write16(Span<byte> place, ushort value)
    {
        if (Little)
            BinaryPrimitives.WriteUInt16LittleEndian(place, value);
        else
            BinaryPrimitives.WriteUInt16BigEndian(place, value);
    }

    private void Write32(Span<byte> place, uint value)
    {
        if (Little)
            BinaryPrimitives.WriteUInt32LittleEndian(place, value);
        else
            BinaryPrimitives.WriteUInt32BigEndian(place, value);
    }
}
