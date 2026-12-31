using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Filters;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>A picture that others are made from.</summary>
/// <param name="Samples">Its samples.</param>
/// <param name="Picture">The same with its motion.</param>
/// <param name="Plane">Its brightness, in which vectors are sought.</param>
internal sealed record HevcKept(Picture<ushort> Samples, HevcPicture Picture, PaddedPlane Plane);

/// <summary>What a picture is, as whoever plans the pictures of a video says it.</summary>
internal sealed record HevcPicturePlan
{
    /// <summary>What stands before its blocks.</summary>
    internal required HevcSlicePlan Slice { get; init; }

    /// <summary>For both lists the pictures it is made from.</summary>
    internal HevcKept[][] References { get; init; } =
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
}

/// <summary>Encodes the pictures of a video of HEVC.</summary>
internal sealed class HevcPictureEncoder
{
    private readonly HevcStreamWriter _stream;
    private readonly HevcSearchDepth _depth;
    private readonly HevcPictureMaps _maps;
    private readonly HevcTree[] _trees;
    private readonly byte[][] _contexts;
    private readonly byte[] _offsets;
    private readonly HevcBitWriter[] _rows;
    private readonly PicturePool<ushort> _pool;
    private readonly Stack<HevcMotionField> _motions = new();
    private readonly Stack<PaddedPlane> _planes = new();
    private readonly int _threads;

    internal HevcPictureEncoder(HevcStreamWriter stream, HevcSearchDepth depth, int threads)
    {
        (_stream, _depth, _threads) = (stream, depth, threads);
        HevcSps sequence = stream.Sequence;
        _maps = new HevcPictureMaps(sequence);
        _trees = [.. Enumerable.Range(0, sequence.PicSizeInCtbs).Select(_ => new HevcTree())];
        _contexts = [.. Enumerable.Range(0, sequence.PicHeightInCtbs).Select(_ => new byte[HevcContexts.InterCount])];
        _offsets = new byte[sequence.PicSizeInCtbs];
        _rows = [.. Enumerable.Range(0, sequence.PicHeightInCtbs).Select(_ => new HevcBitWriter())];
        _pool = new PicturePool<ushort>(SizesOf(sequence.Width, sequence.Height));
    }

    /// <summary>Tells how large the planes of a picture are that is encoded: whole blocks.</summary>
    internal static (int Width, int Height)[] SizesOf(int width, int height)
    {
        (width, height) = (HevcStreamWriter.RoundUp(width), HevcStreamWriter.RoundUp(height));
        return [(width, height), (width / 2, height / 2), (width / 2, height / 2)];
    }

    /// <summary>Encodes a picture.</summary>
    /// <param name="source">What it is to look like; beyond the picture its last samples are repeated.</param>
    /// <param name="plan">What it is.</param>
    /// <param name="made">Its samples, and what else others need; to be dropped when none is made from it any more.</param>
    internal byte[] Encode(Picture<ushort> source, HevcPicturePlan plan, out HevcKept made)
    {
        HevcSps sequence = _stream.Sequence;
        HevcSliceHeader header = HevcStreamWriter.MakeHeader(plan.Slice);
        HevcSliceReferences? references = header.Inter is { } inter ? MakeReferences(plan, inter) : null;
        Picture<ushort> samples = _pool.Take();
        if (!_motions.TryPop(out HevcMotionField? motion))
        {
            int wide = sequence.Width >> 2;
            motion = new HevcMotionField(
                wide,
                wide * (sequence.Height >> 2),
                sequence.Log2CtbSize,
                sequence.PicWidthInCtbs,
                sequence.PicSizeInCtbs
            );
        }

        motion.Clear();
        motion.CtbOrders.AsSpan().Fill(references?.Orders);
        var picture = new HevcPicture(sequence, samples.Planes[0], samples.Planes[1], samples.Planes[2])
        {
            Motion = motion,
            Order = plan.Slice.Order,
        };
        _maps.Begin(_stream.Set, picture);
        _maps.Region++;
        _maps.CtbSlice.AsSpan().Clear();
        _maps.CtbRegion.AsSpan().Fill(_maps.Region);
        _maps.CtbHeader.AsSpan().Fill(header);
        _maps.QpY.AsSpan().Fill((sbyte)header.QpY);

        Search(source, plan, header, references);
        HevcDeblocking.Deblock(picture, _maps, _threads, CancellationToken.None);
        FindOffsets(source, header);
        Write(header);
        HevcSaoFilter.Apply(picture, _maps, _threads, CancellationToken.None);
        if (!_planes.TryPop(out PaddedPlane? plane))
            plane = new PaddedPlane(sequence.Width, sequence.Height);
        if (plan.Slice.IsReference)
            plane.CopyFrom(samples.Planes[0], sequence.Width);
        made = new HevcKept(samples, picture, plane);
        return _stream.Finish(plan.Slice, header, _rows);
    }

    /// <summary>Takes back a picture from which no other is made any more.</summary>
    internal void Drop(HevcKept kept)
    {
        kept.Samples.Release();
        _motions.Push(kept.Picture.Motion!);
        _planes.Push(kept.Plane);
    }

