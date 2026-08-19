using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;
using Darkraise.Games.SpaceRanger.Res.Formats.Gi;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gai;

public static class GaiMutations
{
    public static GaiAnimation InsertFrame(GaiAnimation src, int index, byte[] giBytes)
    {
        if (index < 0 || index > src.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        var frames = src.Frames.ToList();
        frames.Insert(index, new GaiFrame(Seek: 0, Size: giBytes.Length, IsZl01Compressed: false) { NewBytes = giBytes });

        // Shift wait-table entries at or after the insertion point so delays keep tracking
        // their frames (mirrors RemoveFrame's renumbering).
        var waits = src.WaitTable.Select(w => w.Num >= index ? w with { Num = w.Num + 1 } : w).ToList();
        return src with { Header = src.Header with { FrameCount = frames.Count }, Frames = frames, WaitTable = waits };
    }

    public static GaiAnimation RemoveFrame(GaiAnimation src, int index)
    {
        if (index < 0 || index >= src.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        var frames = src.Frames.ToList();
        frames.RemoveAt(index);
        var waits = src.WaitTable.Where(w => w.Num != index).Select(w => w.Num > index ? w with { Num = w.Num - 1 } : w).ToList();
        return src with { Header = src.Header with { FrameCount = frames.Count }, Frames = frames, WaitTable = waits };
    }

    /// <summary>
    /// Removes several frames in one pass. Equivalent to folding <see cref="RemoveFrame"/> over the
    /// indices in descending order — the same surviving frames, the same renumbered wait table — but
    /// as one mutation, so a caller that writes the file back does so once instead of once per frame.
    /// The order the indices arrive in cannot matter: they are collected into a set first, which is
    /// what makes an ascending selection safe to pass straight through.
    /// </summary>
    public static GaiAnimation RemoveFrames(GaiAnimation src, IEnumerable<int> indices)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var doomed = new SortedSet<int>();
        foreach (int index in indices)
        {
            if (index < 0 || index >= src.Frames.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(indices), index, "Frame index is outside the animation.");
            }
            doomed.Add(index);
        }
        if (doomed.Count == 0)
        {
            return src;
        }

        var frames = new List<GaiFrame>(src.Frames.Count - doomed.Count);
        for (int i = 0; i < src.Frames.Count; i++)
        {
            if (!doomed.Contains(i))
            {
                frames.Add(src.Frames[i]);
            }
        }

        var waits = new List<GaiWaitEntry>(src.WaitTable.Count);
        foreach (GaiWaitEntry entry in src.WaitTable)
        {
            if (doomed.Contains(entry.Num))
            {
                continue;
            }
            int shift = 0;
            foreach (int gone in doomed)
            {
                if (gone >= entry.Num)
                {
                    break; // the set is sorted, so nothing further can precede this entry either
                }
                shift++;
            }
            waits.Add(shift == 0 ? entry : entry with { Num = entry.Num - shift });
        }

        return src with
        {
            Header = src.Header with { FrameCount = frames.Count },
            Frames = frames,
            WaitTable = waits,
        };
    }

