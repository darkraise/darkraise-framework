using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding;

// One call of a Kvazaar kernel. Size is the block's side; blocks are row by row without padding. Contexts are
// HevcContexts.Count states, 0xff where an intra slice of Kvazaar holds none. Scan is an index of HevcScan.
internal abstract record HevcKernelRecord(int Size);

internal sealed record HevcSatdRecord(int Size, ushort[] Source, ushort[] Prediction, int Cost) : HevcKernelRecord(Size);

// A whole TU. Component is 0 to 2. Plain rounding quantises a TU of 4 samples, RDOQ the others.
internal sealed record HevcTuRecord(
    int Size,
    int Component,
    int Scan,
    int TransformDepth,
    int Qp,
    double Lambda,
    byte[] Contexts,
    ushort[] Source,
    ushort[] Prediction,
    short[] Coefficients,
    short[] Levels,
    ushort[] Reconstruction
) : HevcKernelRecord(Size);

internal sealed record HevcRdoqRecord(
    int Size,
    bool IsLuma,
    int Scan,
    int TransformDepth,
    int Qp,
    double Lambda,
    byte[] Contexts,
    short[] Coefficients,
    short[] Levels
) : HevcKernelRecord(Size);

// What the levels cost and, when the count adapts, the contexts after it.
internal sealed record HevcLevelBitsRecord(
    int Size,
    bool IsLuma,
    int Scan,
    byte[] Contexts,
    short[] Levels,
    double Bits,
    bool IsAdapting,
    byte[] ContextsAfter
) : HevcKernelRecord(Size);

// The rough mode search of one luma unit. Left and Top hold 2 * Size + 1 reference samples, the corner first in both.
// Modes are in Kvazaar's final order, each with its cost.
internal sealed record HevcRoughModesRecord(
    int Size,
    int[] Candidates,
    double SqrtLambda,
    byte[] Contexts,
    ushort[] Source,
    ushort[] Left,
    ushort[] Top,
    (int Mode, double Cost)[] Modes
) : HevcKernelRecord(Size);

// One CTU of a coded picture, cut to the picture: Width x Height luma samples. The arrays by component hold one plane at
// 4:0:0 and three at 4:2:0. Cells has Width / 4 a row. Unfiltered is the search's result and Contexts the committed states
// before it; Deblocked is what the SAO search reads, its right and bottom edges not yet deblocked unless they are the
// picture's; Sao is the choice, merged parameters included; ContextsAfter are the committed states once the CTU is coded.
internal sealed record HevcCtuRecord(
    int X,
    int Y,
    int Width,
    int Height,
    ushort[][] Unfiltered,
    byte[] Contexts,
    HevcCell[] Cells,
    short[][] Levels,
    ushort[][] Deblocked,
    HevcSaoParameters[] Sao,
    bool MergeLeft,
    bool MergeUp,
    byte[] ContextsAfter
);

// Reads the traces of conformance/heic-encode, whose layout tools/conformance/heic_encode_generate.py describes.
internal static class HevcEncodeTrace
{
    private const int SizeNxN = 3;

    // The records of a references/*.kernels.gz file, in call order.
    internal static IReadOnlyList<HevcKernelRecord> Kernels(string file)
    {
        var records = new List<HevcKernelRecord>();
        var reader = new Reader(Unpack(file));
        while (!reader.IsAtEnd)
        {
            records.Add(Kernel(ref reader, (char)reader.Byte()));
        }

        return records;
    }

    // The CTUs of a references/*.ctus.gz file, in raster order; the few kernel records among them are left out.
    internal static IReadOnlyList<HevcCtuRecord> Ctus(string file)
    {
        var records = new List<HevcCtuRecord>();
        var reader = new Reader(Unpack(file));
        while (!reader.IsAtEnd)
            records.Add(Ctu(ref reader));
        return records;
    }

    private static HevcKernelRecord Kernel(ref Reader reader, char kind)
    {
        int size = reader.Byte();
        int samples = size * size;
        return kind switch
        {
            'S' => new HevcSatdRecord(size, reader.Samples(samples), reader.Samples(samples), reader.Int32()),
            'Q' => Tu(ref reader, size),
            'R' => Rdoq(ref reader, size),
            'C' => LevelBits(ref reader, size),
            'M' => RoughModes(ref reader, size),
            _ => throw new InvalidDataException($"The trace holds a record of kind '{kind}'."),
        };
    }

