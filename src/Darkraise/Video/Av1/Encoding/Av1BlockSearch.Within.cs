using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Av1.Encoding;

/// <content>Blocks that are made from what is around them.</content>
internal sealed partial class Av1BlockSearch
{
    private const int Modes = ModeInfoReader.ModeCount;

    // Tries to make a block from what is around it.
    private void SearchWithin()
    {
        CodedBlock block = _within;
        BlockSize size = block.Mode.Size;
        (block.Ref0, block.Ref1) = (0, -1);
        TxSize largest = ModeInfoWriter.MaxTxSize(size);
        block.Mode.TxSize = largest;
        Part part = PartOf(block, 0);
        // Seven more for the directions between those that have names.
        Span<double> estimates = stackalloc double[Modes + 7];
        Span<(PredictionMode Mode, int Delta)> modes = stackalloc (PredictionMode, int)[Modes + 7];
        int count = 0,
            bestDirection = -1;
        for (int mode = 0; mode < Modes; mode++)
        {
            Estimate((PredictionMode)mode, 0, estimates, modes);
            if (
                IntraPredictor.IsDirectional((PredictionMode)mode)
                && (bestDirection < 0 || estimates[mode] < estimates[bestDirection])
            )
                bestDirection = mode;
        }

        double least = estimates[0];
        foreach (double estimate in estimates[..count])
            least = Math.Min(least, estimate);
        if (_header.IsInter && least > 0.8 * _leastMoved)
            return;
        if (ModeInfoWriter.UsesAngleDelta(size) && _shared.Depth.Within > 1 && estimates[bestDirection] < 1.2 * least)
        {
            PredictionMode direction = modes[bestDirection].Mode;
            for (int delta = -IntraPredictor.MaxAngleDelta; delta <= IntraPredictor.MaxAngleDelta; delta++)
            {
                if (delta != 0)
                    Estimate(direction, delta, estimates, modes);
            }
        }

        estimates[..count].Sort(modes[..count]);
        double bestBright = double.MaxValue;
        BlockModeInfo best = block.Mode;
        int most = size == BlockSize.Block4x4 ? 0 : _shared.Depth.Transforms;
        for (int i = 0; i < _shared.Depth.Within; i++)
        {
            (block.Mode.YMode, block.Mode.YAngleDelta) = modes[i];
            int rate = CostOfBrightMode(block);
            TxSize transform = largest;
            for (int cuts = 0; cuts <= most; cuts++)
            {
                block.Mode.TxSize = transform;
                Weight weight = default;
                CodeTried(block, PartOf(block, 0), ref weight);
                double cost = weight.Error + _price * (weight.Rate + rate + CostOfTransform(block));
                if (cost < bestBright)
                    (bestBright, best) = (cost, block.Mode);
                if (transform == TxSize.Tx4x4)
                    break;
                transform = TxSizes.Sub(transform);
            }
        }

        block.Mode = best;
        int side = CostOfKind(false) + CostOfBrightMode(block) + CostOfTransform(block);
        double all = bestBright + _price * (CostOfKind(false) + CostOfSkip(false));
        if (all >= _bestCost)
            return;
        if (block.ChromaReference)
        {
            all += SearchColour(block, out int ofColour);
            side += ofColour;
        }

        if (all >= _bestCost)
            return;
        (_bestCost, _bestSide) = (all, side);
        block.CopyTo(_best);

        void Estimate(PredictionMode mode, int delta, Span<double> estimates, Span<(PredictionMode Mode, int Delta)> modes)
        {
            (block.Mode.YMode, block.Mode.YAngleDelta) = (mode, delta);
            estimates[count] = EstimateWithin(block, part) + _patternPrice * CostOfBrightMode(block);
            modes[count++] = (mode, delta);
        }
    }

    private int CostOfBrightMode(CodedBlock block)
    {
        var costs = new SymbolCosts();
        _coder.CodeBrightMode(ref costs, block, _above, _left);
        return costs.Sum;
    }

