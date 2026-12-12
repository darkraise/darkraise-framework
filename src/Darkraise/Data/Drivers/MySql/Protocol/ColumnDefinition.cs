using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Data.Drivers.MySql.Protocol;

// A ColumnDefinition41 packet: catalog, schema, table, original table, name and original name as length-encoded
// strings, then the fixed fields from the character set to the decimals. Only the name is kept of the strings, as
// bytes until it is asked for.
[Experimental("DRDATA001")]
internal sealed class ColumnDefinition
{
    private const int FixedFieldsLength = 0x0C;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly byte[] _name;
    private string? _decodedName;

    private ColumnDefinition(byte[] name, ushort characterSet, uint columnLength, byte type, ushort flags, byte decimals)
    {
        _name = name;
        CharacterSet = characterSet;
        ColumnLength = columnLength;
        Type = type;
        Flags = flags;
        Decimals = decimals;
    }

    public string Name
    {
        get
        {
            if (_decodedName is null)
            {
                try
                {
                    _decodedName = StrictUtf8.GetString(_name);
                }
                catch (ArgumentException)
                {
                    throw PacketReader.Malformed(PacketKind.ColumnDefinition, "its name is not UTF-8");
                }
            }

            return _decodedName;
        }
    }

    public ushort CharacterSet { get; }

    public uint ColumnLength { get; }

    // A ColumnTypes code.
    public byte Type { get; }

    public ushort Flags { get; }

    public byte Decimals { get; }

    public bool IsUnsigned => (Flags & ColumnFlags.Unsigned) != 0;

    public static ColumnDefinition Parse(ReadOnlySpan<byte> payload)
    {
        int position = 0;
        for (int i = 0; i < 4; i++)
        {
            PacketReader.ReadLengthEncodedBytes(payload, ref position, PacketKind.ColumnDefinition);
        }

        byte[] name = PacketReader.ReadLengthEncodedBytes(payload, ref position, PacketKind.ColumnDefinition).ToArray();
        PacketReader.ReadLengthEncodedBytes(payload, ref position, PacketKind.ColumnDefinition);
        if (PacketReader.ReadLengthEncodedInteger(payload, ref position, PacketKind.ColumnDefinition) != FixedFieldsLength)
        {
            throw PacketReader.Malformed(PacketKind.ColumnDefinition, "its fixed fields are not 12 bytes");
        }

        if (payload.Length - position < FixedFieldsLength)
        {
            throw PacketReader.Malformed(PacketKind.ColumnDefinition, "its fixed fields overrun the packet");
        }

        ReadOnlySpan<byte> fixedFields = payload.Slice(position, FixedFieldsLength);
        return new ColumnDefinition(
            name,
            BinaryPrimitives.ReadUInt16LittleEndian(fixedFields),
            BinaryPrimitives.ReadUInt32LittleEndian(fixedFields[2..]),
            fixedFields[6],
            BinaryPrimitives.ReadUInt16LittleEndian(fixedFields[7..]),
            fixedFields[9]
        );
    }
}