    private static HevcTuRecord Tu(ref Reader reader, int size)
    {
        int component = reader.Int32();
        int scan = reader.Int32();
        Expect(reader.Int32() == 0, "a transform skip unit");
        int transformDepth = reader.Int32();
        Expect(reader.Int32() == 1, "a unit without sign hiding");
        Expect(reader.Int32() == 1, "a run without RDOQ");
        int samples = size * size;
        return new HevcTuRecord(
            size,
            component,
            scan,
            transformDepth,
            reader.Int32(),
            reader.Double(),
            reader.Contexts(),
            reader.Samples(samples),
            reader.Samples(samples),
            reader.Levels(samples),
            reader.Levels(samples),
            reader.Samples(samples)
        );
    }

    private static HevcRdoqRecord Rdoq(ref Reader reader, int size)
    {
        bool isLuma = reader.Int32() == 0;
        int scan = reader.Int32();
        int transformDepth = reader.Int32();
        Expect(reader.Int32() == 1, "a unit without sign hiding");
        return new HevcRdoqRecord(
            size,
            isLuma,
            scan,
            transformDepth,
            reader.Int32(),
            reader.Double(),
            reader.Contexts(),
            reader.Levels(size * size),
            reader.Levels(size * size)
        );
    }

    private static HevcLevelBitsRecord LevelBits(ref Reader reader, int size)
    {
        bool isLuma = reader.Int32() == 0;
        int scan = reader.Int32();
        Expect(reader.Int32() == 1, "a unit without sign hiding");
        Expect(reader.Int32() == 0, "a unit that may skip its transform");
        return new HevcLevelBitsRecord(
            size,
            isLuma,
            scan,
            reader.Contexts(),
            reader.Levels(size * size),
            reader.Double(),
            reader.Int32() != 0,
            reader.Contexts()
        );
    }

    private static HevcRoughModesRecord RoughModes(ref Reader reader, int size)
    {
        int[] candidates = [reader.Int32(), reader.Int32(), reader.Int32()];
        Expect(reader.Int32() == 0, "a unit that may skip its transform");
        double sqrtLambda = reader.Double();
        byte[] contexts = reader.Contexts();
        ushort[] source = reader.Samples(size * size);
        ushort[] left = reader.Samples(2 * size + 1);
        ushort[] top = reader.Samples(2 * size + 1);
        var modes = new (int, double)[reader.Int32()];
        for (int i = 0; i < modes.Length; i++)
            modes[i] = (reader.Int32(), reader.Double());
        return new HevcRoughModesRecord(size, candidates, sqrtLambda, contexts, source, left, top, modes);
    }

    private static HevcCtuRecord Ctu(ref Reader reader)
    {
        (int x, int y, int width, int height, bool hasChroma) = Stage(ref reader, 0);
        ushort[][] unfiltered = Planes(ref reader, width, height, hasChroma);
        byte[] contexts = reader.Contexts();
        var cells = new HevcCell[width / 4 * (height / 4)];
        for (int i = 0; i < cells.Length; i++)
        {
            byte depth = reader.Byte();
            byte transformDepth = reader.Byte();
            bool isSplit = reader.Byte() == SizeNxN;
            Expect(reader.Byte() == 0, "a transform skip unit");
            byte mode = reader.Byte();
            reader.Byte();
            cells[i] = new HevcCell
            {
                Depth = depth,
                TransformDepth = transformDepth,
                IsSplit = isSplit,
                LumaMode = mode,
                Cbf = (ushort)(reader.Byte() | (reader.Byte() << 8)),
            };
        }

        short[][] levels = hasChroma ? [reader.Levels(4096), reader.Levels(1024), reader.Levels(1024)] : [reader.Levels(4096)];

        Expect(Stage(ref reader, 1) == (x, y, width, height, hasChroma), "the stages of two CTUs mixed");
        ushort[][] deblocked = Planes(ref reader, width, height, hasChroma);
        var sao = new HevcSaoParameters[3];
        (bool mergeLeft, bool mergeUp) = Sao(ref reader, sao.AsSpan(0, 1));
        if (hasChroma)
            Sao(ref reader, sao.AsSpan(1, 2));

        Expect(Stage(ref reader, 2) == (x, y, width, height, hasChroma), "the stages of two CTUs mixed");
        return new HevcCtuRecord(
            x,
            y,
            width,
            height,
            unfiltered,
            contexts,
            cells,
            levels,
            deblocked,
            sao,
            mergeLeft,
            mergeUp,
            reader.Contexts()
        );
    }

