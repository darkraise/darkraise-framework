using System;
using System.Buffers.Binary;
using System.Globalization;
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
                    // No modelled element means the trivial (empty widestr, Unknown) placeholder, which
                    // is what most of the corpus writes and what this always emitted.
                    if (i < variable.ArrayElements.Count)
                    {
                        WriteArrayElement(ref writer, variable.ArrayElements[i]);
                    }
                    else
                    {
                        writer.WriteUInt16LE(0);
                        writer.WriteByte(0);
                    }
                }
                break;
        }
    }

    /// <summary>One array element: name, type tag, typed payload — the same shape a variable has. A
    /// nested array is written as an empty one: <see cref="ScrArrayElement"/> keeps only its count, so
    /// its elements cannot be reproduced and the deriver refuses the document rather than this
    /// inventing them.</summary>
    private static void WriteArrayElement(ref SpanWriter writer, ScrArrayElement element)
    {
        WriteWideString(ref writer, element.Name);
        writer.WriteByte((byte)element.Type);

        switch (element.Type)
        {
            case ScrVarType.Integer:
            case ScrVarType.Dword:
                writer.WriteInt32LE(int.Parse(element.Value, CultureInfo.InvariantCulture));
                break;
            case ScrVarType.Float:
                byte[] bytes = new byte[8];
                BinaryPrimitives.WriteDoubleLittleEndian(bytes, double.Parse(element.Value, CultureInfo.InvariantCulture));
                writer.WriteBytes(bytes);
                break;
            case ScrVarType.String:
                WriteWideString(ref writer, element.Value);
                break;
            case ScrVarType.Array:
                writer.WriteInt32LE(0);
                break;
        }
    }

    private static int MeasureArrayElement(ScrArrayElement element) =>
        MeasureWideString(element.Name)
        + 1
        + element.Type switch
        {
            ScrVarType.Integer or ScrVarType.Dword => 4,
            ScrVarType.Float => 8,
            ScrVarType.String => MeasureWideString(element.Value),
            ScrVarType.Array => 4,
            _ => 0,
        };

    internal static void WriteWideString(ref SpanWriter writer, string value)
    {
        writer.WriteBytes(Encoding.Unicode.GetBytes(value));
        writer.WriteUInt16LE(0);
    }

    internal static int MeasureWideString(string value) => Encoding.Unicode.GetByteCount(value) + 2;

    /// <summary>Test seams. <see cref="Write"/> takes a ref SpanWriter, so a suite cannot call it
    /// directly; these keep <see cref="Measure"/> and <see cref="Write"/> testable as the pair they
    /// must remain, since a disagreement leaves zero padding inside the file.</summary>
    internal static int MeasureForTest(ScrVar variable) => Measure(variable);

    internal static byte[] WriteForTest(ScrVar variable)
    {
        byte[] buffer = new byte[Measure(variable)];
        var writer = new SpanWriter(buffer);
        Write(ref writer, variable);
        return buffer;
    }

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
                size += 4; // element count
                for (int i = 0; i < variable.ArrayCount; i++)
                {
                    // An unmodelled element is the trivial placeholder: empty widestr terminator plus
                    // its type byte.
                    size += i < variable.ArrayElements.Count ? MeasureArrayElement(variable.ArrayElements[i]) : 3;
                }
                break;
        }
        return size;
    }
}
