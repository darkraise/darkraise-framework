using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Imaging.Tests.Codecs.Heif;

// A synthetic HEIF file: ftyp, a meta box (hdlr, pitm, iinf, iloc, iref, iprp) and an mdat holding every item's data.
// Each association adds its own ipco entry.
internal sealed class HeifTestFile(string majorBrand = "avif")
{
    private readonly List<(uint Id, string Type, byte[] Data, HeifTestProperty[] Properties, string? ContentType)> _items = [];
    private readonly List<(string Type, uint From, uint[] To)> _references = [];

    public uint Primary { get; set; } = 1;

    public HeifTestFile Item(uint id, string type, byte[] data, params HeifTestProperty[] properties)
    {
        _items.Add((id, type, data, properties, null));
        return this;
    }

    public HeifTestFile Mime(uint id, string contentType, byte[] data)
    {
        _items.Add((id, "mime", data, [], contentType));
        return this;
    }

    public HeifTestFile Reference(string type, uint from, params uint[] to)
    {
        _references.Add((type, from, to));
        return this;
    }

    public byte[] Build()
    {
        byte[] probe = Meta(0);
        long mdatPayload = Box("ftyp", Ftyp()).Length + probe.Length + 8;
        return [.. Box("ftyp", Ftyp()), .. Meta(mdatPayload), .. Box("mdat", [.. _items.SelectMany(i => i.Data)])];
    }

    public static HeifTestProperty Ispe(int width, int height) => new(FullBox("ispe", 0, 0, U32((uint)width), U32((uint)height)));

    public static HeifTestProperty Av1C() => new(Box("av1C", [0x81, 0, 0x0C, 0]));

    public static HeifTestProperty Configuration(string type, params byte[] payload) => new(Box(type, payload));

    public static HeifTestProperty Nclx(int primaries, int transfer, int matrix, bool fullRange) =>
        new(
            Box(
                "colr",
                Ascii("nclx"),
                U16((ushort)primaries),
                U16((ushort)transfer),
                U16((ushort)matrix),
                [(byte)(fullRange ? 0x80 : 0)]
            )
        );

    public static HeifTestProperty Icc(byte[] profile) => new(Box("colr", Ascii("prof"), profile));

    public static HeifTestProperty Irot(int quarterTurns) => new(Box("irot", [(byte)quarterTurns]), Essential: true);

    public static HeifTestProperty Imir(int axis) => new(Box("imir", [(byte)axis]), Essential: true);

    public static HeifTestProperty Clap(
        uint widthN,
        uint widthD,
        uint heightN,
        uint heightD,
        int horizN,
        uint horizD,
        int vertN,
        uint vertD
    ) =>
        new(
            Box(
                "clap",
                U32(widthN),
                U32(widthD),
                U32(heightN),
                U32(heightD),
                U32(unchecked((uint)horizN)),
                U32(horizD),
                U32(unchecked((uint)vertN)),
                U32(vertD)
            ),
            Essential: true
        );

    public static HeifTestProperty AuxC(string urn, params byte[] subtype) =>
        new(FullBox("auxC", 0, 0, Ascii(urn), [0], subtype));

    public static HeifTestProperty Other(string type, bool essential, params byte[] payload) =>
        new(Box(type, payload), essential);

    public static byte[] Grid(int rows, int columns, int width, int height) =>
        [0, 0, (byte)(rows - 1), (byte)(columns - 1), .. U16((ushort)width), .. U16((ushort)height)];

    private byte[] Ftyp() => [.. Ascii(majorBrand), .. U32(0), .. Ascii("mif1"), .. Ascii("miaf"), .. Ascii(majorBrand)];

    private byte[] Meta(long dataStart)
    {
        byte[] hdlr = FullBox("hdlr", 0, 0, U32(0), Ascii("pict"), U32(0), U32(0), U32(0), [0]);
        byte[] pitm = FullBox("pitm", 0, 0, U16((ushort)Primary));
        byte[][] infes =
        [
            .. _items.Select(i =>
                FullBox(
                    "infe",
                    2,
                    0,
                    U16((ushort)i.Id),
                    U16(0),
                    Ascii(i.Type),
                    [0],
                    i.ContentType is null ? [] : [.. Ascii(i.ContentType), 0]
                )
            ),
        ];
        byte[] iinf = FullBox("iinf", 0, 0, [.. U16((ushort)_items.Count), .. infes.SelectMany(b => b)]);
        var iloc = new List<byte> { 0x44, 0x00 };
        iloc.AddRange(U16((ushort)_items.Count));
        long offset = dataStart;
        foreach ((uint id, _, byte[] data, _, _) in _items)
        {
            iloc.AddRange([.. U16((ushort)id), .. U16(0), .. U16(0), .. U16(1), .. U32((uint)offset), .. U32((uint)data.Length)]);
            offset += data.Length;
        }

        byte[] iref = FullBox(
            "iref",
            0,
            0,
            [
                .. _references.SelectMany(r =>
                    Box(r.Type, U16((ushort)r.From), U16((ushort)r.To.Length), [.. r.To.SelectMany(t => U16((ushort)t))])
                ),
            ]
        );
        var ipco = new List<byte[]>();
        var ipma = new List<byte>();
        ipma.AddRange(U32((uint)_items.Count));
        foreach ((uint id, _, _, HeifTestProperty[] properties, _) in _items)
        {
            ipma.AddRange([.. U16((ushort)id), (byte)properties.Length]);
            foreach (HeifTestProperty property in properties)
            {
                ipco.Add(property.Box);
                ipma.AddRange(U16((ushort)(ipco.Count | (property.Essential ? 0x8000 : 0))));
            }
        }

        byte[] iprp = Box("iprp", Box("ipco", [.. ipco.SelectMany(b => b)]), FullBox("ipma", 0, 1, [.. ipma]));
        return FullBox("meta", 0, 0, hdlr, pitm, iinf, FullBox("iloc", 1, 0, [.. iloc]), iref, iprp);
    }

    internal static byte[] Box(string type, params byte[][] parts)
    {
        byte[] payload = [.. parts.SelectMany(p => p)];
        return [.. U32((uint)(8 + payload.Length)), .. Ascii(type), .. payload];
    }

    internal static byte[] FullBox(string type, int version, uint flags, params byte[][] parts) =>
        Box(
            type,
            [
                [(byte)version, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags],
                .. parts,
            ]
        );

    internal static byte[] U16(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        return bytes;
    }

    internal static byte[] U32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    internal static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
}

internal readonly record struct HeifTestProperty(byte[] Box, bool Essential = false);
