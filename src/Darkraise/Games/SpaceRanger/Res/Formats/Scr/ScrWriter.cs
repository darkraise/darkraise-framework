using System;
using System.Buffers.Binary;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

public static class ScrWriter
{
    public static byte[] Write(ScrScript script)
    {
        ArgumentNullException.ThrowIfNull(script);

        int headerAndBodySize = 4 + 4 + 4; // version + offset + globalVarCount
        foreach (ScrVar variable in script.GlobalVars)
        {
            headerAndBodySize += MeasureVar(variable);
        }
        headerAndBodySize += MeasureWideString(script.GlobalCode);

        byte[] output = new byte[headerAndBodySize + script.Tail.Length];
        var writer = new SpanWriter(output);

        writer.WriteUInt32LE(script.Version);
        writer.WriteUInt32LE(0); // placeholder; backpatched below once the real offset is known

        writer.WriteInt32LE(script.GlobalVars.Count);
        foreach (ScrVar variable in script.GlobalVars)
        {
            WriteVar(ref writer, variable);
        }

        WriteWideString(ref writer, script.GlobalCode);

        // Editing GlobalCode changes its length, so the offset can only be known after writing it.
        // Backpatch byte 4 now, then resume where the global section left off to append Tail.
        int offset = writer.Position;
        writer.Seek(4);
        writer.WriteUInt32LE((uint)offset);
        writer.Seek(offset);

        writer.WriteBytes(script.Tail);

        return output;
    }

    private static void WriteVar(ref SpanWriter writer, ScrVar variable)
    {
        WriteWideString(ref writer, variable.Name);
        writer.WriteByte((byte)variable.Type);

        switch (variable.Type)
        {
            case ScrVarType.Integer:
                writer.WriteInt32LE((int)variable.Value!);
                break;
            case ScrVarType.Dword:
                writer.WriteUInt32LE((uint)variable.Value!);
                break;
            case ScrVarType.Float:
                byte[] floatBytes = new byte[8];
                BinaryPrimitives.WriteDoubleLittleEndian(floatBytes, (double)variable.Value!);
                writer.WriteBytes(floatBytes);
                break;
            case ScrVarType.String:
                WriteWideString(ref writer, (string)variable.Value!);
                break;
            case ScrVarType.Array:
                writer.WriteInt32LE(variable.ArrayCount);
                for (int i = 0; i < variable.ArrayCount; i++)
                {
                    // Every array element in the real corpus is (empty widestr, 0); ScrReader now
                    // rejects anything else, so ScrVar can never model a non-trivial element to write.
                    writer.WriteUInt16LE(0);
                    writer.WriteByte(0);
                }
                break;
        }
    }

    private static void WriteWideString(ref SpanWriter writer, string value)
    {
        writer.WriteBytes(Encoding.Unicode.GetBytes(value));
        writer.WriteUInt16LE(0);
    }

    private static int MeasureWideString(string value) => Encoding.Unicode.GetByteCount(value) + 2;

    private static int MeasureVar(ScrVar variable)
    {
        int size = MeasureWideString(variable.Name) + 1; // name + type byte
        switch (variable.Type)
        {
            case ScrVarType.Integer:
                size += 4;
                break;
            case ScrVarType.Dword:
                size += 4;
                break;
            case ScrVarType.Float:
                size += 8;
                break;
            case ScrVarType.String:
                size += MeasureWideString((string)variable.Value!);
                break;
            case ScrVarType.Array:
                size += 4 + variable.ArrayCount * 3; // count + count * (empty widestr terminator + type byte)
                break;
        }
        return size;
    }
}
