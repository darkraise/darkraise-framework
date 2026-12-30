// Origin: https://dechifro.org/dcraw/dcraw.c (phase_one_correct)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>
/// What a Phase One file asks to be done to its samples: its black comes off first, then the sensor's calibration runs in the
/// order of the file.
/// </summary>
internal static class PhaseOneCorrections
{
    private const int MaxEntries = 1000;
    private const int EntryBytes = 12;
    private const int Quadrants = 4;

    /// <summary>Reads the corrections; what they need of the file is held in memory, at most MaxMetadataBytes.</summary>
    /// <param name="source">The file.</param>
    /// <param name="file">Its directory.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="MalformedFileException">The block is damaged.</exception>
    /// <exception cref="ImageLimitExceededException">It has too many entries.</exception>
    public static IReadOnlyList<RawCorrection> Read(
        IByteSource source,
        PhaseOneDirectory file,
        CancellationToken cancellationToken
    )
    {
        List<RawCorrection> corrections = [PhaseOneBlackCorrection.Read(file)];
        if (file.CorrectionsLength == 0)
            return corrections;

        PhaseOneBlock block = PhaseOneBlock.Read(source, file.CorrectionsOffset, file.CorrectionsLength);
        long directory = block.U32(8);
        uint count = block.U32(directory);
        if (count > MaxEntries)
            throw new ImageLimitExceededException($"The Phase One file has {count} corrections; the most is {MaxEntries}.");

        bool hasLinearity = false;
        bool hasMultipliers = false;
        long tables = 0;
        int badColumns = 0;
        long linearityTable = -1;
        long closest = long.MaxValue;
        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long entry = directory + 8 + i * EntryBytes;
            uint tag = block.U32(entry);
            uint length = block.U32(entry + 4);
            long at = block.U32(entry + 8);
            switch (tag)
            {
                case 0x400:
                    Count(length);
                    PhaseOneDefects defects = PhaseOneDefects.Read(block, at, length, file, cancellationToken);
                    badColumns += defects.Columns;
                    if (badColumns > file.Width)
                        throw new MalformedFileException($"The Phase One file lists {badColumns} bad columns of {file.Width}.");
                    corrections.Add(defects);
                    break;
                case 0x401 or 0x410 or 0x416 or 0x40b:
                    PhaseOneFlatField? field = PhaseOneFlatField.Read(block, at, tag == 0x401, tag == 0x40b, file);
                    if (field is null)
                        break;

                    Count(field.Bytes);
                    corrections.Add(field);
                    break;
                case 0x412:
                    long distance = Math.Abs(block.U16(at + 36) - (long)file.LinearityKey);
                    if (distance < closest)
                        (closest, linearityTable) = (distance, at);
                    break;
                case 0x419:
                    corrections.Add(RightHalf(block, at, file));
                    break;
                case 0x41a:
                    corrections.Add(Whole(block, at, file));
                    break;
                case 0x41e when !hasMultipliers:
                    corrections.Add(PhaseOneMultipliers.Read(block, at, file));
                    hasMultipliers = true;
                    break;
                case 0x41f when !hasLinearity:
                    corrections.AddRange(Linearities(block, at, file));
                    hasLinearity = true;
                    break;
                case 0x431 when !hasMultipliers:
                    corrections.AddRange(Combined(block, at, file));
                    hasLinearity = hasMultipliers = true;
                    break;
            }
        }

        if (linearityTable >= 0)
            corrections.Add(PhaseOneLinearity.Read(block, linearityTable));
        return corrections;