    private int CostOfColourMode(CodedBlock block)
    {
        var costs = new SymbolCosts();
        _coder.CodeColourMode(ref costs, block);
        return costs.Sum;
    }

    private int CostOfTransform(CodedBlock block)
    {
        var costs = new SymbolCosts();
        _coder.CodeTransform(ref costs, block, _above, _left);
        return costs.Sum;
    }

    // Tells about what is left when a block is made in a way; the samples beside each transform are those that are wanted there.
    private double EstimateWithin(CodedBlock block, in Part part)
    {
        int width = TxSizes.Width(part.Transform),
            height = TxSizes.Height(part.Transform),
            stride = _shared.Planes[part.Plane].Width;
        ushort[] made = _shared.Planes[part.Plane].Samples,
            source = _shared.Source.Planes[part.Plane];
        double sum = 0;
        for (int y = 0; y < part.SeenHeight; y += height >> 2)
        {
            for (int x = 0; x < part.SeenWidth; x += width >> 2)
            {
                PredictWithin(block, part, x, y);
                int at = (part.Y + 4 * y) * stride + part.X + 4 * x;
                sum += SampleMatch.Patterns(source.AsSpan(at), stride, made.AsSpan(at), stride, width, height);
                if (width == part.Width && height == part.Height)
                    continue;
                for (int i = 0; i < height; i++)
                    source.AsSpan(at + i * stride, width).CopyTo(made.AsSpan(at + i * stride));
            }
        }

        return sum;
    }

    // Finds how the colours of a block are made. The brightness it was given is made again for that.
    private double SearchColour(CodedBlock block, out int rate)
    {
        Part first = PartOf(block, 1),
            second = PartOf(block, 2);
        Span<double> estimates = stackalloc double[Modes];
        Span<UvPredictionMode> modes = stackalloc UvPredictionMode[Modes];
        for (int mode = 0; mode < Modes; mode++)
        {
            modes[mode] = (UvPredictionMode)mode;
            (block.Mode.UvMode, block.Mode.UvAngleDelta) = (modes[mode], 0);
            estimates[mode] =
                EstimateWithin(block, first) + EstimateWithin(block, second) + _patternPrice * CostOfColourMode(block);
        }

        estimates.Sort(modes);
        double best = double.MaxValue;
        BlockModeInfo bestMode = block.Mode;
        rate = 0;
        int bestRate = 0,
            tried = Math.Max(_shared.Depth.Within - 1, 1);
        for (int i = 0; i < tried; i++)
        {
            block.Mode.UvMode = modes[i];
            Try();
        }

        if (ModeInfoWriter.CflAllowed(block.Mode.Size, false, 1, 1))
        {
            Weight unused = default;
            CodeTried(block, PartOf(block, 0), ref unused);
            KeepBrightness(block);
            block.Mode.UvMode = UvPredictionMode.Cfl;
            (int u, int v) = (FollowingOf(block, first), FollowingOf(block, second));
            if (u != 0 || v != 0)
            {
                (block.Mode.CflAlphaIndex, block.Mode.CflAlphaSigns) = ChromaFromLuma.Code(u, v);
                Try();
            }
        }

        (block.Mode, rate) = (bestMode, bestRate);
        return best;

        void Try()
        {
            int own = CostOfColourMode(block);
            Weight weight = default;
            CodeTried(block, first, ref weight);
            CodeTried(block, second, ref weight);
            double cost = weight.Error + _price * (weight.Rate + own);
            if (cost < best)
                (best, bestMode, bestRate) = (cost, block.Mode, own);
        }
    }

