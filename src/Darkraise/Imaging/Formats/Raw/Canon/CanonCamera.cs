// Origin: https://dechifro.org/dcraw/dcraw.c (parse_makernote)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>What a file states of its sensor.</summary>
/// <param name="Width">The width of the stored picture, covered columns included.</param>
/// <param name="Height">The height of the stored picture.</param>
/// <param name="Picture">The part that makes a full picture, in coordinates of the stored one.</param>
/// <param name="Crop">The part of the aspect ratio the photographer chose, likewise; empty when none is stated.</param>
internal sealed record CanonSensor(int Width, int Height, RectI Picture, RectI Crop)
{
    /// <summary>
    /// Reads the seventeen numbers of a sensor's description: its size, and the first and last column and row of the picture.
    /// Null when they are none.
    /// </summary>
    /// <param name="numbers">Tag 0xE0 of a maker note, or record 0x1031 of a CRW.</param>
    /// <param name="aspect">Tag 0x9A: the ratio, then the width, height, left and top of its part, counted from the picture.</param>
    public static CanonSensor? Read(ReadOnlySpan<long> numbers, ReadOnlySpan<long> aspect)
    {
        const int Used = 9;
        if (numbers.Length < Used || numbers[..Used].ContainsAnyExceptInRange(0, ushort.MaxValue))
            return null;

        (int left, int top) = ((int)numbers[5], (int)numbers[6]);
        var picture = new RectI(left, top, (int)numbers[7] - left + 1, (int)numbers[8] - top + 1);
        if (numbers[1] == 0 || numbers[2] == 0 || picture.Width <= 0 || picture.Height <= 0)
            return null;

        bool hasCrop =
            aspect.Length >= 5
            && aspect[1] is > 0 and <= ushort.MaxValue
            && aspect[2] is > 0 and <= ushort.MaxValue
            && aspect[3] is >= 0 and <= ushort.MaxValue
            && aspect[4] is >= 0 and <= ushort.MaxValue;
        RectI crop = hasCrop ? new RectI(left + (int)aspect[3], top + (int)aspect[4], (int)aspect[1], (int)aspect[2]) : default;
        return new CanonSensor((int)numbers[1], (int)numbers[2], picture, crop);
    }
}

/// <summary>The camera of a file, by its maker note.</summary>
internal sealed record CanonCamera
{
    /// <summary>The model's number, or 0.</summary>
    public uint Id { get; init; }

    /// <summary>The model's name as <see cref="CameraTable"/> has it, else as the file does.</summary>
    public required string Model { get; init; }

    /// <summary>The as-shot gains of red, green and blue; empty when the file states none.</summary>
    public double[] Gains { get; init; } = [];

    /// <summary>The sensor, or null.</summary>
    public CanonSensor? Sensor { get; init; }

    /// <summary>The black of red, of green in the rows of red and of blue, and of blue; empty when the file states none.</summary>
    public int[] Black { get; init; } = [];

    /// <summary>The gains of a small raw's red, green and blue, in units of 1/1024; empty when the file states none.</summary>
    public int[] SmallRawGains { get; init; } = [];

    /// <summary>The firmware's version, 1.0.7 as 1,000,007, or 0.</summary>
    public int Firmware { get; init; }

    /// <summary>The camera's colour facts.</summary>
    public RawCameraColor Color => VendorFacts.Color("Canon", Model, Gains);

    /// <summary>Reads a maker note.</summary>
    /// <param name="model">The model as the file states it, without the maker's name.</param>
    /// <param name="note">The maker note, or null.</param>
    /// <param name="colors">The directory with the colour data of the shot: the note itself but in a CR3.</param>
    public static CanonCamera Read(string model, MakerNote? note, MakerNote? colors)
    {
        const ushort ModelId = 0x10;
        const ushort AspectInfo = 0x9A;
        const ushort SensorInfo = 0xE0;
        if (note is null)
            return new CanonCamera { Model = model };

        uint id = note.Integers(ModelId) is [var number, ..] ? (uint)number : 0;
        var camera = new CanonCamera
        {
            Id = id,
            Model = CanonModels.Name(id, model),
            Firmware = ReadFirmware(note),
            Sensor = CanonSensor.Read(note.Integers(SensorInfo), note.Integers(AspectInfo)),
            Gains = ReadOldGains(note),
        };
        if (CanonColorData.Read(colors ?? note) is { } data)
            camera = camera with { Gains = data.Gains, Black = data.Black, SmallRawGains = data.SmallRawGains };
        return IsMultiShot(note) || (colors is not null && IsMultiShot(colors)) ? camera with { Gains = [1, 1, 1] } : camera;
    }

    // Several shots of one scene, which the camera has balanced and joined.
    private static bool IsMultiShot(MakerNote note)
    {
        const ushort MultiShot = 0x4021;
        return note.Integers(MultiShot) is [not 0, not 0, ..];
    }

