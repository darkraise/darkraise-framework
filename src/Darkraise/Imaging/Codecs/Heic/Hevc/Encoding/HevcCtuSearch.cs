// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/search.c, src/search_intra.c, src/intra.c, src/transform.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// The decisions of one CTU after another. An instance serves one picture on one thread and reuses its buffers. Costs are
// doubles computed in the origin's order of operations; where it adds bits up, integers are added instead, because its
// bit costs are whole multiples of 1/32768 and their sums exact.
internal sealed partial class HevcCtuSearch
{
    internal const double BitUnits = 1 << HevcBitCounter.FractionBits;

    // The depth of a CU of 8 samples, and of the 4x4 luma units it may be split into.
    private const int MaxDepth = 3;
    private const int UnitDepth = 4;

    // How far beyond a limit, relative to it, the areas within are searched, so that rounding never ends one early.
    private const double LimitSlack = 1e-12;

    private const int Luma = 0;
    private const double LumaWeight = 0.8;
    private const double ChromaWeight = 1.5;

    // Within HevcContexts.QtCbf, where the chroma flags' contexts start.
    private const int ChromaCbf = 5;

    private readonly HevcEncoderPicture _picture;
    private readonly HevcEncoderSettings _settings;
    private readonly double _lambda;
    private readonly double _sqrtLambda;
    private readonly HevcCtuSearchModes _modes;
    private readonly ushort[][] _chromaLines;
    private readonly ushort[] _chromaPrediction = new ushort[16 * 16];

    // The states every quantiser reads, and those the costs are counted with.
    private readonly byte[] _committed = new byte[HevcContexts.Count];
    private readonly byte[] _states = new byte[HevcContexts.Count];

    // By depth: the CU as one unit, and the states before and after it, while its split is tried.
    private readonly HevcCtuSearchUnit[] _units = new HevcCtuSearchUnit[UnitDepth + 1];
    private readonly byte[][] _before = new byte[UnitDepth + 1][];
    private readonly byte[][] _after = new byte[UnitDepth + 1][];
    private HevcCtuSearchUnit _trial = new();

    // The samples of a split CTU while it is tried as one CU.
    private readonly ushort[][] _split;

    internal HevcCtuSearch(HevcEncoderPicture picture)
    {
        _picture = picture;
        _settings = picture.Settings;
        _lambda = HevcLambda.For(_settings.Qp);
        _sqrtLambda = Math.Sqrt(_lambda);
        _modes = new HevcCtuSearchModes(_settings.BitDepth);
        _chromaLines = [new ushort[HevcIntraReferences.Length(16)], new ushort[HevcIntraReferences.Length(16)]];
        _split =
        [
            new ushort[HevcCtu.Size * HevcCtu.Size],
            new ushort[HevcCtu.Size * HevcCtu.Size / 4],
            new ushort[HevcCtu.Size * HevcCtu.Size / 4],
        ];
        for (int depth = 0; depth <= UnitDepth; depth++)
        {
            _units[depth] = new HevcCtuSearchUnit();
            _before[depth] = new byte[HevcContexts.Count];
            _after[depth] = new byte[HevcContexts.Count];
        }
    }

    // Chooses the CTU at (ctu.X, ctu.Y): fills its levels, and its cells and Unfiltered samples in the picture. contexts
    // are the committed states after the CTU before it and are only read. CTUs come in raster order.
    internal void Search(HevcCtu ctu, ReadOnlySpan<byte> contexts)
    {
        contexts.CopyTo(_committed);
        contexts.CopyTo(_states);
        double cost = SearchSplit(ctu, ctu.X, ctu.Y, 0, double.MaxValue);
        if (IsInside(ctu.X, ctu.Y, 0) && _picture.CellAt(ctu.X, ctu.Y).Depth == 1)
            TryWhole(ctu, cost);
    }

