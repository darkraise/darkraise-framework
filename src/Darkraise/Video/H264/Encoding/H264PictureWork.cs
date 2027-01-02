using Darkraise.Video.Encoders;

namespace Darkraise.Video.H264.Encoding;

/// <summary>Encodes one picture of a video of H.264 after the other.</summary>
internal sealed class H264PictureWork
{
    // The one that the finest quality asks for, and the coarsest that there is.
    private const int Finest = 4,
        Coarsest = 51;

    private readonly H264StreamWriter _stream;
    private readonly H264SearchDepth _depth;
    private readonly H264Level _level;
    private readonly H264Picture _picture;
    private readonly H264Macroblock[] _blocks;
    private readonly byte[][] _contexts;
    private readonly Writer _writer = new();
    private int _threads;

    internal H264PictureWork(H264StreamWriter stream, H264Level level, H264SearchDepth depth)
    {
        (_stream, _level, _depth) = (stream, level, depth);
        int count = stream.Columns * stream.Rows;
        _picture = new H264Picture(stream.Sequence);
        _blocks = [.. Enumerable.Range(0, count).Select(_ => new H264Macroblock())];
        _contexts = [.. Enumerable.Range(0, stream.Rows).Select(_ => new byte[H264Arithmetic.CountOfContexts])];
    }

    /// <summary>Encodes a picture as <see cref="H264PictureEncoder.Encode"/> does.</summary>
    internal byte[] Encode(Picture<ushort> source, H264PicturePlan plan, H264Kept made, int threads)
    {
        _threads = threads;
        int quantizer = Math.Clamp(plan.Quantizer, Finest, Coarsest);
        H264SlicePlan about = plan.Slice with { Quantizer = quantizer };
        H264Slice slice = _stream.Begin(about, out byte[] head);
        _picture.Begin(made.Frame, H264Frame.Both);
        _picture.Slices.Add(slice);
        _picture.Quantizers.AsSpan().Fill((sbyte)quantizer);
        H264Reference?[][] references =
        [
            [.. plan.References[0].Select(one => (H264Reference?)new H264Reference(one.Frame, H264Frame.Both))],
            [.. plan.References[1].Select(one => (H264Reference?)new H264Reference(one.Frame, H264Frame.Both))],
        ];
        Search(source, plan, slice, references);
        _writer.Write(slice, _picture, references, _blocks);
        new H264PictureSmoother(_picture, threads).Smooth();
        if (about.IsReference)
        {
            Picture<ushort> samples = made.Frame.Samples!;
            made.Halves.Make(samples.Planes[0], samples.Sizes[0].Width, threads);
        }

        return _stream.Finish(about, head, _writer.Data, _writer.Symbols);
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