    // The gains of the first cameras: a table with a row for each setting of the white balance.
    private static double[] ReadOldGains(MakerNote note)
    {
        const ushort ShotInfo = 0x04;
        const ushort ByteTable = 0x29;
        const ushort ShortTable = 0xA4;
        long balance = note.Integers(ShotInfo) is { Length: > 26 and < 35 } shot ? (ushort)shot[7] : 0;
        if (note.Integers(ShortTable) is { Length: > 0 } rows)
        {
            const int RowLength = 24;
            return balance * RowLength + 3 <= rows.Length
                ? Array.ConvertAll(rows[(int)(balance * RowLength)..][..3], ToGain)
                : [];
        }

        byte[] bytes = note.Bytes(ByteTable);
        int row = balance < 18 ? "012347800000005896"[(int)balance] - '0' : 0;
        int at = 8 + row * 32;
        if (bytes.Length < at + 12)
            return [];

        return [Number(at + 4), Number(at), Number(at + 8)];

        static double ToGain(long value) => value;

        double Number(int offset) =>
            note.LittleEndian
                ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset))
                : BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset));
    }

    // "Firmware Version 1.0.7"
    private static int ReadFirmware(MakerNote note)
    {
        const ushort FirmwareVersion = 0x07;
        ReadOnlySpan<byte> text = note.Bytes(FirmwareVersion);
        int first = text.IndexOfAnyInRange((byte)'0', (byte)'9');
        if (first < 0)
            return 0;

        int version = 0;
        int part = 0;
        int parts = 0;
        foreach (byte letter in text[first..])
        {
            if (letter is >= (byte)'0' and <= (byte)'9')
                part = Math.Min(part * 10 + letter - '0', 999);
            else if (letter == '.' && parts < 2)
                (version, part, parts) = (version * 1000 + part, 0, parts + 1);
            else
                break;
        }

        version = version * 1000 + part;
        for (; parts < 2; parts++)
            version *= 1000;
        return version;
    }
}

/// <summary>The colour data of a shot, whose layout changed with nearly every generation of cameras.</summary>
/// <param name="Gains">As <see cref="CanonCamera.Gains"/>.</param>
/// <param name="Black">As <see cref="CanonCamera.Black"/>.</param>
/// <param name="SmallRawGains">As <see cref="CanonCamera.SmallRawGains"/>.</param>
internal sealed record CanonColorData(double[] Gains, int[] Black, int[] SmallRawGains)
{
    private const ushort Tag = 0x4001;
    private const int Least = 500;

    // Places in the data, counted in shorts; 0 for what a layout has not.
    private readonly record struct Layout(int Gains, int Black = 0, int OtherBlack = 0, int SmallRaw = 0);

    /// <summary>Reads the data; null when the directory has none.</summary>
    public static CanonColorData? Read(MakerNote note)
    {
        const int Most = 2 * ushort.MaxValue;
        if (note.Locate(Tag).Length > Most)
            return null;

        // The PowerShots and the first EOS M store the numbers as bytes, which the entry counts, and so does the layout.
        byte[] bytes = note.Bytes(Tag);
        int count = note.Integers(Tag) is { Length: > 0 } integers ? integers.Length : bytes.Length;
        if (count <= Least)
            return null;

        int[] data = new int[bytes.Length / sizeof(ushort)];
        for (int i = 0; i < data.Length; i++)
        {
            ReadOnlySpan<byte> number = bytes.AsSpan(i * sizeof(ushort));
            data[i] = note.LittleEndian
                ? BinaryPrimitives.ReadUInt16LittleEndian(number)
                : BinaryPrimitives.ReadUInt16BigEndian(number);
        }

        Layout layout = Find(count, (short)data[0]);
        int[] black = FourAt(data, layout.Black);
        if (black.AsSpan().IndexOfAnyExcept(0) < 0)
            black = FourAt(data, layout.OtherBlack);
        return new CanonColorData(
            FourAt(data, layout.Gains) is [var red, var green, _, var blue] ? [red, green, blue] : [],
            black.AsSpan().IndexOfAnyExcept(0) < 0 ? [] : black,
            FourAt(data, layout.SmallRaw) is [var smallRed, var smallGreen, _, var smallBlue]
                ? [smallRed, smallGreen, smallBlue]
                : []
        );
    }

    private static int[] FourAt(int[] data, int place) => place > 0 && place + 4 <= data.Length ? data[place..(place + 4)] : [];

    // By the count of the entry, and among those of one length by the version in the first one.
    private static Layout Find(int length, int version) =>
        length switch
        {
            582 => new Layout(0x19, 0xA6),
            653 => new Layout(0x22, 0x11E),
            796 => new Layout(0x3F, 0xC4),
            674 or 692 or 702 or 1227 or 1250 or 1251 or 1337 or 1338 or 1346 => new Layout(
                0x3F,
                version switch
                {
                    4 or 5 => 0x2B4,
                    6 or 7 => 0x2CB,
                    9 => 0x2CF,
                    _ => 0xE7,
                },
                SmallRaw: 0x4E
            ),
            1273 or 1275 => new Layout(0x3F, 0x1DF, SmallRaw: 0x62),
            1312 or 1313 or 1316 or 1506 => new Layout(0x3F, version == 11 ? 0x2D8 : 0x1F8, SmallRaw: 0x7B),
            1353 or 1560 or 1592 or 1602 => new Layout(0x3F, version == 14 ? 0x22C : 0x30A, SmallRaw: 0x80),
            1816 or 1820 or 1824 => new Layout(0x47, 0x318, 0x149),
            1770 or 2024 or 3656 => new Layout(0x55, 0x326, 0x157),

            // The EOS R6 Mark III and R50 V: the length of older cameras with the places of the EOS R1, not known to LibRaw.
            3778 when version >= 64 => new Layout(0x69, 0x290, 0x17F),
            3778 or 3973 => new Layout(0x69, 0x27C, 0x16B),
            4528 => new Layout(0x69, 0x290, 0x17F),
            5120 => new Layout(0x47, version == -4 ? 0x14D : 0x108),
            _ => new Layout(0x3F),
        };
}