    // search_cu below the CTU: decides the area of a CU, leaves the picture, the levels and the states as the decision
    // makes them, and returns its cost. An area outside the picture costs nothing. Once the cost cannot stay below limit
    // the area is abandoned undecided: what is returned is then at least limit.
    private double SearchArea(HevcCtu ctu, int x, int y, int depth, double limit)
    {
        if (x >= _picture.Width || y >= _picture.Height)
            return 0;
        if (!IsInside(x, y, depth))
            return SearchSplit(ctu, x, y, depth, limit);

        _states.CopyTo(_before[depth], 0);
        HevcCtuSearchUnit unit = ChooseMode(x, y, depth);
        double cost = Cost(unit, x, y, depth);
        if (depth < UnitDepth && unit.IsAnyCoded)
        {
            _states.CopyTo(_after[depth], 0);
            _before[depth].CopyTo(_states, 0);
            double split = SearchSplit(ctu, x, y, depth, Math.Min(cost, limit));
            if (split < cost)
                return split;
            _after[depth].CopyTo(_states, 0);
        }

        PlaceSamples(unit, x, y, depth);
        PlaceDecision(unit, ctu, x, y, depth, depth);
        return cost;
    }

    // The cost of an area as four of half its size. The search ends when it reaches limit: the cost of not splitting, or of
    // what a CU around the area may still spend on it. The origin knows the first alone; the second only leaves out work,
    // because the decision around it is made then.
    private double SearchSplit(HevcCtu ctu, int x, int y, int depth, double limit)
    {
        // The flag's bits count even where the picture's edge makes the split inferred.
        var counter = new HevcBitCounter(_states, isAdapting: true);
        if (depth < MaxDepth)
            counter.Bin(SplitContext(x, y, depth), 1);
        else
            counter.Bin(HevcContexts.PartSize, 0);
        double cost = counter.Bits / BitUnits * _lambda;

        int half = HevcCtu.Size >> (depth + 1);
        double slack = limit * LimitSlack;
        for (int i = 0; i < 4 && cost < limit; i++)
            cost += SearchArea(ctu, x + ((i & 1) * half), y + ((i >> 1) * half), depth + 1, limit - cost + slack);
        return cost;
    }

    // Tries a CTU whose first CU is one of 32 samples as a CU of 64 with that CU's mode, which it keeps when that costs no
    // more than the split: four 32x32 units, the split of their transform tree inferred. Nothing adapts here.
    private void TryWhole(HevcCtu ctu, double splitCost)
    {
        const int Half = HevcCtu.Size / 2;
        int mode = _picture.CellAt(ctu.X, ctu.Y).LumaMode;
        CopyCtu(ctu, isSaving: true);

        // The four depths' buffers are free once the split is decided.
        ReadOnlySpan<HevcCtuSearchUnit> quarters = _units.AsSpan(1, 4);
        for (int i = 0; i < 4; i++)
        {
            int x = ctu.X + ((i & 1) * Half);
            int y = ctu.Y + ((i >> 1) * Half);
            HevcCtuSearchUnit quarter = quarters[i];
            Start(quarter, x, y, 1);
            CodeLuma(quarter, x, y, 1, mode, 1);
            if (quarter.HasChroma)
                CodeChroma(quarter, x, y, 1, mode, 1);
            PlaceSamples(quarter, x, y, 1);
        }

        double cost = WholeCost(quarters, ctu.X, ctu.Y);
        if (splitCost < cost)
        {
            CopyCtu(ctu, isSaving: false);
            return;
        }

        for (int i = 0; i < 4; i++)
            PlaceDecision(quarters[i], ctu, ctu.X + ((i & 1) * Half), ctu.Y + ((i >> 1) * Half), 1, 0);
        ref HevcCell first = ref _picture.CellAt(ctu.X, ctu.Y);
        for (int component = 0; component < 3; component++)
        {
            // cbf_set_conditionally: the first unit's own flags already stand for the depths above them.
            if (IsCoded(quarters[1..], component))
                first.Cbf |= (ushort)(0x10 << (5 * component));
        }
    }

