// Origin: https://github.com/Kalpanika/x3f (src/x3f_io.c)
// Version: commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3, ported to C#.
// Licence: BSD 3-clause, Copyright 2015 Roland Karlsson, Erik Karlsson and Mark Roden (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>
/// The three planes of the later Foveon cameras, each a stream of its own: the red at the sensor's bottom, the green in its
/// middle and the blue on top. A sample is stored as its difference from the one two columns before it.
/// </summary>
internal sealed class X3fPlanes
{
    private const int Planes = 3;
    private const int Top = 2;

    private readonly IByteSource _source;
    private readonly X3fCodes _codes;
    private readonly (int Seed, SizeI Size, long Offset, long Length)[] _planes;

    private X3fPlanes(IByteSource source, X3fCodes codes, (int, SizeI, long, long)[] planes, bool isQuattro)
    {
        _source = source;
        _codes = codes;
        _planes = planes;
        IsQuattro = isQuattro;
    }

    /// <summary>Whether the two lower planes have half the frame's columns and rows, so that a sample fills four places.</summary>
    public bool IsQuattro { get; }

    /// <summary>The bytes of the three streams.</summary>
    public long StoredBytes => _planes.Sum(plane => plane.Length);

    /// <summary>Reads the header before the planes and checks that they are long enough for the picture.</summary>
    /// <param name="source">The file.</param>
    /// <param name="section">The picture's section.</param>
    /// <param name="size">The picture's size.</param>
    /// <param name="hasSizes">Whether the planes state their own sizes, as the Quattros' do.</param>
    /// <exception cref="MalformedFileException">The header is damaged, or the planes do not fit the picture.</exception>
    public static X3fPlanes Read(IByteSource source, X3fSection section, SizeI size, bool hasSizes)
    {
        const int MostHeaderBytes = 96;
        const int SeedBytes = 8;
        const int Alignment = 16;
        Span<byte> header = stackalloc byte[MostHeaderBytes];
        header.Clear();
        int read = source.ReadAt(section.DataOffset, header[..(int)Math.Min(section.DataLength, header.Length)]);
        int at = 0;
        Span<SizeI> sizes = [size, size, size];
        if (hasSizes)
        {
            for (int i = 0; i < Planes; i++, at += 4)
                sizes[i] = new SizeI(U16(header[at..]), U16(header[(at + 2)..]));
        }

        bool isQuattro = hasSizes && sizes[0].Height == size.Height / 2;
        CheckSizes(sizes, size, isQuattro);
        ReadOnlySpan<byte> seeds = header.Slice(at, SeedBytes);
        at += SeedBytes;
        X3fCodes codes = X3fCodes.ReadPairs(header[at..^(2 + 4 + Planes * 4)], out int tableBytes);
        at += tableBytes + 2 + (hasSizes ? 4 : 0);
        ReadOnlySpan<byte> lengths = header.Slice(at, Planes * 4);
        at += lengths.Length;
        if (at > read)
            throw new MalformedFileException("The X3F file's raw picture ends inside its header.");

        var planes = new (int, SizeI, long, long)[Planes];
        long offset = section.DataOffset + at;
        long end = section.Offset + section.Length;
        for (int i = 0; i < Planes; i++)
        {
            long stated = X3fDirectory.U32(lengths[(i * 4)..]);
            long length = Math.Clamp(end - offset, 0, stated);
            long least = (long)sizes[i].Width * sizes[i].Height * codes.Shortest / 8;
            if (length == 0 || length + X3fBitReader.Overrun < least)
            {
                throw new MalformedFileException(
                    $"Plane {i} of the X3F file has {length} bytes for {sizes[i].Width}x{sizes[i].Height} samples."
                );
            }

            planes[i] = (U16(seeds[(i * 2)..]), sizes[i], offset, length);
            offset += (stated + Alignment - 1) / Alignment * Alignment;
        }

        return new X3fPlanes(source, codes, planes, isQuattro);
    }