    // Finds how strongly a colour follows the brightness, in eighths.
    private int FollowingOf(CodedBlock block, in Part part)
    {
        BlockModeInfo mode = block.Mode;
        block.Mode.UvMode = UvPredictionMode.Dc;
        PredictWithin(block, part, 0, 0);
        block.Mode = mode;
        int stride = _shared.Planes[part.Plane].Width,
            at = part.Y * stride + part.X;
        ushort[] made = _shared.Planes[part.Plane].Samples,
            source = _shared.Source.Planes[part.Plane];
        // Without a difference it is only prepared.
        _following.Predict(made, at, stride, part.Transform, 0, _depth);
        ReadOnlySpan<short> brightness = _following.Ac;
        long both = 0,
            own = 0;
        for (int y = 0; y < part.Height; y++)
        {
            for (int x = 0; x < part.Width; x++)
            {
                int bright = brightness[y * ChromaFromLuma.BufferLine + x];
                both += bright * (source[at + y * stride + x] - made[at + y * stride + x]);
                own += bright * bright;
            }
        }

        // The brightness has three more bits, and so has the factor.
        return own == 0 ? 0 : (int)Math.Clamp(Math.Round(64.0 * both / own), -ChromaFromLuma.MaxAlpha, ChromaFromLuma.MaxAlpha);
    }

    // Keeps the brightness of a block for its colours, transform by transform as a decoder does.
    private void KeepBrightness(CodedBlock block)
    {
        Av1Plane plane = _shared.Planes[0];
        BlockSize size = block.Mode.Size;
        if (BlockSizes.Width(size) == 4 || BlockSizes.Height(size) == 4)
        {
            // The colours belong to this block and those before it, back to an even place.
            int row = block.MiRow - (BlockSizes.Height(size) == 4 ? 1 : 0),
                column = block.MiCol - (BlockSizes.Width(size) == 4 ? 1 : 0);
            TxSize all = TxSizes.FromSides(Math.Max(BlockSizes.Width(size), 8), Math.Max(BlockSizes.Height(size), 8));
            _following.Store(plane.Samples, 4 * row * plane.Width + 4 * column, plane.Width, 0, 0, all);
            return;
        }

        Part part = PartOf(block, 0);
        for (int y = 0; y < part.SeenHeight; y += TxSizes.Height(part.Transform) >> 2)
        {
            for (int x = 0; x < part.SeenWidth; x += TxSizes.Width(part.Transform) >> 2)
                _following.Store(
                    plane.Samples,
                    (part.Y + 4 * y) * plane.Width + part.X + 4 * x,
                    plane.Width,
                    y,
                    x,
                    part.Transform
                );
        }
    }

    // Makes the samples of one transform from those around it.
    private void PredictWithin(CodedBlock block, in Part part, int x, int y)
    {
        ref readonly BlockModeInfo own = ref block.Mode;
        bool isColour = part.Plane > 0;
        PredictionMode mode = isColour ? ModeInfoWriter.UvIntraMode(own.UvMode) : own.YMode;
        int delta = isColour ? own.UvAngleDelta : own.YAngleDelta,
            shift = isColour ? 1 : 0,
            r = block.MiRow,
            c = block.MiCol;
        BlockSize size = own.Size;
        var place = new IntraBlock
        {
            SuperblockSize = BlockSize.Block64x64,
            Size = size,
            Partition = block.Partition,
            MiRow = r,
            MiCol = c,
            MiRows = _header.MiRows,
            MiCols = _header.MiCols,
            TileMiRowEnd = _tileRowEnd,
            TileMiColEnd = _tileColumnEnd,
            SubX = shift,
            SubY = shift,
            HaveTop = _around.Up(isColour && BlockSizes.MiHeight(size) < 2 ? r - 1 : r),
            HaveLeft = _around.Left(isColour && BlockSizes.MiWidth(size) < 2 ? c - 1 : c),
            PlaneWidth = part.Width,
            PlaneHeight = part.Height,
            EnableEdgeFilter = _shared.Sequence.EnableIntraEdgeFilter,
            EdgeFilterType = _around.EdgeFilterType(r, c, size, part.Plane),
        };
        IntraEdges edges = IntraEdge.Availability(place, part.Transform, y, x, mode, delta, false);
        Av1Plane plane = _shared.Planes[part.Plane];
        IntraPredictor.Predict(
            mode,
            delta,
            null,
            part.Transform,
            edges,
            plane.Samples,
            (part.Y + 4 * y) * plane.Width + part.X + 4 * x,
            plane.Width,
            _depth
        );
    }
}