    private static bool IsCoded(ReadOnlySpan<HevcCtuSearchUnit> units, int component)
    {
        foreach (HevcCtuSearchUnit unit in units)
        {
            if (unit.IsCoded[component])
                return true;
        }

        return false;
    }

    // Copies the CTU's Unfiltered samples aside, or back.
    private void CopyCtu(HevcCtu ctu, bool isSaving)
    {
        for (int component = 0; component < _picture.Unfiltered.Length; component++)
        {
            int shift = component == Luma ? 0 : 1;
            int size = HevcCtu.Size >> shift;
            int stride = _picture.Width >> shift;
            int at = ((ctu.Y >> shift) * stride) + (ctu.X >> shift);
            for (int y = 0; y < size; y++)
            {
                Span<ushort> saved = _split[component].AsSpan(y * size, size);
                Span<ushort> row = _picture.Unfiltered[component].AsSpan(at + (y * stride), size);
                if (isSaving)
                    row.CopyTo(saved);
                else
                    saved.CopyTo(row);
            }
        }
    }

    // Writes a unit's samples to the picture.
    private void PlaceSamples(HevcCtuSearchUnit unit, int x, int y, int transformDepth)
    {
        int components = unit.HasChroma ? 3 : 1;
        for (int component = 0; component < components; component++)
        {
            int shift = component == Luma ? 0 : 1;
            int size = 1 << Log2Size(component, transformDepth);
            int stride = _picture.Width >> shift;
            int at = ((y >> shift) * stride) + (x >> shift);
            ReadOnlySpan<ushort> samples = unit.Samples[component];
            Span<ushort> plane = _picture.Unfiltered[component];
            for (int row = 0; row < size; row++)
                samples.Slice(row * size, size).CopyTo(plane[(at + (row * stride))..]);
        }
    }

    // Writes a unit's levels to the CTU and its decisions to the picture's cells.
    private void PlaceDecision(HevcCtuSearchUnit unit, HevcCtu ctu, int x, int y, int transformDepth, int depth)
    {
        for (int component = 0; component < 3; component++)
        {
            if (!unit.IsCoded[component])
                continue;
            int shift = component == Luma ? 0 : 1;
            short[] levels = component switch
            {
                Luma => ctu.LevelsY,
                1 => ctu.LevelsCb,
                _ => ctu.LevelsCr,
            };
            unit.Levels[component]
                .AsSpan(0, 1 << (2 * Log2Size(component, transformDepth)))
                .CopyTo(levels.AsSpan(HevcCtu.LevelsAt((x - ctu.X) >> shift, (y - ctu.Y) >> shift)));
        }

        HevcCell cell = Cell(unit, transformDepth, depth);
        int size = HevcCtu.Size >> transformDepth;
        for (int row = y; row < y + size; row += 4)
            _picture.Cells.AsSpan(((row >> 2) * (_picture.Width >> 2)) + (x >> 2), size >> 2).Fill(cell);
    }

    private static HevcCell Cell(HevcCtuSearchUnit unit, int transformDepth, int depth) =>
        new()
        {
            Depth = (byte)Math.Min(depth, MaxDepth),
            TransformDepth = (byte)transformDepth,
            IsSplit = depth == UnitDepth,
            LumaMode = (byte)unit.Mode,
            Cbf = unit.Cbf(transformDepth),
        };

    private bool IsInside(int x, int y, int depth)
    {
        int size = HevcCtu.Size >> depth;
        return x + size <= _picture.Width && y + size <= _picture.Height;
    }

    private int SplitContext(int x, int y, int depth) =>
        HevcContexts.SplitCuFlag
        + (x > 0 && _picture.CellAt(x - 1, y).Depth > depth ? 1 : 0)
        + (y > 0 && _picture.CellAt(x, y - 1).Depth > depth ? 1 : 0);

    // The side of a component's TU at a transform depth: four 4x4 luma units share one 4x4 unit of each chroma component.
    private static int Log2Size(int component, int transformDepth) =>
        component == Luma ? 6 - transformDepth : 5 - Math.Min(transformDepth, MaxDepth);
}
