using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Filters;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>Finds the blocks of a picture. An instance serves one thread.</summary>
/// <remarks>
/// A block is tried whole in several ways, and then cut into four, each of which is tried in the same way. What is tried stands in the
/// picture; the best of each size is kept beside it until it is known whether it is taken.
/// </remarks>
internal sealed partial class HevcBlockSearch
{
    private const int Largest = HevcBlockSyntax.Largest,
        Smallest = HevcBlockSyntax.Smallest,
        LargestTransform = HevcBlockSyntax.LargestTransform,
        SmallestTransform = HevcBlockSyntax.SmallestTransform;

    private readonly HevcPictureSearch _shared;
    private readonly HevcPictureMaps _maps;
    private readonly HevcPicture _picture;
    private readonly HevcBlockSyntax _syntax;
    private readonly HevcIntraBlocks _intra;
    private readonly HevcCtuSearchModes _modes;
    private readonly HevcSearchDepth _depth;
    private readonly byte[] _contexts = new byte[HevcContexts.InterCount];
    private readonly byte[][] _before = new byte[4][];
    private readonly Found[] _best = new Found[4];
    private readonly Found[] _tried = new Found[4];
    private readonly int[] _strides;
    private readonly int _quantizer;
    private readonly int _bits;

    // What a bit is worth, as squares of differences between samples of 8 bits.
    private readonly double _price;

    // How much more a square of colours counts, whose quantizer is finer.
    private readonly double _colorWeight;

    internal HevcBlockSearch(HevcPictureSearch shared)
    {
        (_shared, _maps, _depth) = (shared, shared.Maps, shared.Depth);
        _picture = _maps.Picture;
        _bits = _picture.BitDepthLuma;
        _quantizer = shared.Header.QpY;
        _strides = [_picture.Width, _picture.ChromaWidth, _picture.ChromaWidth];
        _syntax = new HevcBlockSyntax(_maps, shared.Header.Inter?.ActiveReferences ?? [0, 0]);
        _intra = new HevcIntraBlocks(_maps) { Region = _maps.Region };
        _modes = new HevcCtuSearchModes(_bits);
        _price = PriceOf(_quantizer);
        _colorWeight = Math.Pow(2, (_quantizer - HevcDeblocking.ChromaQp(_quantizer)) / 3.0);
        for (int depth = 0; depth < 4; depth++)
        {
            int size = 1 << Largest - depth;
            _before[depth] = new byte[HevcContexts.InterCount];
            (_best[depth], _tried[depth]) = (new Found(size), new Found(size));
        }

        BeginMoved();
    }

    internal static double PriceOf(int quantizer) => 0.57 * Math.Pow(2, (quantizer - 12) / 3.0);

    /// <summary>What was found for a block of one size.</summary>
    private sealed class Found(int size)
    {
        internal HevcCodingBlock Block;

        internal HevcValues Values { get; } = new(size * size);

        /// <summary>What a decoder makes of it.</summary>
        internal ushort[][] Samples { get; } =
        [new ushort[size * size], new ushort[size * size / 4], new ushort[size * size / 4]];

        /// <summary>The states of the contexts behind it.</summary>
        internal byte[] Contexts { get; } = new byte[HevcContexts.InterCount];

        internal double Cost { get; set; }
    }

    /// <summary>Finds the blocks of 64 by 64 pixels.</summary>
    internal void Search(int row, int column)
    {
        if (column == 0)
        {
            if (row == 0 || _shared.Contexts.Length == 0 || _maps.Sps.PicWidthInCtbs == 1)
                HevcContexts.Initialize(_contexts, _quantizer, _shared.Header.InitType);
            else
                _shared.Contexts[row - 1].CopyTo(_contexts, 0);
        }

        int at = row * _maps.Sps.PicWidthInCtbs + column;
        _tree = _shared.Trees[at];
        Search(column << Largest, row << Largest, Largest, 0);
        if (column == 1)
            _contexts.CopyTo(_shared.Contexts[row], 0);
    }

    private HevcTree _tree = null!;

