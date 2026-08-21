using System;
using System.Buffers.Binary;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

/// <summary>
/// Primitive write helpers shared between <see cref="ScrWriter"/> (which rebuilds the header and
/// global-var section of an existing file) and <see cref="ScrTailBuilder"/> (which composes a tail
/// from scratch). The mirror image of <see cref="ScrCursor"/>: keeping the two producers on one
/// implementation is what stops a compiled tail and a rewritten header from disagreeing about a
/// layout that <see cref="ScrWriter"/>'s byte-identical corpus round-trip already pinned.
///
/// <see cref="Measure"/> and <see cref="Write"/> must stay in step — callers size a buffer from the
/// former and fill it with the latter, so a disagreement leaves zero padding inside the file.
/// </summary>
internal static class ScrVarIo
{
    internal static void Write(ref SpanWriter writer, ScrVar variable)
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

    internal static void WriteWideString(ref SpanWriter writer, string value)
    {
        writer.WriteBytes(Encoding.Unicode.GetBytes(value));
        writer.WriteUInt16LE(0);
    }

    internal static int MeasureWideString(string value) => Encoding.Unicode.GetByteCount(value) + 2;

    internal static int Measure(ScrVar variable)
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
