using System;
using System.Collections.Generic;
using System.Linq;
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
            headerAndBodySize += ScrVarIo.Measure(variable);
        }
        headerAndBodySize += ScrVarIo.MeasureWideString(script.GlobalCode);

        byte[] output = new byte[headerAndBodySize + newTail.Length];
        var writer = new SpanWriter(output);

        writer.WriteUInt32LE(script.Version);
        writer.WriteUInt32LE(0); // placeholder; backpatched below once the real offset is known

        writer.WriteInt32LE(script.GlobalVars.Count);
        foreach (ScrVar variable in script.GlobalVars)
        {
            ScrVarIo.Write(ref writer, variable);
        }

        ScrVarIo.WriteWideString(ref writer, script.GlobalCode);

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
            outputSize += ScrVarIo.MeasureWideString(code) - oldLength;
        }

        byte[] result = new byte[outputSize];
        int srcPos = 0,
            dstPos = 0;
        foreach (var (start, (oldLength, code)) in replacements)
        {
            int unchanged = start - srcPos;
            tail.AsSpan(srcPos, unchanged).CopyTo(result.AsSpan(dstPos, unchanged));
            srcPos += unchanged;
            dstPos += unchanged;

            var writer = new SpanWriter(result.AsSpan(dstPos));
            ScrVarIo.WriteWideString(ref writer, code);
            dstPos += writer.Position;

            srcPos += oldLength;
        }
        tail.AsSpan(srcPos).CopyTo(result.AsSpan(dstPos));

        return result;
    }
}