    private static double BitsOf(in HevcBitCounter counter) => counter.Bits / (double)(1 << HevcBitCounter.FractionBits);

    // Finds the best for a block, whole or cut, puts it into the picture, and tells what it costs.
    private double Search(int x, int y, int log2, int place)
    {
        if (x >= _picture.Width || y >= _picture.Height)
            return 0;
        int depth = Largest - log2;
        if (!_syntax.IsInside(x, y, log2))
        {
            ForgetVectors(depth);
            return SearchParts(x, y, log2, place, double.MaxValue);
        }

        _contexts.CopyTo(_before[depth], 0);
        _best[depth].Cost = double.MaxValue;
        Mark(x, y, log2, 0);
        if (log2 <= LargestTransform || _shared.References is not null)
            SearchWhole(x, y, log2);
        Mark(x, y, log2, 0);
        Found best = _best[depth];
        if (log2 > Smallest && !IsSettled(best))
        {
            _before[depth].CopyTo(_contexts, 0);
            var counter = new HevcBitCounter(_contexts, true);
            _syntax.Cut(ref counter, x, y, log2, true);
            double ofCut = _price * BitsOf(counter),
                cost = ofCut + SearchParts(x, y, log2, place, best.Cost - ofCut);
            if (cost < best.Cost)
                return cost;
        }

        Take(best, x, y, log2, place);
        best.Contexts.CopyTo(_contexts, 0);
        return best.Cost;
    }

    private double SearchParts(int x, int y, int log2, int place, double limit)
    {
        int half = 1 << log2 - 1,
            quarter = 1 << 2 * (log2 - 3);
        double sum = 0;
        for (int i = 0; i < 4; i++)
        {
            // Rounding must not make a sum that is not finished look like the better one.
            if (sum >= limit)
                return double.MaxValue;
            sum += Search(x + (i & 1) * half, y + (i >> 1) * half, log2 - 1, place + i * quarter);
        }

        return sum;
    }

    // Where nothing is left to add, smaller blocks hardly do better.
    private static bool IsSettled(Found best) => best.Cost < double.MaxValue && best.Block.Kind == HevcBlockKind.Skipped;

    private void SearchWhole(int x, int y, int log2)
    {
        _contextsOf = Largest - log2;
        double least = double.MaxValue;
        if (_shared.References is not null)
            least = SearchMoved(x, y, log2);
        if (log2 <= LargestTransform && least > 0 && MayComeFromWithin(log2))
            SearchWithin(x, y, log2, least);
    }

    // Other pictures that leave nothing to add are hardly beaten, and what no other picture is made from can be a little worse.
    private bool MayComeFromWithin(int log2)
    {
        if (_shared.References is null)
            return true;
        const double FewBits = 1 / 8.0;
        Found best = _best[Largest - log2];
        int samples = 1 << 2 * log2;
        return HevcBlockSyntax.HasValues(best.Values, 0, samples / 16)
            && (_shared.IsReference || best.Cost > FewBits * samples * _price);
    }

    private int UnitOf(int x, int y) => (y >> 2) * _maps.UnitsWide + (x >> 2);

    // Tells for all of a block whether later ones may use its samples: those of the picture's region, or 0 for not yet.
    private void Mark(int x, int y, int log2, int region) => Fill(_maps.Reconstructed, x, y, 1 << log2, 1 << log2, region);

    private void Fill<T>(T[] map, int x, int y, int width, int height, T value)
    {
        int at = UnitOf(x, y);
        for (int row = 0; row < Math.Max(height >> 2, 1); row++)
            map.AsSpan(at + row * _maps.UnitsWide, Math.Max(width >> 2, 1)).Fill(value);
    }

