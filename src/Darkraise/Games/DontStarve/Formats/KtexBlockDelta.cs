namespace Darkraise.Games.DontStarve.Formats;

/// <summary>
/// The compressed-block bytes that differ between two same-shaped KTEX files, per mip level, kept in both directions
/// so an edit to a page can be undone and redone without holding a whole copy of the page.
/// </summary>
public sealed class KtexBlockDelta
{
    private const string Mismatch = "The file does not hold the bytes this delta expects.";

    // Chunk i of a level sits at Offsets[i] in the mip data and at the running sum of earlier chunk lengths in
    // Before and After; a chunk is Unit bytes long except a final one cut short by the end of the data.
    private sealed record Level(
        int Width,
        int Height,
        int Length,
        int PitchBefore,
        int PitchAfter,
        int Unit,
        int[] Offsets,
        byte[] Before,
        byte[] After
    );

    private readonly Level[] levels;

    private KtexBlockDelta(Level[] levels)
    {
        this.levels = levels;
        Bytes = levels.Sum(l => (long)l.Before.Length + l.After.Length);
    }

    public long Bytes { get; }

    public static KtexBlockDelta Diff(KtexFile before, KtexFile after)
    {
        if (before.Header != after.Header)
            throw new ArgumentException($"The headers differ: 0x{before.Header:X8} and 0x{after.Header:X8}.", nameof(after));
        if (before.Mips.Count != after.Mips.Count)
            throw new ArgumentException($"The mip counts differ: {before.Mips.Count} and {after.Mips.Count}.", nameof(after));
        int unit = Unit(before.Format);
        var levels = new Level[before.Mips.Count];
        for (int l = 0; l < levels.Length; l++)
        {
            KtexMip b = before.Mips[l],
                a = after.Mips[l];
            if (b.Width != a.Width || b.Height != a.Height)
                throw new ArgumentException($"Mip {l} is {b.Width} x {b.Height} and {a.Width} x {a.Height}.", nameof(after));
            if (b.Data.Length != a.Data.Length)
                throw new ArgumentException($"Mip {l} holds {b.Data.Length} and {a.Data.Length} bytes.", nameof(after));
            var offsets = new List<int>();
            using var beforeBytes = new MemoryStream();
            using var afterBytes = new MemoryStream();
            for (int o = 0; o < b.Data.Length; o += unit)
            {
                int n = Math.Min(unit, b.Data.Length - o);
                var x = b.Data.AsSpan(o, n);
                var y = a.Data.AsSpan(o, n);
                if (x.SequenceEqual(y))
                    continue;
                offsets.Add(o);
                beforeBytes.Write(x);
                afterBytes.Write(y);
            }
            levels[l] = new Level(
                b.Width,
                b.Height,
                b.Data.Length,
                b.Pitch,
                a.Pitch,
                unit,
                [.. offsets],
                beforeBytes.ToArray(),
                afterBytes.ToArray()
            );
        }
        return new KtexBlockDelta(levels);
    }

    /// <summary>
    /// As <see cref="Diff(KtexFile, KtexFile)"/>, with the same result, for a pair the rectangle overload of
    /// <see cref="KtexBlockPatch.Apply(KtexFile, byte[], IReadOnlyList{AtlasRect}, out int[])"/> made: every block
    /// outside the ones above <paramref name="changedBlocks"/> is a copy, so only those are compared.
    /// </summary>
    public static KtexBlockDelta Diff(KtexFile before, KtexFile after, IReadOnlyCollection<int> changedBlocks)
    {
        if (
            before.Format is not (KtexPixelFormat.Dxt1 or KtexPixelFormat.Dxt3 or KtexPixelFormat.Dxt5)
            || before.Mips[0].Width % 4 != 0
        )
            return Diff(before, after);
        if (before.Header != after.Header)
            throw new ArgumentException($"The headers differ: 0x{before.Header:X8} and 0x{after.Header:X8}.", nameof(after));
        if (before.Mips.Count != after.Mips.Count)
            throw new ArgumentException($"The mip counts differ: {before.Mips.Count} and {after.Mips.Count}.", nameof(after));
        int unit = Unit(before.Format),
            blocksPerRow = before.Mips[0].Width / 4;
        var levels = new Level[before.Mips.Count];
        for (int l = 0; l < levels.Length; l++)
        {
            KtexMip b = before.Mips[l],
                a = after.Mips[l];
            if (b.Width != a.Width || b.Height != a.Height)
                throw new ArgumentException($"Mip {l} is {b.Width} x {b.Height} and {a.Width} x {a.Height}.", nameof(after));
            if (b.Data.Length != a.Data.Length)
                throw new ArgumentException($"Mip {l} holds {b.Data.Length} and {a.Data.Length} bytes.", nameof(after));
            var offsets = new List<int>();
            using var beforeBytes = new MemoryStream();
            using var afterBytes = new MemoryStream();
            foreach (int block in KtexBlockPatch.BlocksAbove(changedBlocks, blocksPerRow, l, (b.Width + 3) / 4))
            {
                int o = block * unit;
                if (o >= b.Data.Length)
                    continue;
                int n = Math.Min(unit, b.Data.Length - o);
                var x = b.Data.AsSpan(o, n);
                var y = a.Data.AsSpan(o, n);
                if (x.SequenceEqual(y))
                    continue;
                offsets.Add(o);
                beforeBytes.Write(x);
                afterBytes.Write(y);
            }
            levels[l] = new Level(
                b.Width,
                b.Height,
                b.Data.Length,
                b.Pitch,
                a.Pitch,
                unit,
                [.. offsets],
                beforeBytes.ToArray(),
                afterBytes.ToArray()
            );
        }
        return new KtexBlockDelta(levels);
    }

    public KtexFile Apply(KtexFile file, bool reverse)
    {
        if (file.Mips.Count != levels.Length)
            throw new InvalidOperationException(Mismatch);
        var result = new KtexFile { Header = file.Header };
        for (int l = 0; l < levels.Length; l++)
        {
            var level = levels[l];
            var mip = file.Mips[l];
            int fromPitch = reverse ? level.PitchAfter : level.PitchBefore,
                toPitch = reverse ? level.PitchBefore : level.PitchAfter;
            byte[] from = reverse ? level.After : level.Before,
                to = reverse ? level.Before : level.After;
            if (
                mip.Width != level.Width
                || mip.Height != level.Height
                || mip.Data.Length != level.Length
                || mip.Pitch != fromPitch
            )
                throw new InvalidOperationException(Mismatch);
            byte[] data = (byte[])mip.Data.Clone();
            int at = 0;
            foreach (int offset in level.Offsets)
            {
                int n = Math.Min(level.Unit, level.Length - offset);
                if (!data.AsSpan(offset, n).SequenceEqual(from.AsSpan(at, n)))
                    throw new InvalidOperationException(Mismatch);
                Array.Copy(to, at, data, offset, n);
                at += n;
            }
            result.Mips.Add(new KtexMip(mip.Width, mip.Height, toPitch, data));
        }
        return result;
    }

    private static int Unit(KtexPixelFormat format) =>
        format switch
        {
            KtexPixelFormat.Dxt1 => 8,
            KtexPixelFormat.Dxt3 or KtexPixelFormat.Dxt5 => 16,
            KtexPixelFormat.Rgba => 4,
            KtexPixelFormat.Rgb => 3,
            _ => 1,
        };
}