        // No two flat fields or lists of defects share bytes, so a small file cannot ask for the same work again and again.
        void Count(long bytes)
        {
            tables += bytes;
            if (tables > block.Length)
                throw new MalformedFileException("The Phase One file's corrections take more bytes than it has for them.");
        }
    }

    private static PhaseOneCurve RightHalf(PhaseOneBlock block, long at, PhaseOneDirectory file)
    {
        float[] poly = block.Floats(at + 4, 8);
        float slope = poly[3] + ((file.Temperature - poly[7]) * poly[6] + 1);
        return new PhaseOneCurve(
            Part(file.SplitColumn, 0, file.Width, file.Height),
            () => Curve(value => (poly[5] * value + slope) * value + poly[1])
        );
    }

    private static PhaseOneCurve Whole(PhaseOneBlock block, long at, PhaseOneDirectory file)
    {
        float[] poly = block.Floats(at, 4);
        return new PhaseOneCurve(
            Part(0, 0, file.Width, file.Height),
            () => Curve(value => ((poly[3] * value + poly[2]) * value + poly[1]) * value + poly[0] + value)
        );
    }

    private static ushort[] Curve(Func<int, float> of)
    {
        ushort[] curve = AllocationHook.Allocate<ushort>(ushort.MaxValue + 1);
        for (int value = 0; value < curve.Length; value++)
            curve[value] = PhaseOneSamples.Clip(of(value));
        return curve;
    }

    // Sixteen levels of each quarter of the sensor, brought to their mean.
    private static PhaseOneCurve[] Linearities(PhaseOneBlock block, long at, PhaseOneDirectory file)
    {
        const int Points = 16;
        int[] levels = ReadLevels(block, at, Quadrants * Points);
        int[] mean = new int[Points];
        for (int i = 0; i < Points; i++)
            mean[i] = levels[i] + levels[Points + i] + levels[2 * Points + i] + levels[3 * Points + i] + 2 >> 2;

        return Enumerable
            .Range(0, Quadrants)
            .Select(quadrant =>
            {
                ReadOnlySpan<int> own = levels.AsSpan(quadrant * Points, Points);
                if (own[^1] == 0)
                    throw new MalformedFileException("The Phase One file's linearity of a quarter of the sensor ends at 0.");

                int top = (int)((uint)mean[^1] * ushort.MaxValue / (uint)own[^1]);
                int[] from = [0, .. own, top, ushort.MaxValue];
                int[] to = [0, .. mean, top, ushort.MaxValue];
                return new PhaseOneCurve(QuadrantOf(quadrant, file), () => CubicSpline.Curve(from, to));
            })
            .ToArray();
    }

    // Seven levels, and what each quarter of the sensor makes of them in ten-thousandths.
    private static PhaseOneCurve[] Combined(PhaseOneBlock block, long at, PhaseOneDirectory file)
    {
        const int Points = 7;
        int[] levels = ReadLevels(block, at, (1 + Quadrants) * Points);
        int[] from = [0, .. levels.AsSpan(0, Points), ushort.MaxValue];
        return Enumerable
            .Range(0, Quadrants)
            .Select(quadrant =>
            {
                int[] to = new int[Points + 2];
                to[^1] = ushort.MaxValue;
                for (int i = 1; i <= Points; i++)
                    to[i] = (int)((uint)from[i] * (uint)levels[(1 + quadrant) * Points + i - 1] / 10_000);
                return new PhaseOneCurve(QuadrantOf(quadrant, file), () => CubicSpline.Curve(from, to));
            })
            .ToArray();
    }

    // Numbers of 32 bits, of which 16 count.
    private static int[] ReadLevels(PhaseOneBlock block, long at, int count)
    {
        int[] levels = new int[count];
        for (int i = 0; i < count; i++)
            levels[i] = (ushort)block.U32(at + i * sizeof(uint));
        return levels;
    }

    private static RawArea QuadrantOf(int quadrant, PhaseOneDirectory file)
    {
        (int left, int right) = quadrant % 2 == 0 ? (0, file.SplitColumn) : (file.SplitColumn, file.Width);
        (int top, int bottom) = quadrant < 2 ? (0, file.SplitRow) : (file.SplitRow, file.Height);
        return Part(left, top, right, bottom);
    }

    private static RawArea Part(int left, int top, int right, int bottom) =>
        new((uint)top, (uint)left, (uint)bottom, (uint)right, 0, 1, 1, 1);
}