    private static HevcSliceReferences MakeReferences(HevcPicturePlan plan, HevcInterHeader inter)
    {
        HevcPicture[][] pictures = [.. plan.References.Select(list => list.Select(one => one.Picture).ToArray())];
        return new HevcSliceReferences
        {
            Pictures = pictures,
            Orders = new HevcReferenceOrders(
                [.. pictures.Select(list => list.Select(one => one.Order).ToArray())],
                [.. pictures.Select(list => new bool[list.Length])]
            ),
            Order = plan.Slice.Order,
            Collocated = inter.TemporalMvpEnabled ? pictures[inter.CollocatedFromL0 ? 0 : 1][inter.CollocatedRefIdx] : null,
            IsCollocatedFromList0 = inter.CollocatedFromL0,
            HasNoBackward = !pictures.Any(list => list.Any(one => one.Order > plan.Slice.Order)),
        };
    }

    // A block needs those to its left and above it. So one row follows the other.
    private void Search(Picture<ushort> source, HevcPicturePlan plan, HevcSliceHeader header, HevcSliceReferences? references)
    {
        var first = new byte[HevcContexts.InterCount];
        HevcContexts.Initialize(first, header.QpY, header.InitType);
        var shared = new HevcPictureSearch
        {
            Source = source,
            Maps = _maps,
            Header = header,
            Depth = _depth,
            References = references,
            Planes =
            [
                [.. plan.References[0].Select(one => one.Plane)],
                [.. plan.References[1].Select(one => one.Plane)],
            ],
            Guesses = plan.Guesses,
            Trees = _trees,
            Contexts = _contexts,
            VectorCosts = references is null
                ? null
                : new HevcVectorCosts(new HevcBlockSyntax(_maps, header.Inter!.ActiveReferences), first),
        };
        RowsInTurn.Run(
            _maps.Sps.PicHeightInCtbs,
            _maps.Sps.PicWidthInCtbs,
            1,
            _threads,
            () => new HevcBlockSearch(shared),
            (search, row, column) => search.Search(row, column)
        );
    }

    private void FindOffsets(Picture<ushort> source, HevcSliceHeader header)
    {
        var contexts = new byte[HevcContexts.InterCount];
        HevcContexts.Initialize(contexts, header.QpY, header.InitType);
        double price = HevcBlockSearch.PriceOf(header.QpY),
            weight = Math.Pow(2, (header.QpY - HevcDeblocking.ChromaQp(header.QpY)) / 3.0);
        RowsInTurn.Run(
            _maps.Sps.PicHeightInCtbs,
            _maps.Sps.PicWidthInCtbs,
            0,
            _threads,
            () => new HevcOffsetSearch(source, _maps, contexts, price, weight),
            (search, row, column) => _offsets[row * _maps.Sps.PicWidthInCtbs + column] = search.Search(row, column)
        );
    }

    private void Write(HevcSliceHeader header) =>
        RowsInTurn.Run(
            _maps.Sps.PicHeightInCtbs,
            _maps.Sps.PicWidthInCtbs,
            1,
            _threads,
            () => new Writer(this, header),
            (writer, row, column) => writer.Write(row, column)
        );

    /// <summary>Writes the blocks that were found, each row by itself.</summary>
    private sealed class Writer(HevcPictureEncoder encoder, HevcSliceHeader header)
    {
        private readonly HevcPictureMaps _maps = encoder._maps;
        private readonly HevcBlockSyntax _syntax = new(encoder._maps, header.Inter?.ActiveReferences ?? [0, 0]);
        private readonly byte[] _contexts = new byte[HevcContexts.InterCount];
        private HevcCabacWriter _sink;

        internal void Write(int row, int column)
        {
            int columns = _maps.Sps.PicWidthInCtbs,
                rows = _maps.Sps.PicHeightInCtbs,
                at = row * columns + column;
            if (column == 0)
            {
                if (row == 0 || columns == 1)
                    HevcContexts.Initialize(_contexts, header.QpY, header.InitType);
                else
                    encoder._contexts[row - 1].CopyTo(_contexts, 0);
                encoder._rows[row].Clear();
                _sink = new HevcCabacWriter(encoder._rows[row], _contexts);
            }

            WriteOffsets(row, column, encoder._offsets[at]);
            _syntax.Tree(ref _sink, encoder._trees[at], column << HevcBlockSyntax.Largest, row << HevcBlockSyntax.Largest);
            bool isLast = at == _maps.Sps.PicSizeInCtbs - 1;
            _sink.Terminate(isLast ? 1 : 0);
            if (column == 1 && row < rows - 1)
                _contexts.CopyTo(encoder._contexts[row], 0);
            if (column < columns - 1)
                return;
            if (!isLast)
                _sink.Terminate(1);
            _sink.Finish();
        }

        private void WriteOffsets(int row, int column, byte from)
        {
            if (column > 0)
                _sink.Bin(HevcContexts.SaoMergeFlag, from == HevcOffsetSearch.AsLeft ? 1 : 0);
            if (row > 0 && from != HevcOffsetSearch.AsLeft)
                _sink.Bin(HevcContexts.SaoMergeFlag, from == HevcOffsetSearch.AsAbove ? 1 : 0);
            if (from != HevcOffsetSearch.Own)
                return;
            int most = (1 << Math.Min(_maps.Sps.BitDepthLuma, 10) - 5) - 1;
            for (int plane = 0; plane < 3; plane++)
                HevcEncoderSyntax.SaoComponent(
                    ref _sink,
                    _maps.Sao[3 * (row * _maps.Sps.PicWidthInCtbs + column) + plane],
                    plane,
                    most
                );
        }
    }
}
