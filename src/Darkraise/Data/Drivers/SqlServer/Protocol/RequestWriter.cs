using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// Writes the client's requests (MS-TDS 2.2.6): a SQL batch, and an RPC to sp_executesql. Both open with ALL_HEADERS
// carrying the transaction descriptor. The RPC's declaration is encoded from the parameter kinds straight into the
// packets, with no string and no cache (spec §3.4), so a warm execute allocates nothing for it.
[Experimental("DRDATA001")]
internal static class RequestWriter
{
    // The caller parameters sp_executesql takes: 2,100 RPC parameters less its statement and declaration.
    public const int MaxParameters = 2098;

    // The most characters an nvarchar(4000) holds; a longer text or value goes as nvarchar(max).
    public const int MaxInlineChars = 4000;

    public const int AllHeadersLength = 22;

    private const byte ExecuteSql = 10;
    private const byte BatchFlag = 0xFF;

    // The most bytes an nvarchar(4000) or a varbinary(8000) holds; longer bytes go as varbinary(max).
    public const ushort MaxInlineBytes = 2 * MaxInlineChars;
    private const ushort PlpLength = 0xFFFF;
    private const byte NullLength = 0;
    private const ushort NullInlineLength = 0xFFFF;

    private const byte TimeScale = 7;

    private static readonly string[] DecimalNames = CreateDecimalNames();
    private static readonly UInt128 NineDigits = 999_999_999;
    private static readonly UInt128 NineteenDigits = 9_999_999_999_999_999_999;

    public static void WriteSqlBatch(TdsPacketWriter writer, long transactionDescriptor, string sql, bool resetConnection = false)
    {
        writer.Begin(PacketType.SqlBatch, resetConnection);
        WriteAllHeaders(writer, transactionDescriptor);
        WriteChars(writer, sql);
    }

    // One sp_executesql call: the statement, the declaration of @p0, @p1, … and their values. The parameter limit is
    // checked before anything is written.
    public static void WriteRpc(
        TdsPacketWriter writer,
        long transactionDescriptor,
        Collation? collation,
        string sql,
        SqlServerParameterWriter parameters,
        bool resetConnection = false
    )
    {
        CheckParameters(parameters);
        writer.Begin(PacketType.Rpc, resetConnection);
        WriteAllHeaders(writer, transactionDescriptor);
        WriteCall(writer, collation, sql, parameters);
    }

    // One RPC message of several sp_executesql calls (MS-TDS 2.2.6.6): ALL_HEADERS once, the calls separated by the TDS
    // 7.2+ batch flag 0xFF (0x80 is the TDS 7.1 value and 0xFE means no-execute). Every call's parameter limit is checked
    // before anything is written.
    public static void WriteRpcBatch(
        TdsPacketWriter writer,
        long transactionDescriptor,
        Collation? collation,
        IReadOnlyList<(string Sql, SqlServerParameterWriter Parameters)> statements,
        bool resetConnection = false
    )
    {
        for (int i = 0; i < statements.Count; i++)
        {
            CheckParameters(statements[i].Parameters);
        }

        writer.Begin(PacketType.Rpc, resetConnection);
        WriteAllHeaders(writer, transactionDescriptor);
        for (int i = 0; i < statements.Count; i++)
        {
            if (i > 0)
            {
                writer.WriteByte(BatchFlag);
            }

            WriteCall(writer, collation, statements[i].Sql, statements[i].Parameters);
        }
    }

