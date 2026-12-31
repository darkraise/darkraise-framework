using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Sigma;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.Sigma;

// Small X3F files, with a sensor of 12x8 places whose border is shielded: the first and the last row and column.
internal sealed class X3fTestFile
{
    public const int Width = 12;
    public const int Height = 8;

    private const int HeaderBytes = 232;
    private const uint Key = 0x94C2_7BD1;

    // The code of a difference of so many bits, 0-12: the table of the DP1.
    private static readonly string[] s_codes =
    [
        "110111",
        "110110",
        "11010",
        "1010",
        "0001",
        "1111",
        "0111",
        "1110",
        "0110",
        "1100",
        "001",
        "010",
        "100",
    ];

    private readonly List<(string Name, uint[] Fields, byte[] Data)> _sections = [];
    private readonly List<(string Name, byte[] Entry)> _settings =
    [
        Numbers("KeepImageArea", [4], [0, 0, Width - 1, Height - 1]),
        Numbers("ActiveImageArea", [4], [2, 1, 9, 6]),
        Numbers("DarkShieldTop", [4], [1, 0, 10, 0]),
        Numbers("DarkShieldBottom", [4], [1, 7, 10, 7]),
        Numbers("DarkShieldColRange", [2, 2], [0, 0, 11, 11]),
        Words("SaturationLevel", 4000, 4100, 4200),
    ];

    public uint Version { get; init; } = 0x2_0002;

    public string Balance { get; init; } = "Auto";

    public uint Rotation { get; init; }

    public (string Name, string Value)[] Properties { get; init; } = [("CAMMANUF", "SIGMA"), ("CAMMODEL", "SIGMA Made")];

    public static RawFrame Read(byte[] file, int workers = 1) =>
        new SigmaX3fReader().ReadFrame(ByteSource.FromMemory(file), CameraStream.Context(workers));

    // An image: its type, format, columns, rows and the distance of its rows.
    public X3fTestFile Image(uint type, uint format, byte[] data, uint width = Width, uint height = Height, uint stride = 0)
    {
        _sections.Add(("SECi", [type, format, width, height, stride], data));
        return this;
    }

    // In place of the setting of this name, or after the others.
    public X3fTestFile With(params ReadOnlySpan<(string Name, byte[] Entry)> settings)
    {
        foreach ((string Name, byte[] Entry) setting in settings)
        {
            Without(setting.Name);
            _settings.Add(setting);
        }

        return this;
    }

    public X3fTestFile Without(string name)
    {
        _settings.RemoveAll(setting => setting.Name == name);
        return this;
    }

    public static (string, byte[]) Numbers(string name, int[] sizes, params uint[] numbers) =>
        Matrix(name, 1, sizes, numbers, sizeof(uint), BinaryPrimitives.WriteUInt32LittleEndian);

    public static (string, byte[]) Words(string name, params short[] numbers) =>
        Matrix(name, 0, [numbers.Length], numbers, sizeof(short), BinaryPrimitives.WriteInt16LittleEndian);

    public static (string, byte[]) Floats(string name, int[] sizes, params float[] numbers) =>
        Matrix(name, 3, sizes, numbers, sizeof(float), BinaryPrimitives.WriteSingleLittleEndian);

    public static (string, byte[]) Bytes(string name, byte number) =>
        Matrix(name, 5, [1], [number], 1, (span, value) => span[0] = value);

    public static (string, byte[]) List(string name, params (string Key, string Value)[] pairs)
    {
        var texts = new MemoryStream();
        byte[] value = new byte[8 + pairs.Length * 8];
        Put(value, 0, (uint)pairs.Length);
        for (int i = 0; i < pairs.Length; i++)
        {
            Put(value, 8 + i * 8, (uint)texts.Length);
            texts.Write(Encoding.ASCII.GetBytes(pairs[i].Key + "\0"));
            Put(value, 12 + i * 8, (uint)texts.Length);
            texts.Write(Encoding.ASCII.GetBytes(pairs[i].Value + "\0"));
        }

        return (
            name,
            Entry("CMbP", name, [.. value, .. texts.ToArray()], header => Put(value, 4, (uint)(header + value.Length)))
        );

        byte[] Entry(string kind, string title, byte[] body, Action<int> place)
        {
            byte[] entry = X3fTestFile.Entry(kind, title, body, out int start);
            place(start);
            value.CopyTo(entry, start);
            return entry;
        }
    }

    // The planes of the samples, three for each place, with what the picture's kind has before them.
    public static byte[] Planes(int[][] planes, int[] widths, bool hasSizes = false)
    {
        var header = new MemoryStream();
        var data = new MemoryStream();
        byte[] lengths = new byte[12];
        for (int i = 0; i < 3; i++)
        {
            if (hasSizes)
                header.Write([(byte)widths[i], 0, (byte)(planes[i].Length / widths[i]), 0]);
            byte[] plane = Plane(planes[i], widths[i]);
            Put(lengths, i * 4, (uint)plane.Length);
            data.Write(plane);
            data.Write(new byte[-plane.Length & 15]);
        }

        header.Write([0, 2, 0, 2, 0, 2, 0, 0]);
        foreach (string code in s_codes)
            header.Write([(byte)code.Length, Pack(code)[0]]);
        header.Write(new byte[hasSizes ? 6 : 2]);
        header.Write(lengths);
        header.Write(data.ToArray());
        return header.ToArray();
    }

