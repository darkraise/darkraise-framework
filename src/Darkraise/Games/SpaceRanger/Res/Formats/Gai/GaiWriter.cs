using System;
using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gai;

public static class GaiWriter
{
    public static byte[] Write(GaiAnimation animation)
    {
        IReadOnlyList<GaiFrame> frames = animation.Frames;
        IReadOnlyList<GaiWaitEntry> waits = animation.WaitTable;

        // Decide whether any frame carries synthesized bytes.
        bool anyNew = false;
        for (int i = 0; i < frames.Count; i++)
        {
            if (frames[i].NewBytes is not null)
            {
                anyNew = true;
                break;
            }
        }

        if (!anyNew && animation.RawBytes.Length > 0)
        {
            // No mutations — use original RawBytes as the base and rebuild only the header
            // and frame table in place so that byte-identical round-trip is preserved even
            // when the original had non-standard padding or seek offsets.
            return WritePreserving(animation);
        }

        return WriteSynthesized(animation);
    }

    // Rebuilds header + frame table on top of a copy of RawBytes. Frame data and the
    // wait table are copied verbatim from the original, which guarantees byte-identical
    // output for unmodified animations even when the file has unusual layout.
    private static byte[] WritePreserving(GaiAnimation animation)
    {
        IReadOnlyList<GaiFrame> frames = animation.Frames;
        IReadOnlyList<GaiWaitEntry> waits = animation.WaitTable;

        byte[] output = new byte[animation.RawBytes.Length];
        Buffer.BlockCopy(animation.RawBytes, 0, output, 0, output.Length);

        var writer = new SpanWriter(output);

        // Rewrite header.
        writer.WriteUInt32LE(GaiReader.Magic);
        writer.WriteInt32LE(animation.Header.Version);
        writer.WriteInt32LE(animation.Header.StartX);
        writer.WriteInt32LE(animation.Header.StartY);
        writer.WriteInt32LE(animation.Header.FinishX);
        writer.WriteInt32LE(animation.Header.FinishY);
        writer.WriteUInt32LE((uint)frames.Count);
        writer.WriteUInt32LE((uint)animation.Header.HaveBg);
        writer.WriteInt32LE(animation.Header.WaitSeek);
        writer.WriteInt32LE(animation.Header.WaitSize);
        writer.WriteUInt32LE(animation.Header.Reserved1);
        writer.WriteUInt32LE(animation.Header.Reserved2);

        // Rewrite frame table using original seek/size values from GaiFrame.
        for (int i = 0; i < frames.Count; i++)
        {
            writer.WriteUInt32LE((uint)frames[i].Seek);
            writer.WriteUInt32LE((uint)frames[i].Size);
        }

        // The wait table fixed fields (IsWaitGI, Offset1, Offset2, Zero) are already present
        // in output (copied verbatim from RawBytes). Skip the 14-byte prefix and rewrite
        // only Count and the entries so byte-identical round-trip is preserved.
        if (
            animation.Header.WaitSeek > 0
            && animation.Header.WaitSize >= GaiReader.WaitTableHeaderSize
            && animation.Header.WaitSeek + animation.Header.WaitSize <= output.Length
        )
        {
            // 4+4+4+2 = 14 bytes of fixed prefix; Count is at offset 14.
            writer.Seek(animation.Header.WaitSeek + 14);
            writer.WriteUInt32LE((uint)waits.Count);
            foreach (GaiWaitEntry entry in waits)
            {
                writer.WriteUInt32LE((uint)entry.Num);
                writer.WriteUInt32LE((uint)entry.Value);
            }
        }

        return output;
    }

    // Builds the output fully from scratch. Used when at least one frame has NewBytes.
    private static byte[] WriteSynthesized(GaiAnimation animation)
    {
        IReadOnlyList<GaiFrame> frames = animation.Frames;
        IReadOnlyList<GaiWaitEntry> waits = animation.WaitTable;

        var framePayloads = new byte[frames.Count][];
        for (int i = 0; i < frames.Count; i++)
        {
            GaiFrame f = frames[i];
            framePayloads[i] = f.NewBytes is not null ? f.NewBytes : animation.RawBytes.AsSpan(f.Seek, f.Size).ToArray();
        }

        int frameTableStart = GaiReader.HeaderSize;
        int frameDataStart = frameTableStart + frames.Count * GaiReader.FrameTableEntrySize;

        int[] frameSeeks = new int[frames.Count];
        int cursor = frameDataStart;
        for (int i = 0; i < frames.Count; i++)
        {
            frameSeeks[i] = cursor;
            cursor += framePayloads[i].Length;
        }

        int waitSeek;
        int waitSize;
        if (frames.Count > 1 && waits.Count > 0)
        {
            waitSeek = cursor;
            waitSize = GaiReader.WaitTableHeaderSize + waits.Count * GaiReader.WaitTableEntrySize;
        }
        else
        {
            waitSeek = 0;
            waitSize = 0;
        }

        int totalSize = cursor;
        if (waitSeek > 0)
        {
            totalSize = waitSeek + waitSize;
        }

        byte[] output = new byte[totalSize];
        var writer = new SpanWriter(output);

        writer.WriteUInt32LE(GaiReader.Magic);
        writer.WriteInt32LE(animation.Header.Version);
        writer.WriteInt32LE(animation.Header.StartX);
        writer.WriteInt32LE(animation.Header.StartY);
        writer.WriteInt32LE(animation.Header.FinishX);
        writer.WriteInt32LE(animation.Header.FinishY);
        writer.WriteUInt32LE((uint)frames.Count);
        writer.WriteUInt32LE((uint)animation.Header.HaveBg);
        writer.WriteInt32LE(waitSeek);
        writer.WriteInt32LE(waitSize);
        writer.WriteUInt32LE(animation.Header.Reserved1);
        writer.WriteUInt32LE(animation.Header.Reserved2);

        for (int i = 0; i < frames.Count; i++)
        {
            writer.WriteUInt32LE((uint)frameSeeks[i]);
            writer.WriteUInt32LE((uint)framePayloads[i].Length);
        }

        for (int i = 0; i < frames.Count; i++)
        {
            writer.Seek(frameSeeks[i]);
            writer.WriteBytes(framePayloads[i]);
        }

        if (waitSeek > 0)
        {
            writer.Seek(waitSeek);
            writer.WriteUInt32LE(0);
            writer.WriteUInt32LE(0);
            writer.WriteUInt32LE(0);
            writer.WriteUInt16LE(0);
            writer.WriteUInt32LE((uint)waits.Count);
            foreach (GaiWaitEntry entry in waits)
            {
                writer.WriteUInt32LE((uint)entry.Num);
                writer.WriteUInt32LE((uint)entry.Value);
            }
        }

        return output;
    }
}
