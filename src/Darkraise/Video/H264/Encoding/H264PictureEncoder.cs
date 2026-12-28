using Darkraise.Imaging.Codecs;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.H264.Encoding;

/// <summary>A picture that others are made from.</summary>
internal sealed record H264Kept(H264Frame Frame, H264Halves Halves, int Number, int Order);

/// <summary>What a picture is, as whoever plans the pictures of a video says it.</summary>
internal sealed record H264PicturePlan
{
    /// <summary>What stands before its macroblocks; the quantizer is found from the rest.</summary>
    internal required H264SlicePlan Slice { get; init; }

    /// <summary>For both lists the pictures it is made from.</summary>
    internal H264Kept[][] References { get; init; } =
    [
        [],
        [],
    ];

    /// <summary>For both lists the vectors into each that were found before.</summary>
    internal Vector[]?[][] Guesses { get; init; } =
    [
        [],
        [],
    ];

    /// <summary>Its quantizer.</summary>
    internal required int Quantizer { get; init; }
}

/// <summary>Encodes the pictures of a video of H.264.</summary>
internal sealed class H264PictureEncoder
{
    // The one that the finest quality asks for, and the coarsest that there is.
    private const int Finest = 4,
        Coarsest = 51;

    private readonly H264StreamWriter _stream;
    private readonly H264SearchDepth _depth;
    private readonly H264Level _level;
    private readonly H264Picture _picture;
    private readonly H264PictureSmoother _smoother;
    private readonly H264Macroblock[] _blocks;
    private readonly byte[][] _contexts;
    private readonly PicturePool<ushort> _pool;
    private readonly Writer _writer = new();
    private readonly Stack<H264Motion> _motions = new();
    private readonly Stack<H264Halves> _halves = new();
    private readonly int _threads;
    private int _count;

    internal H264PictureEncoder(H264StreamWriter stream, H264Level level, H264SearchDepth depth, int threads)
    {
        (_stream, _level, _depth, _threads) = (stream, level, depth, threads);
        int count = stream.Columns * stream.Rows;
        _picture = new H264Picture(stream.Sequence);
        _smoother = new H264PictureSmoother(_picture, threads);
        _blocks = [.. Enumerable.Range(0, count).Select(_ => new H264Macroblock())];
        _contexts = [.. Enumerable.Range(0, stream.Rows).Select(_ => new byte[H264Arithmetic.CountOfContexts])];
        _pool = new PicturePool<ushort>(SizesOf(16 * stream.Columns, 16 * stream.Rows));
    }

    /// <summary>The samples that a decoder makes of the last picture.</summary>
    internal Picture<ushort> Made { get; private set; } = null!;

    /// <summary>Tells how large the planes of a picture are that is encoded: whole macroblocks.</summary>
    internal static (int Width, int Height)[] SizesOf(int width, int height)
    {
        (width, height) = (width + 15 & ~15, height + 15 & ~15);
        return [(width, height), (width / 2, height / 2), (width / 2, height / 2)];
    }

    /// <summary>Encodes a picture.</summary>
    /// <param name="source">What it is to look like; beyond the picture its last samples are repeated.</param>
    /// <param name="plan">What it is.</param>
    /// <param name="kept">What others are made from; null when none is.</param>
    internal byte[] Encode(Picture<ushort> source, H264PicturePlan plan, out H264Kept? kept)
    {
        int quantizer = Math.Clamp(plan.Quantizer, Finest, Coarsest);
        H264SlicePlan about = plan.Slice with { Quantizer = quantizer };
        H264Slice slice = _stream.Begin(about, out byte[] head);
        var frame = new H264Frame(
            _count++,
            _pool.Take(),
            _motions.TryPop(out H264Motion? motion) ? motion : new H264Motion(_blocks.Length)
        )
        {
            Coded = H264Frame.Both,
            ShortTerm = H264Frame.Both,
            Number = about.Number,
        };
        frame.SetOrders(H264Frame.Both, about.Order, about.Order);
        _picture.Begin(frame, H264Frame.Both);
        _picture.Slices.Add(slice);
        _picture.Quantizers.AsSpan().Fill((sbyte)quantizer);
        H264Reference?[][] references =
        [
            [.. plan.References[0].Select(one => (H264Reference?)new H264Reference(one.Frame, H264Frame.Both))],
            [.. plan.References[1].Select(one => (H264Reference?)new H264Reference(one.Frame, H264Frame.Both))],
        ];
        Search(source, plan, slice, references);
        _writer.Write(slice, _picture, references, _blocks);
        _smoother.Smooth();
        Made = frame.Samples!;
        byte[] data = _stream.Finish(about, head, _writer.Data, _writer.Symbols);
        if (!about.IsReference)
        {
            Release(frame);
            kept = null;
            return data;
        }

        if (!_halves.TryPop(out H264Halves? halves))
            halves = new H264Halves(16 * _stream.Columns, 16 * _stream.Rows);
        halves.Make(Made.Planes[0], Made.Sizes[0].Width, _threads);
        kept = new H264Kept(frame, halves, about.Number, about.Order);
        return data;
    }

    /// <summary>Takes back a picture from which no other is made any more.</summary>
    internal void Drop(H264Kept kept)
    {
        Release(kept.Frame);
        _halves.Push(kept.Halves);
    }

    private void Release(H264Frame frame)
    {
        frame.Samples!.Release();
        _motions.Push(frame.Motion);
    }

    // A macroblock needs those to its left and above it. So one row follows the other.
    private void Search(Picture<ushort> source, H264PicturePlan plan, H264Slice slice, H264Reference?[][] references)
    {
        H264Arithmetic.Begin(_contexts[0], slice.Contexts, slice.Quantizer);
        var shared = new H264PictureSearch
        {
            Source = source,
            Picture = _picture,
            Slice = slice,
            Depth = _depth,
            References = references,
            Halves =
            [
                [.. plan.References[0].Select(one => one.Halves)],
                [.. plan.References[1].Select(one => one.Halves)],
            ],
            Guesses = plan.Guesses,
            Found = _blocks,
            Contexts = _contexts,
            VectorCosts = slice.Kind == H264SliceKind.I ? null : new H264VectorCosts(_contexts[0]),
            // The last quarters of a pixel are not to lead further.
            Down = Math.Min(_level.Down - 1, VectorSearch.Furthest),
        };
        RowsInTurn.Run(
            _stream.Rows,
            _stream.Columns,
            1,
            _threads,
            () => new H264BlockSearch(shared),
            (search, row, column) => search.Search(row, column)
        );
    }

    /// <summary>Writes the macroblocks that were found.</summary>
    private sealed class Writer : H264BlockCoder
    {
        private readonly H264ArithmeticWriter _arithmetic = new();

        internal ReadOnlySpan<byte> Data => _arithmetic.Data;

        internal long Symbols => _arithmetic.Symbols;

        internal void Write(H264Slice slice, H264Picture picture, H264Reference?[][] references, H264Macroblock[] blocks)
        {
            _arithmetic.Begin(slice.Contexts, slice.Quantizer);
            Begin(slice, picture, 0, references);
            var symbols = new H264WrittenSymbols(_arithmetic);
            for (int i = 0; i < blocks.Length; i++)
            {
                Enter(i);
                Locate();
                CodeBlock(ref symbols, blocks[i]);
                _arithmetic.WriteEnd(i == blocks.Length - 1);
            }
        }
    }
}