    private static (int X, int Y, int Width, int Height, bool HasChroma) Stage(ref Reader reader, int stage)
    {
        char kind;
        while ((kind = (char)reader.Byte()) != 'L')
            Kernel(ref reader, kind);
        Expect(reader.Byte() == stage, "a CTU without its stages in order");
        return (reader.Int32(), reader.Int32(), reader.Int32(), reader.Int32(), reader.Int32() != 0);
    }

    private static ushort[][] Planes(ref Reader reader, int width, int height, bool hasChroma)
    {
        ushort[] luma = reader.Samples(width * height);
        int chroma = width / 2 * (height / 2);
        return hasChroma ? [luma, reader.Samples(chroma), reader.Samples(chroma)] : [luma];
    }

    // One sao_info_t: Kvazaar keeps Cb and Cr in one, the offsets of a component after an unused entry.
    private static (bool MergeLeft, bool MergeUp) Sao(ref Reader reader, Span<HevcSaoParameters> parameters)
    {
        int type = reader.Int32();
        int edgeClass = reader.Int32();
        bool mergeLeft = reader.Int32() != 0;
        bool mergeUp = reader.Int32() != 0;
        int[] bands = [reader.Int32(), reader.Int32()];
        int[] offsets = new int[10];
        for (int i = 0; i < offsets.Length; i++)
            offsets[i] = reader.Int32();
        for (int c = 0; c < parameters.Length && type != HevcSaoParameters.Off; c++)
        {
            parameters[c] = new HevcSaoParameters
            {
                Type = type,
                BandPosition = type == HevcSaoParameters.Band ? bands[c] : 0,
                EdgeClass = type == HevcSaoParameters.Edge ? edgeClass : 0,
                Offset0 = offsets[5 * c + 1],
                Offset1 = offsets[5 * c + 2],
                Offset2 = offsets[5 * c + 3],
                Offset3 = offsets[5 * c + 4],
            };
        }

        return (mergeLeft, mergeUp);
    }

    private static void Expect(bool condition, string found)
    {
        if (!condition)
            throw new InvalidDataException($"The trace holds {found}.");
    }

    private static byte[] Unpack(string file)
    {
        using var gzip = new GZipStream(File.OpenRead(HeicEncodeCorpus.PathOf(file)), CompressionMode.Decompress);
        using var data = new MemoryStream();
        gzip.CopyTo(data);
        return data.ToArray();
    }

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _rest = data;

        internal readonly bool IsAtEnd => _rest.IsEmpty;

        internal byte Byte() => Take(1)[0];

        internal int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

        internal double Double() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

        // The trace writes the 15 chroma states of sig_coeff_flag right after the 27 luma ones; HevcContexts keeps a
        // transform skip state between them.
        internal byte[] Contexts()
        {
            byte[] states = Take(HevcContexts.Count).ToArray();
            Span<byte> afterLuma = states.AsSpan(HevcContexts.SigFlag + 27, 16);
            afterLuma[..15].CopyTo(afterLuma[1..]);
            afterLuma[0] = 0xff;
            return states;
        }

        internal ushort[] Samples(int count) => MemoryMarshal.Cast<byte, ushort>(Take(2 * count)).ToArray();

        internal short[] Levels(int count) => MemoryMarshal.Cast<byte, short>(Take(2 * count)).ToArray();

        private ReadOnlySpan<byte> Take(int count)
        {
            ReadOnlySpan<byte> taken = _rest[..count];
            _rest = _rest[count..];
            return taken;
        }
    }
}
