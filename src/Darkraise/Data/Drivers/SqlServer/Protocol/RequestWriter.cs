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
    private const ushort MaxInlineBytes = 2 * MaxInlineChars;
    private const ushort PlpLength = 0xFFFF;
    private const byte NullLength = 0;
    private const ushort NullInlineLength = 0xFFFF;
    private const string IntName = "int";
    private const string BigIntName = "bigint";
    private const string NVarCharName = "nvarchar(4000)";
    private const string NVarCharMaxName = "nvarchar(max)";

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
        ReadOnlySpan<ParameterSlot> slots = parameters.Slots;
        if (slots.Length > MaxParameters)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The command has {slots.Length} parameters; SQL Server's sp_executesql takes at most 2,098."
                ),
                nameof(parameters)
            );
        }

        writer.Begin(PacketType.Rpc, resetConnection);
        WriteAllHeaders(writer, transactionDescriptor);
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
            WriteChars(writer, TypeName(slots[i].Type));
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

    private static string TypeName(ParameterType type) =>
        type switch
        {
            ParameterType.Int => IntName,
            ParameterType.BigInt => BigIntName,
            ParameterType.NVarChar => NVarCharName,
            _ => NVarCharMaxName,
        };

    private static int DeclarationLength(ReadOnlySpan<ParameterSlot> slots)
    {
        int length = Math.Max(slots.Length - 1, 0);
        for (int i = 0; i < slots.Length; i++)
        {
            length += 2 + Digits(i) + 1 + TypeName(slots[i].Type).Length;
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

    private static void WriteValue(TdsPacketWriter writer, Collation? collation, in ParameterSlot slot)
    {
        switch (slot.Type)
        {
            case ParameterType.Int:
            case ParameterType.BigInt:
                byte size = slot.Type == ParameterType.Int ? (byte)4 : (byte)8;
                Span<byte> integer = stackalloc byte[11];
                integer[0] = ColumnMetadata.IntN;
                integer[1] = size;
                if (slot.IsNull)
                {
                    integer[2] = NullLength;
                    writer.Write(integer[..3]);
                    return;
                }

                integer[2] = size;
                BinaryPrimitives.WriteInt64LittleEndian(integer[3..], slot.Integer);
                writer.Write(integer[..(3 + size)]);
                return;
            default:
                if (slot.IsNull)
                {
                    WriteNVarCharType(writer, collation, plp: false);
                    Span<byte> nullLength = stackalloc byte[2];
                    BinaryPrimitives.WriteUInt16LittleEndian(nullLength, NullInlineLength);
                    writer.Write(nullLength);
                    return;
                }

                WriteText(writer, collation, slot.Text!);
                return;
        }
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