    // Bits, in groups for the eye, and zeros up to a whole byte.
    public static byte[] Pack(string bits)
    {
        bits = bits.Replace(" ", "", StringComparison.Ordinal);
        byte[] bytes = new byte[(bits.Length + 7) / 8];
        for (int i = 0; i < bits.Length; i++)
            bytes[i / 8] |= (byte)(bits[i] - '0' << (7 - i % 8));
        return bytes;
    }

    public byte[] Build()
    {
        byte[] settings = [.. _settings.SelectMany(setting => setting.Entry)];
        Scramble(settings);
        (string, uint[], byte[])[] sections =
        [
            .. _sections,
            ("SECc", [2, 0, 0, 0, Key], settings),
            ("SECp", [(uint)Properties.Length, 0, 0, 0], PropertyData()),
        ];
        var file = new MemoryStream();
        byte[] header = new byte[HeaderBytes];
        "FOVb"u8.CopyTo(header);
        Put(header, 4, Version);
        Put(header, 36, Rotation);
        Encoding.ASCII.GetBytes(Balance).CopyTo(header, 40);
        file.Write(header);
        byte[] directory = new byte[12 + 12 * sections.Length];
        "SECd"u8.CopyTo(directory);
        Put(directory, 8, (uint)sections.Length);
        for (int i = 0; i < sections.Length; i++)
        {
            (string name, uint[] fields, byte[] data) = sections[i];
            byte[] section = [.. Encoding.ASCII.GetBytes(name), .. new byte[4 + 4 * fields.Length], .. data];
            for (int field = 0; field < fields.Length; field++)
                Put(section, 8 + 4 * field, fields[field]);
            Put(directory, 12 + 12 * i, (uint)file.Length);
            Put(directory, 16 + 12 * i, (uint)section.Length);
            file.Write(section);
        }

        uint place = (uint)file.Length;
        file.Write(directory);
        byte[] end = new byte[4];
        Put(end, 0, place);
        file.Write(end);
        return file.ToArray();
    }

    public static void Put(byte[] bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);

    private delegate void Store<T>(Span<byte> bytes, T number);

    private static (string, byte[]) Matrix<T>(string name, uint type, int[] sizes, T[] numbers, int bytes, Store<T> store)
    {
        int start = 12 + 12 * sizes.Length;
        byte[] value = new byte[start + numbers.Length * bytes];
        Put(value, 0, type);
        Put(value, 4, (uint)sizes.Length);
        for (int i = 0; i < sizes.Length; i++)
        {
            Put(value, 12 + 12 * i, (uint)sizes[i]);
            Put(value, 20 + 12 * i, (uint)i);
        }

        for (int i = 0; i < numbers.Length; i++)
            store(value.AsSpan(start + i * bytes), numbers[i]);
        byte[] entry = Entry("CMbM", name, value, out int offset);
        Put(entry, offset + 8, (uint)(offset + start));
        return (name, entry);
    }

    private static byte[] Entry(string kind, string name, byte[] value, out int start)
    {
        byte[] title = [.. Encoding.ASCII.GetBytes(name), .. new byte[4 - name.Length % 4]];
        start = 20 + title.Length;
        byte[] entry = [.. Encoding.ASCII.GetBytes(kind), .. new byte[16], .. title, .. value, .. new byte[-value.Length & 3]];
        Put(entry, 8, (uint)entry.Length);
        Put(entry, 12, 20);
        Put(entry, 16, (uint)start);
        return entry;
    }

    private static byte[] Plane(int[] samples, int width)
    {
        var bits = new StringBuilder();
        for (int i = 0; i < samples.Length; i++)
        {
            (int y, int x) = Math.DivRem(i, width);
            int before =
                x > 1 ? samples[i - 2]
                : y > 1 ? samples[i - 2 * width]
                : 512;
            int difference = samples[i] - before;
            int size = 32 - int.LeadingZeroCount(Math.Abs(difference));
            bits.Append(s_codes[size]);
            if (size != 0)
                bits.Append(Convert.ToString(difference < 0 ? difference + (1 << size) - 1 : difference, 2).PadLeft(size, '0'));
        }

        return Pack(bits.ToString());
    }

    private byte[] PropertyData()
    {
        byte[] table = new byte[Properties.Length * 8];
        var texts = new StringBuilder();
        for (int i = 0; i < Properties.Length; i++)
        {
            Put(table, i * 8, (uint)texts.Length);
            texts.Append(Properties[i].Name).Append('\0');
            Put(table, i * 8 + 4, (uint)texts.Length);
            texts.Append(Properties[i].Value).Append('\0');
        }

        return [.. table, .. Encoding.Unicode.GetBytes(texts.ToString())];
    }

    private static void Scramble(byte[] settings)
    {
        uint key = Key;
        for (int i = 0; i < settings.Length; i++)
        {
            key = unchecked(key * 1597 + 51749) % 244944;
            uint part = (uint)((ulong)key * 301593171 >> 24);
            settings[i] ^= (byte)(unchecked(((key << 8) - part >> 1) + part) >> 17);
        }
    }
}
