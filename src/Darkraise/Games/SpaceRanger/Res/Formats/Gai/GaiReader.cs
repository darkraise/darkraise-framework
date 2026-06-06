using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gai;

public static class GaiReader
{
    internal const uint Magic = 0x00696167u;
    internal const int HeaderSize = 48;
    internal const int FrameTableEntrySize = 8;
    internal const int WaitTableHeaderSize = 18;
    internal const int WaitTableEntrySize = 8;

    public static GaiAnimation Read(ReadOnlySpan<byte> data)
    {
        if (!TryRead(data, out GaiAnimation? animation))
        {
            throw new ResFormatException("gai", 0, "Input is not a GAI animation.");
        }
        return animation!;
    }

    public static bool TryRead(ReadOnlySpan<byte> data, out GaiAnimation? animation)
    {
        animation = null;
        if (data.Length < HeaderSize)
        {
            return false;
        }

        var reader = new SpanReader(data);
        if (reader.ReadUInt32LE() != Magic)
        {
            return false;
        }

        int version = (int)reader.ReadUInt32LE();
        int startX = reader.ReadInt32LE();
        int startY = reader.ReadInt32LE();
        int finishX = reader.ReadInt32LE();
        int finishY = reader.ReadInt32LE();
        int frameCount = (int)reader.ReadUInt32LE();
        int haveBg = (int)reader.ReadUInt32LE();
        int waitSeek = (int)reader.ReadUInt32LE();
        int waitSize = (int)reader.ReadUInt32LE();
        uint r1 = reader.ReadUInt32LE();
        uint r2 = reader.ReadUInt32LE();

        if ((uint)startX > 0xFFFFFFu)
        {
            startX = 0;
        }
        if ((uint)startY > 0xFFFFFFu)
        {
            startY = 0;
        }

        if (frameCount < 0 || frameCount > 0xFFFF)
        {
            return false;
        }
        if ((long)HeaderSize + (long)frameCount * FrameTableEntrySize > data.Length)
        {
            return false;
        }

        var frames = new List<GaiFrame>(frameCount);
        for (int n = 0; n < frameCount; n++)
        {
            int entryOffset = HeaderSize + n * FrameTableEntrySize;
            reader.Seek(entryOffset);
            int seek = (int)reader.ReadUInt32LE();
            int size = (int)reader.ReadUInt32LE();
            bool zl01 = false;
            if (seek > 0 && seek + 4 <= data.Length)
            {
                uint head = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(seek, 4));
                zl01 = head == Zl01Stream.Magic;
            }
            frames.Add(new GaiFrame(seek, size, zl01));
        }

        var waitEntries = new List<GaiWaitEntry>();
        if (frameCount > 1 && waitSeek > 0 && waitSize >= WaitTableHeaderSize)
        {
            int wt = waitSeek;
            if (wt + waitSize <= data.Length)
            {
                reader.Seek(wt);
                reader.Skip(4); // IsWaitGI
                reader.Skip(4); // Offset1
                reader.Skip(4); // Offset2
                reader.Skip(2); // Zero (uint16)
                int count = (int)reader.ReadUInt32LE();
                int maxEntries = (waitSize - WaitTableHeaderSize) / WaitTableEntrySize;
                if (count > maxEntries)
                {
                    count = maxEntries;
                }
                for (int n = 0; n < count; n++)
                {
                    int num = (int)reader.ReadUInt32LE();
                    int val = (int)reader.ReadUInt32LE();
                    waitEntries.Add(new GaiWaitEntry(num, val));
                }
            }
        }

        var header = new GaiHeader(version, startX, startY, finishX, finishY, frameCount, haveBg, waitSeek, waitSize, r1, r2);
        animation = new GaiAnimation(data.ToArray(), header, frames, waitEntries);
        return true;
    }
}
