using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

public static class ScrWriter
{
    public static byte[] Write(ScrScript script)
    {
        ArgumentNullException.ThrowIfNull(script);

        byte[] newTail = ApplyPendingCode(script.Tail, script.PendingCode);

        int headerAndBodySize = 4 + 4 + 4; // version + offset + globalVarCount
        foreach (ScrVar variable in script.GlobalVars)
        {
            headerAndBodySize += MeasureVar(variable);
        }
        headerAndBodySize += MeasureWideString(script.GlobalCode);

        byte[] output = new byte[headerAndBodySize + newTail.Length];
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

        writer.WriteBytes(newTail);

        // Commit the spliced tail into the live model: CodeSpans is scanned fresh from Tail on every
        // access, so this is what keeps it valid against the bytes just written without a separate
        // rescan-and-cache step. Tail's setter clears pending code itself, so nothing here can leave a
        // stale pending edit sitting against a tail it no longer describes.
        script.Tail = newTail;

        return output;
    }

    /// <summary>Splices every pending code replacement into <paramref name="tail"/> in ascending
    /// offset order, in one forward pass. A length change shifts every later replacement's
    /// destination position but never its recorded source Start, since those are unaffected by edits
    /// made elsewhere in the same pass.</summary>
    private static byte[] ApplyPendingCode(byte[] tail, IReadOnlyDictionary<int, (int Length, string Code)> pending)
    {
        if (pending.Count == 0)
        {
            return tail;
        }

        var replacements = pending.OrderBy(entry => entry.Key).ToArray();

        int outputSize = tail.Length;
        foreach (var (_, (oldLength, code)) in replacements)
        {
            outputSize += MeasureWideString(code) - oldLength;
        }

        byte[] result = new byte[outputSize];
        int srcPos = 0, dstPos = 0;
        foreach (var (start, (oldLength, code)) in replacements)
        {
            int unchanged = start - srcPos;
            tail.AsSpan(srcPos, unchanged).CopyTo(result.AsSpan(dstPos, unchanged));
            srcPos += unchanged;
            dstPos += unchanged;

            var writer = new SpanWriter(result.AsSpan(dstPos));
            WriteWideString(ref writer, code);
            dstPos += writer.Position;

            srcPos += oldLength;
        }
        tail.AsSpan(srcPos).CopyTo(result.AsSpan(dstPos));

        return result;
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