    public static void CheckParameters(SqlServerParameterWriter parameters)
    {
        if (parameters.Count > MaxParameters)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The command has {parameters.Count} parameters; SQL Server's sp_executesql takes at most 2,098."
                ),
                nameof(parameters)
            );
        }
    }

    private static void WriteCall(TdsPacketWriter writer, Collation? collation, string sql, SqlServerParameterWriter parameters)
    {
        ReadOnlySpan<ParameterSlot> slots = parameters.Slots;
        Span<byte> procedure = [0xFF, 0xFF, ExecuteSql, 0, 0, 0];
        writer.Write(procedure);

        WriteUnnamed(writer);
        WriteText(writer, collation, sql);

        WriteUnnamed(writer);
        int declaration = DeclarationLength(slots);
        bool plp = WriteTextHead(writer, collation, declaration);
        for (int i = 0; i < slots.Length; i++)
        {
            if (i > 0)
            {
                WriteChars(writer, ",");
            }

            WriteParameterName(writer, i, lengthPrefix: false);
            WriteChars(writer, " ");
            WriteChars(writer, TypeName(slots[i]));
        }

        if (plp)
        {
            WritePlpTerminator(writer);
        }

        for (int i = 0; i < slots.Length; i++)
        {
            WriteParameterName(writer, i, lengthPrefix: true);
            writer.WriteByte(0);
            WriteValue(writer, collation, slots[i]);
        }
    }

    // ALL_HEADERS (MS-TDS 2.2.5.3) with the transaction descriptor header alone and one outstanding request.
    public static void WriteAllHeaders(Span<byte> headers, long transactionDescriptor)
    {
        BinaryPrimitives.WriteInt32LittleEndian(headers, AllHeadersLength);
        BinaryPrimitives.WriteInt32LittleEndian(headers[4..], AllHeadersLength - 4);
        BinaryPrimitives.WriteUInt16LittleEndian(headers[8..], 2);
        BinaryPrimitives.WriteInt64LittleEndian(headers[10..], transactionDescriptor);
        BinaryPrimitives.WriteInt32LittleEndian(headers[18..], 1);
    }

    private static void WriteAllHeaders(TdsPacketWriter writer, long transactionDescriptor)
    {
        Span<byte> headers = stackalloc byte[AllHeadersLength];
        WriteAllHeaders(headers, transactionDescriptor);
        writer.Write(headers);
    }

    internal static string TypeName(in ParameterSlot slot) =>
        slot.Type switch
        {
            ParameterType.Bit => "bit",
            ParameterType.SmallInt => "smallint",
            ParameterType.Int => "int",
            ParameterType.BigInt => "bigint",
            ParameterType.Real => "real",
            ParameterType.Float => "float",
            ParameterType.Decimal => DecimalNames[DecimalNameIndex(DecimalPrecision(slot.Decimal), slot.Decimal.Scale)],
            ParameterType.NVarChar => "nvarchar(4000)",
            ParameterType.NVarCharMax => "nvarchar(max)",
            ParameterType.VarBinary => "varbinary(8000)",
            ParameterType.VarBinaryMax => "varbinary(max)",
            ParameterType.UniqueIdentifier => "uniqueidentifier",
            ParameterType.Date => "date",
            ParameterType.Time => "time(7)",
            ParameterType.DateTime2 => "datetime2(7)",
            _ => "datetimeoffset(7)",
        };

    private static string[] CreateDecimalNames()
    {
        var names = new string[3 * 29];
        foreach (byte precision in (ReadOnlySpan<byte>)[9, 19, 29])
        {
            for (int scale = 0; scale <= Math.Min((int)precision, 28); scale++)
            {
                names[DecimalNameIndex(precision, scale)] = string.Create(
                    CultureInfo.InvariantCulture,
                    $"decimal({precision},{scale})"
                );
            }
        }

        return names;
    }

    private static int DecimalNameIndex(byte precision, int scale) => precision / 10 * 29 + scale;

    // The fewest of 9, 19 and 29 digits that hold the value, the steps at which its storage grows: the server keeps fewer
    // decimals of a product or quotient the more digits its operands declare, and 29 is the most System.Decimal holds.
    // Never fewer than the scale, which a declaration may not exceed.
    private static byte DecimalPrecision(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var magnitude = new UInt128((uint)bits[2], ((ulong)(uint)bits[1] << 32) | (uint)bits[0]);
        return magnitude <= NineDigits && value.Scale <= 9 ? (byte)9
            : magnitude <= NineteenDigits && value.Scale <= 19 ? (byte)19
            : (byte)29;
    }

    private static int DeclarationLength(ReadOnlySpan<ParameterSlot> slots)
    {
        int length = Math.Max(slots.Length - 1, 0);
        for (int i = 0; i < slots.Length; i++)
        {
            length += 2 + Digits(i) + 1 + TypeName(slots[i]).Length;
        }

        return length;
    }

    private static int Digits(int value)
    {
        int digits = 1;
        while (value >= 10)
        {
            value /= 10;
            digits++;
        }

        return digits;
    }

    // An RPC parameter with an empty name (bound by position) and no status flags.
    private static void WriteUnnamed(TdsPacketWriter writer)
    {
        Span<byte> head = [0, 0];
        writer.Write(head);
    }

    // @p<index>, as a B_VARCHAR when lengthPrefix is set.
    private static void WriteParameterName(TdsPacketWriter writer, int index, bool lengthPrefix)
    {
        Span<char> name = stackalloc char[16];
        name[0] = '@';
        name[1] = 'p';
        index.TryFormat(name[2..], out int digits, default, CultureInfo.InvariantCulture);
        if (lengthPrefix)
        {
            writer.WriteByte((byte)(2 + digits));
        }

        WriteChars(writer, name[..(2 + digits)]);
    }

    private static void WriteText(TdsPacketWriter writer, Collation? collation, string text)
    {
        bool plp = WriteTextHead(writer, collation, text.Length);
        WriteChars(writer, text);
        if (plp)
        {
            WritePlpTerminator(writer);
        }
    }

    // TYPE_INFO of an nvarchar holding `characters` characters, then the value's length: nvarchar(4000) with a 2-byte
    // length, or nvarchar(max) with the PLP total and the one chunk's length. Returns whether the value is PLP.
    private static bool WriteTextHead(TdsPacketWriter writer, Collation? collation, int characters)
    {
        bool plp = characters > MaxInlineChars;
        WriteNVarCharType(writer, collation, plp);
        Span<byte> length = stackalloc byte[12];
        if (!plp)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(length, (ushort)(2 * characters));
            writer.Write(length[..2]);
            return false;
        }

        BinaryPrimitives.WriteUInt64LittleEndian(length, 2 * (ulong)characters);
        BinaryPrimitives.WriteUInt32LittleEndian(length[8..], 2 * (uint)characters);
        writer.Write(length);
        return true;
    }

    private static void WriteNVarCharType(TdsPacketWriter writer, Collation? collation, bool plp)
    {
        Span<byte> type = stackalloc byte[3 + Collation.Size];
        type[0] = ColumnMetadata.NVarChar;
        BinaryPrimitives.WriteUInt16LittleEndian(type[1..], plp ? PlpLength : MaxInlineBytes);
        if (collation is { } value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(type[3..], value.Info);
            type[7] = value.SortId;
        }
        else
        {
            type[3..].Clear();
        }

        writer.Write(type);
    }

    private static void WritePlpTerminator(TdsPacketWriter writer)
    {
        Span<byte> terminator = [0, 0, 0, 0];
        writer.Write(terminator);
    }

    // The parameter's TYPE_INFO, then its value (MS-TDS 2.2.6.6): fixed-length types as their nullable form with a
    // 1-byte length (0 for NULL), text and bytes with a 2-byte length (0xFFFF for NULL) or as PLP.
    private static void WriteValue(TdsPacketWriter writer, Collation? collation, in ParameterSlot slot)
    {
        Span<byte> buffer = stackalloc byte[24];
        switch (slot.Type)
        {
            case ParameterType.Bit:
                WriteFixed(writer, buffer, ColumnMetadata.BitN, 1, slot.IsNull, slot.Integer);
                return;
            case ParameterType.SmallInt:
                WriteFixed(writer, buffer, ColumnMetadata.IntN, 2, slot.IsNull, slot.Integer);
                return;
            case ParameterType.Int:
                WriteFixed(writer, buffer, ColumnMetadata.IntN, 4, slot.IsNull, slot.Integer);
                return;
            case ParameterType.BigInt:
                WriteFixed(writer, buffer, ColumnMetadata.IntN, 8, slot.IsNull, slot.Integer);
                return;
            case ParameterType.Real:
                WriteFixed(writer, buffer, ColumnMetadata.FltN, 4, slot.IsNull, BitConverter.SingleToInt32Bits((float)slot.Real));
                return;
            case ParameterType.Float:
                WriteFixed(writer, buffer, ColumnMetadata.FltN, 8, slot.IsNull, BitConverter.DoubleToInt64Bits(slot.Real));
                return;
            case ParameterType.Decimal:
                WriteDecimal(writer, buffer, slot);
                return;
            case ParameterType.UniqueIdentifier:
                buffer[0] = ColumnMetadata.Guid;
                buffer[1] = 16;
                buffer[2] = slot.IsNull ? NullLength : (byte)16;
                if (!slot.IsNull)
                {
                    slot.Guid.TryWriteBytes(buffer[3..]);
                }

                writer.Write(buffer[..(slot.IsNull ? 3 : 19)]);
                return;
            case ParameterType.Date:
                buffer[0] = ColumnMetadata.DateN;
                buffer[1] = slot.IsNull ? NullLength : (byte)3;
                WriteDate(buffer[2..], slot.Integer);
                writer.Write(buffer[..(slot.IsNull ? 2 : 5)]);
                return;
            case ParameterType.Time:
            case ParameterType.DateTime2:
            case ParameterType.DateTimeOffset:
                WriteTimeFamily(writer, buffer, slot);
                return;
            case ParameterType.VarBinary:
            case ParameterType.VarBinaryMax:
                WriteBinary(writer, buffer, slot);
                return;
            default:
                if (slot.IsNull)
                {
                    WriteNVarCharType(writer, collation, plp: false);
                    BinaryPrimitives.WriteUInt16LittleEndian(buffer, NullInlineLength);
                    writer.Write(buffer[..2]);
                    return;
                }

                WriteText(writer, collation, slot.Text!);
                return;
        }
    }

    // A nullable fixed-length type of `size` bytes: its type and size, then the length and the little-endian value.
    private static void WriteFixed(TdsPacketWriter writer, Span<byte> buffer, byte type, byte size, bool isNull, long value)
    {
        buffer[0] = type;
        buffer[1] = size;
        if (isNull)
        {
            buffer[2] = NullLength;
            writer.Write(buffer[..3]);
            return;
        }

        buffer[2] = size;
        BinaryPrimitives.WriteInt64LittleEndian(buffer[3..], value);
        writer.Write(buffer[..(3 + size)]);
    }

    private static void WriteDecimal(TdsPacketWriter writer, Span<byte> buffer, in ParameterSlot slot)
    {
        byte precision = DecimalPrecision(slot.Decimal);
        // A sign byte, then a magnitude of 4, 8 or 16 bytes.
        byte length = precision switch
        {
            9 => 5,
            19 => 9,
            _ => 17,
        };
        buffer[0] = ColumnMetadata.DecimalN;
        buffer[1] = length;
        buffer[2] = precision;
        buffer[3] = slot.Decimal.Scale;
        if (slot.IsNull)
        {
            buffer[4] = NullLength;
            writer.Write(buffer[..5]);
            return;
        }

        Span<int> bits = stackalloc int[4];
        decimal.GetBits(slot.Decimal, bits);
        buffer[4] = length;
        buffer[5] = slot.Decimal < 0 ? (byte)0 : (byte)1;
        BinaryPrimitives.WriteInt32LittleEndian(buffer[6..], bits[0]);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[10..], bits[1]);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[14..], bits[2]);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[18..], 0);
        writer.Write(buffer[..(5 + length)]);
    }

    // time(7), datetime2(7) and datetimeoffset(7): a 5-byte count of 100 ns since midnight, then a 3-byte day number,
    // then the offset in minutes; a datetimeoffset's time and date are UTC.
    private static void WriteTimeFamily(TdsPacketWriter writer, Span<byte> buffer, in ParameterSlot slot)
    {
        (byte type, byte length) = slot.Type switch
        {
            ParameterType.Time => (ColumnMetadata.TimeN, (byte)5),
            ParameterType.DateTime2 => (ColumnMetadata.DateTime2N, (byte)8),
            _ => (ColumnMetadata.DateTimeOffsetN, (byte)10),
        };
        buffer[0] = type;
        buffer[1] = TimeScale;
        if (slot.IsNull)
        {
            buffer[2] = NullLength;
            writer.Write(buffer[..3]);
            return;
        }

        buffer[2] = length;
        long ticks = slot.Integer;
        long time = ticks % TimeSpan.TicksPerDay;
        for (int i = 0; i < 5; i++)
        {
            buffer[3 + i] = (byte)(time >> (8 * i));
        }

        if (slot.Type != ParameterType.Time)
        {
            WriteDate(buffer[8..], ticks / TimeSpan.TicksPerDay);
        }

        if (slot.Type == ParameterType.DateTimeOffset)
        {
            BinaryPrimitives.WriteInt16LittleEndian(buffer[11..], slot.OffsetMinutes);
        }

        writer.Write(buffer[..(3 + length)]);
    }

    private static void WriteDate(Span<byte> destination, long dayNumber)
    {
        destination[0] = (byte)dayNumber;
        destination[1] = (byte)(dayNumber >> 8);
        destination[2] = (byte)(dayNumber >> 16);
    }

    // varbinary(8000) with a 2-byte length, or varbinary(max) as PLP: the total, one chunk and the terminator.
    private static void WriteBinary(TdsPacketWriter writer, Span<byte> buffer, in ParameterSlot slot)
    {
        bool plp = slot.Type == ParameterType.VarBinaryMax;
        buffer[0] = ColumnMetadata.BigVarBinary;
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[1..], plp ? PlpLength : MaxInlineBytes);
        if (slot.IsNull)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(buffer[3..], NullInlineLength);
            writer.Write(buffer[..5]);
            return;
        }

        byte[] bytes = slot.Bytes!;
        if (!plp)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(buffer[3..], (ushort)bytes.Length);
            writer.Write(buffer[..5]);
            writer.Write(bytes);
            return;
        }

        BinaryPrimitives.WriteUInt64LittleEndian(buffer[3..], (ulong)bytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer[11..], (uint)bytes.Length);
        writer.Write(buffer[..15]);
        writer.Write(bytes);
        WritePlpTerminator(writer);
    }

    // UTF-16LE, TDS's byte order: the characters' own bytes on a little-endian machine.
    private static void WriteChars(TdsPacketWriter writer, ReadOnlySpan<char> text)
    {
        if (BitConverter.IsLittleEndian)
        {
            writer.Write(MemoryMarshal.AsBytes(text));
            return;
        }

        Span<byte> chunk = stackalloc byte[512];
        while (!text.IsEmpty)
        {
            ReadOnlySpan<char> part = text[..Math.Min(text.Length, chunk.Length / 2)];
            int written = Encoding.Unicode.GetBytes(part, chunk);
            writer.Write(chunk[..written]);
            text = text[part.Length..];
        }
    }
}
