using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// A 5-byte TDS collation: the LCID in the low 20 bits of Info, then the comparison flags and the version, and the
// sort id (MS-TDS 2.2.5.1.2).
[Experimental("DRDATA001")]
internal readonly record struct Collation(uint Info, byte SortId)
{
    public const int Size = 5;

    public int Lcid => (int)(Info & 0xFFFFF);
}

// How a column's value is framed in a row.
[Experimental("DRDATA001")]
internal enum ValueFraming
{
    Fixed,
    ByteLength,
    UShortLength,
    Plp,
    Text,
    Variant,
}

// One column of a COLMETADATA token (or a RETURNVALUE's type): its TYPE_INFO and name, and how its value is framed.
[Experimental("DRDATA001")]
internal sealed record ColumnMetadata(
    byte Type,
    int Length,
    byte Precision,
    byte Scale,
    Collation? Collation,
    string Name,
    ushort Flags,
    uint UserType,
    ValueFraming Framing,
    int FixedSize
)
{
    // TDS 7.4 data types (MS-TDS 2.2.5.4).
    public const byte Null = 0x1F;
    public const byte Int1 = 0x30;
    public const byte Bit = 0x32;
    public const byte Int2 = 0x34;
    public const byte Int4 = 0x38;
    public const byte DateTim4 = 0x3A;
    public const byte Flt4 = 0x3B;
    public const byte Money = 0x3C;
    public const byte DateTime = 0x3D;
    public const byte Flt8 = 0x3E;
    public const byte Money4 = 0x7A;
    public const byte Int8 = 0x7F;
    public const byte Guid = 0x24;
    public const byte IntN = 0x26;
    public const byte Decimal = 0x37;
    public const byte Numeric = 0x3F;
    public const byte BitN = 0x68;
    public const byte DecimalN = 0x6A;
    public const byte NumericN = 0x6C;
    public const byte FltN = 0x6D;
    public const byte MoneyN = 0x6E;
    public const byte DateTimN = 0x6F;
    public const byte DateN = 0x28;
    public const byte TimeN = 0x29;
    public const byte DateTime2N = 0x2A;
    public const byte DateTimeOffsetN = 0x2B;
    public const byte Char = 0x2F;
    public const byte VarChar = 0x27;
    public const byte Binary = 0x2D;
    public const byte VarBinary = 0x25;
    public const byte BigVarBinary = 0xA5;
    public const byte BigVarChar = 0xA7;
    public const byte BigBinary = 0xAD;
    public const byte BigChar = 0xAF;
    public const byte NVarChar = 0xE7;
    public const byte NChar = 0xEF;
    public const byte Xml = 0xF1;
    public const byte Udt = 0xF0;
    public const byte Text = 0x23;
    public const byte Image = 0x22;
    public const byte NText = 0x63;
    public const byte Variant = 0x62;

    // The length a ushort-length type declares for (max), whose values are sent as PLP.
    public const int MaxLength = 0xFFFF;

    // The byte size of a fixed-length type, or -1 for a type with a length.
    public static int FixedSizeOf(byte type) =>
        type switch
        {
            Null => 0,
            Int1 or Bit => 1,
            Int2 => 2,
            Int4 or DateTim4 or Flt4 or Money4 => 4,
            Money or DateTime or Flt8 or Int8 => 8,
            _ => -1,
        };

    // Whether the type is a TDS 7.4 type with a length; false for a fixed-length or an unknown one.
    public static bool HasLength(byte type) =>
        type
            is Guid
                or IntN
                or Decimal
                or Numeric
                or BitN
                or DecimalN
                or NumericN
                or FltN
                or MoneyN
                or DateTimN
                or DateN
                or TimeN
                or DateTime2N
                or DateTimeOffsetN
                or Char
                or VarChar
                or Binary
                or VarBinary
                or BigVarBinary
                or BigVarChar
                or BigBinary
                or BigChar
                or NVarChar
                or NChar
                or Xml
                or Udt
                or Text
                or Image
                or NText
                or Variant;

    public static ValueFraming FramingOf(byte type, int length) =>
        type switch
        {
            _ when FixedSizeOf(type) >= 0 => ValueFraming.Fixed,
            BigVarBinary or BigVarChar or BigBinary or BigChar or NVarChar or NChar => length == MaxLength
                ? ValueFraming.Plp
                : ValueFraming.UShortLength,
            Xml or Udt => ValueFraming.Plp,
            Text or Image or NText => ValueFraming.Text,
            Variant => ValueFraming.Variant,
            _ => ValueFraming.ByteLength,
        };

    public static bool HasCollation(byte type) => type is BigVarChar or BigChar or NVarChar or NChar or Text or NText;
}