    /// <summary>
    /// Moves several frames as one block, keeping their relative order. <paramref name="target"/> is an
    /// index into the list that REMAINS once the block is lifted out — the same meaning
    /// <see cref="MoveFrame"/>'s <c>to</c> already carries, since that one removes and then inserts at
    /// the raw index. Consequences worth knowing: a block dragged rightwards lands AFTER the frame at
    /// the drop position and one dragged leftwards lands BEFORE it, exactly as a single frame does.
    /// The wait table is remapped through the resulting permutation so delays keep tracking their frames.
    /// </summary>
    public static GaiAnimation MoveFrames(GaiAnimation src, IReadOnlyList<int> indices, int target)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var block = new SortedSet<int>();
        foreach (int index in indices)
        {
            if (index < 0 || index >= src.Frames.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(indices), index, "Frame index is outside the animation.");
            }
            block.Add(index);
        }
        if (block.Count == 0)
        {
            return src;
        }

        var remaining = new List<int>(src.Frames.Count - block.Count);
        for (int i = 0; i < src.Frames.Count; i++)
        {
            if (!block.Contains(i))
            {
                remaining.Add(i);
            }
        }

        int at = Math.Clamp(target, 0, remaining.Count);
        var order = new List<int>(src.Frames.Count);
        for (int i = 0; i < at; i++)
        {
            order.Add(remaining[i]);
        }
        order.AddRange(block);
        for (int i = at; i < remaining.Count; i++)
        {
            order.Add(remaining[i]);
        }

        var frames = new List<GaiFrame>(order.Count);
        var moved = new Dictionary<int, int>(order.Count);
        for (int n = 0; n < order.Count; n++)
        {
            frames.Add(src.Frames[order[n]]);
            moved[order[n]] = n;
        }

        var waits = src.WaitTable.Select(w => moved.TryGetValue(w.Num, out int to) ? w with { Num = to } : w).ToList();
        return src with { Frames = frames, WaitTable = waits };
    }

    public static GaiAnimation MoveFrame(GaiAnimation src, int from, int to)
    {
        if (from < 0 || from >= src.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(from));
        }
        if (to < 0 || to >= src.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(to));
        }
        if (from == to)
        {
            return src;
        }
        var frames = src.Frames.ToList();
        var entry = frames[from];
        frames.RemoveAt(from);
        frames.Insert(to, entry);

        // Remap wait-table frame indices through the same move permutation so delays keep
        // tracking their frames after a reorder.
        int Remap(int i)
        {
            if (i == from)
                return to;
            if (from < to)
                return (i > from && i <= to) ? i - 1 : i;
            return (i >= to && i < from) ? i + 1 : i;
        }
        var waits = src.WaitTable.Select(w => w with { Num = Remap(w.Num) }).ToList();
        return src with { Frames = frames, WaitTable = waits };
    }

    public static GaiAnimation ReplaceFrame(GaiAnimation src, int index, byte[] giBytes)
    {
        if (index < 0 || index >= src.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        var frames = src.Frames.ToList();
        frames[index] = new GaiFrame(Seek: 0, Size: giBytes.Length, IsZl01Compressed: false) { NewBytes = giBytes };
        return src with { Frames = frames };
    }

    public static GaiAnimation SetFrameDelay(GaiAnimation src, int frameIndex, int delayMs)
    {
        if (frameIndex < 0 || frameIndex >= src.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(frameIndex));
        }
        var waits = src.WaitTable.ToList();
        int i = waits.FindIndex(w => w.Num == frameIndex);
        if (delayMs <= 0)
        {
            if (i >= 0)
            {
                waits.RemoveAt(i);
            }
        }
        else if (i >= 0)
        {
            waits[i] = waits[i] with { Value = delayMs };
        }
        else
        {
            waits.Add(new GaiWaitEntry(Num: frameIndex, Value: delayMs));
        }
        return src with { WaitTable = waits };
    }

    /// <summary>
    /// Builds the GI bytes for a new GAI frame from a Bgra32 RawBitmap. Produces an uncompressed
    /// GiType.Uncompressed image with a single 32-bit BGRA layer (bottom-up row order, matching
    /// the existing GiBitmapConverter.ConvertBgra32 inverse).
    /// </summary>
    public static byte[] RawBitmapToGiFrameBytes(RawBitmap raw)
    {
        if (raw.Format != PixelFormat.Bgra32)
        {
            throw new NotSupportedException($"GAI new frames require Bgra32; got {raw.Format}.");
        }
        int width = raw.Width;
        int height = raw.Height;
        int strideBytes = width * 4;
        byte[] flipped = new byte[strideBytes * height];
        for (int y = 0; y < height; y++)
        {
            int srcRow = y * strideBytes;
            int dstRow = (height - 1 - y) * strideBytes;
            Buffer.BlockCopy(raw.Pixels, srcRow, flipped, dstRow, strideBytes);
        }

        var masks = BitMasks.Bgra32;

        var layer = new GiLayer(StartX: 0, StartY: 0, FinishX: width, FinishY: height, Data: flipped)
        {
            SeekOffset = 0,
            Reserved1 = 0,
            Reserved2 = 0,
        };

        var image = new GiImage(
            Version: 1,
            StartX: 0,
            StartY: 0,
            FinishX: width,
            FinishY: height,
            Masks: masks,
            Type: GiType.Uncompressed,
            Reserved1: 0,
            Reserved2: 0,
            Reserved3: 0,
            Reserved4: 0,
            Layers: new[] { layer }
        );

        return GiWriter.Write(image);
    }
}