    /// <summary>The memory <see cref="Decode(RawFrame, RawDecodeContext)"/> takes beside the frame.</summary>
    public long WorkingBytes()
    {
        long bytes = 0;
        foreach ((_, SizeI size, _, _) in _planes)
            bytes += X3fBitReader.WindowBytes(RunBits(size.Width)) + size.Width * sizeof(ushort);
        return bytes;
    }

    /// <summary>Fills every row of the frame, one plane a worker.</summary>
    /// <exception cref="MalformedFileException">A plane is damaged.</exception>
    public void Decode(RawFrame frame, RawDecodeContext context)
    {
        var readers = new X3fBitReader?[Planes];
        ushort[]?[] rows = new ushort[Planes][];
        try
        {
            for (int i = 0; i < Planes; i++)
            {
                (_, SizeI size, long offset, long length) = _planes[i];
                readers[i] = new X3fBitReader(_source, offset, length, RunBits(size.Width), context.CancellationToken);
                rows[i] = AllocationHook.Allocate<ushort>(size.Width);
            }

            var runner = new BandRunner(Planes, context.CancellationToken);
            int[] workers = new int[Math.Clamp(context.Workers, 1, Planes)];
            runner.Run(workers, (_, plane) => Decode(plane, readers[plane]!, rows[plane]!, frame, runner), (_, _) => { });
        }
        finally
        {
            foreach (X3fBitReader? reader in readers)
                reader?.Dispose();
        }
    }

    private static void CheckSizes(ReadOnlySpan<SizeI> sizes, SizeI size, bool isQuattro)
    {
        for (int i = 0; i < Planes; i++)
        {
            int step = isQuattro && i != Top ? 2 : 1;
            if (size.Width % step != 0 || sizes[i].Height * step != size.Height || sizes[i].Width < size.Width / step)
            {
                throw new MalformedFileException(
                    $"Plane {i} of the X3F file is {sizes[i].Width}x{sizes[i].Height}, which does not fit a picture of {size.Width}x{size.Height}."
                );
            }
        }
    }

    private bool Decode(int plane, X3fBitReader reader, ushort[] row, RawFrame frame, BandRunner runner)
    {
        (int seed, SizeI size, _, _) = _planes[plane];
        Span<int> starts = [seed, seed, seed, seed];
        for (int y = 0; y < size.Height; y++)
        {
            if (!runner.Continue())
                return false;
            DecodeRow(reader, starts.Slice((y & 1) * 2, 2), row);
            if (IsQuattro && plane != Top)
            {
                StoreTwice(row, frame.Row(2 * y), plane);
                StoreTwice(row, frame.Row(2 * y + 1), plane);
            }
            else
            {
                Store(row, frame.Row(y), plane);
            }
        }

        return true;
    }

    // The first two samples of a row are counted from those of the row two above it.
    private void DecodeRow(X3fBitReader reader, Span<int> starts, Span<ushort> row)
    {
        X3fCodes codes = _codes;
        X3fBits bits = reader.Run();
        (int even, int odd) = (starts[0], starts[1]);
        for (int x = 0; x + 1 < row.Length; x += 2)
        {
            even += bits.Difference(codes);
            odd += bits.Difference(codes);
            if (x == 0)
                (starts[0], starts[1]) = (even, odd);
            row[x] = (ushort)even;
            row[x + 1] = (ushort)odd;
        }

        if ((row.Length & 1) != 0)
        {
            even += bits.Difference(codes);
            if (row.Length == 1)
                starts[0] = even;
            row[^1] = (ushort)even;
        }

        reader.Leave(bits);
    }

    // The plane may have more columns than the frame.
    private static void Store(ReadOnlySpan<ushort> row, Span<ushort> samples, int channel)
    {
        for (int x = 0, at = channel; at < samples.Length; x++, at += Planes)
            samples[at] = row[x];
    }

    private static void StoreTwice(ReadOnlySpan<ushort> row, Span<ushort> samples, int channel)
    {
        for (int x = 0, at = channel; at < samples.Length; x++, at += 2 * Planes)
            samples[at] = samples[at + Planes] = row[x];
    }

    private long RunBits(int columns) => (long)columns * _codes.MostWithDifference;

    private static ushort U16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
}