    // Tells what the block that stands in the picture costs, and keeps it when it is the best until now.
    private void Weigh(Found found, int x, int y, int log2, double error)
    {
        int depth = Largest - log2;
        _before[depth].CopyTo(found.Contexts, 0);
        var counter = new HevcBitCounter(found.Contexts, true);
        _syntax.Cut(ref counter, x, y, log2, false);
        _syntax.Block(ref counter, found.Block, found.Values, 0, x, y);
        found.Cost = error + _price * BitsOf(counter);
        if (found.Cost >= _best[depth].Cost)
            return;
        int size = 1 << log2;
        for (int plane = 0; plane < 3; plane++)
        {
            int own = plane == 0 ? size : size / 2;
            Copy(_picture.Plane(plane).AsSpan(PlaceOf(plane, x, y)), _strides[plane], found.Samples[plane], own, own);
        }

        (_best[depth], _tried[depth]) = (found, _best[depth]);
    }

    private static void Copy(ReadOnlySpan<ushort> from, int stride, Span<ushort> to, int toStride, int size)
    {
        for (int row = 0; row < size; row++)
            from.Slice(row * stride, size).CopyTo(to[(row * toStride)..]);
    }

    private int PlaceOf(int plane, int x, int y) => plane == 0 ? y * _strides[0] + x : (y >> 1) * _strides[plane] + (x >> 1);

    // Puts a block into the picture, with all that later ones and the smoothing of edges ask about it.
    private void Take(Found found, int x, int y, int log2, int place)
    {
        int size = 1 << log2;
        ref HevcCodingBlock block = ref found.Block;
        for (int plane = 0; plane < 3; plane++)
        {
            int own = plane == 0 ? size : size / 2;
            Copy(found.Samples[plane], own, _picture.Plane(plane).AsSpan(PlaceOf(plane, x, y)), _strides[plane], own);
        }

        _tree.Blocks[place >> 2] = block;
        _tree.Values.CopyFrom(found.Values, 0, place, size * size);
        Fill(_maps.CtDepth, x, y, size, size, block.Depth);
        Fill(_maps.Flags, x, y, size, size, block.Kind == HevcBlockKind.Skipped ? HevcPictureMaps.SkippedFlag : (byte)0);
        PutModes(block, x, y, size);
        PutMotion(block, x, y, size);
        MarkEdges(x, y, size, HevcPictureMaps.LeftEdgeFlag, HevcPictureMaps.TopEdgeFlag);
        MarkTransforms(found.Values, x, y, log2, log2, 0);
        Mark(x, y, log2, _maps.Region);
    }

    private void PutModes(in HevcCodingBlock block, int x, int y, int size)
    {
        if (block.Kind != HevcBlockKind.Intra || block.Parts == HevcPartMode.Whole)
        {
            int mode = block.Kind == HevcBlockKind.Intra ? block.Mode(0) : HevcIntraPredictor.Dc;
            Fill(_maps.IntraMode, x, y, size, size, (byte)mode);
            return;
        }

        int half = size / 2;
        for (int i = 0; i < 4; i++)
            Fill(_maps.IntraMode, x + (i & 1) * half, y + (i >> 1) * half, half, half, (byte)block.Mode(i));
    }

    private void MarkEdges(int x, int y, int size, byte left, byte above)
    {
        int at = UnitOf(x, y);
        for (int i = 0; i < size >> 2; i++)
        {
            _maps.Flags[at + i * _maps.UnitsWide] |= left;
            _maps.Flags[at + i] |= above;
        }
    }

    private void MarkTransforms(HevcValues values, int x, int y, int log2, int whole, int place)
    {
        if (values.Depths[place] > whole - log2)
        {
            int half = 1 << log2 - 1,
                quarter = 1 << 2 * (log2 - 3);
            for (int i = 0; i < 4; i++)
                MarkTransforms(values, x + (i & 1) * half, y + (i >> 1) * half, log2 - 1, whole, place + i * quarter);
            return;
        }

        int size = 1 << log2;
        MarkEdges(x, y, size, HevcPictureMaps.LeftEdgeFlag, HevcPictureMaps.TopEdgeFlag);
        if ((values.Coded[place] & HevcValues.Brightness) == 0)
            return;
        int at = UnitOf(x, y);
        for (int row = 0; row < size >> 2; row++)
        {
            foreach (ref byte flags in _maps.Flags.AsSpan(at + row * _maps.UnitsWide, size >> 2))
                flags |= HevcPictureMaps.CodedFlag;
        }
    }
}
