namespace Darkraise.Video.H264.Encoding;

/// <summary>Finds how macroblocks are made best, and makes them.</summary>
/// <remarks>
/// Everything is weighed as the squares of the samples' errors and the bits together. What is tried is made where the picture is,
/// because a macroblock is made from those beside it.
/// </remarks>
internal sealed partial class H264BlockSearch : H264BlockCoder
{
    private const int SourceRow = 16;

    private readonly H264PictureSearch _shared;
    private readonly H264SearchDepth _depth;
    private readonly byte[] _contexts = new byte[H264Arithmetic.CountOfContexts];
    private readonly H264Quantiser _quantiser = new();

    private H264Macroblock _best = new();
    private H264Macroblock _tried = new();
    private double _least;

    // What the best costs, in 1/512 of a bit.
    private int _leastCosts;

    // The quantizer of the colours, and the sizes of steps for the brightness and the colours.
    private int _quantizerOfColors;
    private double _step;
    private double _stepOfColors;

    // What 1/512 of a bit is worth: in squares of errors, and as patterns of differences.
    private double _price;
    private double _patternPrice;

    internal H264BlockSearch(H264PictureSearch shared)
    {
        (_shared, _depth) = (shared, shared.Depth);
        Begin(shared.Slice, shared.Picture, 0, shared.References);
        SetPrices();
        for (int i = 0; i < _ways.Length; i++)
            _ways[i] = new Way();
        if (shared.VectorCosts is { } costs)
            _search = new H264VectorSearch(costs) { FurthestDown = shared.Down, Rounds = 3 };
    }

    /// <summary>Finds and makes a macroblock.</summary>
    internal void Search(int row, int column)
    {
        if (column == 0)
            _shared.Contexts[row].CopyTo(_contexts, 0);

        int columns = _picture.Columns;
        Enter(row * columns + column);
        Locate();
        (_least, _leastCosts) = (double.MaxValue, 0);
        double moved = double.MaxValue;
        bool isDone = false;
        if (_slice.Kind != H264SliceKind.I)
            isDone = SearchMoved(out moved);
        if (!isDone)
            SearchWithin(moved);
        // The samples themselves take fewer bits then, and no decoder has to take more than these and 128.
        if (_leastCosts > H264Macroblock.Samples * 8 * H264SymbolCosts.Bit)
            TakeSamples(_best);
        Finish();
        if (column == Math.Min(1, columns - 1) && row + 1 < _picture.Rows)
            _contexts.CopyTo(_shared.Contexts[row + 1], 0);
    }

    /// <summary>The size of the steps between values that a quantizer stands for.</summary>
    internal static double StepOf(int quantizer) => 0.625 * Math.Pow(2, quantizer / 6.0);

    private void SetPrices()
    {
        _quantizerOfColors = ColorQuantizer(_quantizer, 0, 0);
        (_step, _stepOfColors) = (StepOf(_quantizer), StepOf(_quantizerOfColors));
        _price = 0.1 * _step * _step / H264SymbolCosts.Bit;
        _patternPrice = 0.3 * _step / H264SymbolCosts.Bit;
    }

    private int CostOf(int context, int value) => H264SymbolCosts.CostOf(_contexts[context], value);

    // Keeps what is tried when it is better than all before.
    private void Weigh(double error)
    {
        var costs = new H264SymbolCosts(_contexts);
        CodeBlock(ref costs, _tried);
        double weight = error + _price * costs.Sum;
        if (weight >= _least)
            return;
        (_least, _leastCosts) = (weight, costs.Sum);
        (_best, _tried) = (_tried, _best);
    }

    private void TakeSamples(H264Macroblock to)
    {
        const int AllCoded = 0x2F;
        (to.Kind, to.Code, to.ColorMode) = (H264BlockKind.Plain, H264Macroblock.PlainCode, 0);
        (to.Pattern, to.Coded, to.Filled) = (AllCoded, ulong.MaxValue, ushort.MaxValue);
        to.Modes.AsSpan().Fill(DcMode);
        int count = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            ReadOnlySpan<ushort> source = SourceOf(plane);
            int size = plane == 0 ? 16 : 8;
            for (int i = 0; i < size * size; i++)
                to.Levels[count++] = (short)source[i / size * _strides[plane] + i % size];
        }
    }

    private void PutSamples(H264Macroblock from)
    {
        // The edges take the finest quantizer for it.
        _picture.Quantizers[_block] = 0;
        int count = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            Span<ushort> made = MadeOf(plane);
            int size = plane == 0 ? 16 : 8;
            for (int i = 0; i < size * size; i++)
                made[i / size * _strides[plane] + i % size] = (ushort)from.Levels[count++];
        }
    }

    // Makes the macroblock as a decoder will.
    private void Finish()
    {
        H264Macroblock own = _best;
        var learner = new H264SymbolLearner(_contexts);
        CodeBlock(ref learner, own);
        _picture.Patterns[_block] = (byte)own.Pattern;
        _picture.Filled[_block] = own.Filled;
        _picture.ColorModes[_block] = (byte)own.ColorMode;
        if (own.IsIntra)
        {
            if (_slice.Kind == H264SliceKind.I)
                ForgetReferences();
            else
                ForgetMotion();
            own.Modes.CopyTo(_picture.Modes, _block * 16);
            if (own.IsPlain)
                PutSamples(own);
            else
            {
                LoadCoefficients(own);
                bool isWhole = (own.Kind & H264BlockKind.Intra16) != 0;
                ReconstructIntra(isWhole ? (own.Code - 1) % 4 : -1, own.ColorMode);
            }
        }
        else
        {
            if (own.IsSkipped)
            {
                LoadMotion();
                SetMotion(own);
                _picture.Directs[_block] = (byte)(_slice.Kind == H264SliceKind.B ? 15 : 0);
            }

            KeepMotion();
            PredictInter();
            LoadCoefficients(own);
            AddResidual();
        }

        (_shared.Found[_block], _best) = (own, _shared.Found[_block]);
    }
}
