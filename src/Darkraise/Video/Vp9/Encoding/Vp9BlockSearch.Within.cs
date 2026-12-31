using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

internal sealed partial class Vp9BlockSearch
{
    private const int Modes = 10;

    // Tries to make a block from what is around it.
    private void SearchWithin(ref Vp9Block best, in Vp9Around around, int row, int column, ref double bestCost, ref int side)
    {
        Vp9Block block = default;
        (block.Size, block.First, block.Second, block.Filter) = (best.Size, 0, -1, Vp9Around.NoFilter);
        Vp9Tile.Part part = Vp9Tile.PartOf(_frame, block.Size, 0, row, column);
        int most = Vp9Sizes.Transform(block.Size),
            ofKind = CostOfKind(around, false),
            empty = _costs.OfChoice(Vp9Odds.Empty + around.EmptyContext, false),
            contextOfTransform = around.TransformContext(Math.Max(most, 1));
        Span<double> estimates = stackalloc double[Modes];
        Span<int> modes = stackalloc int[Modes];
        for (int mode = 0; mode < Modes; mode++)
        {
            int rate = CostOfMode(around, block, mode);
            estimates[mode] = EstimateWithin(part, most, mode, around) + _patternPrice * rate;
            modes[mode] = mode;
        }

        estimates.Sort(modes);
        if (!_frame.Header.IsStill && estimates[0] > 0.8 * _leastMoved)
            return;
        double bestBright = double.MaxValue;
        Vp9Block bestBlock = block;
        for (int i = 0; i < _depth.Within; i++)
        {
            for (int part4 = 0; part4 < 4; part4++)
                block.Modes[part4] = (byte)modes[i];
            block.Mode = (byte)modes[i];
            int rate = CostOfMode(around, block, block.Mode);
            for (int transform = most; transform >= Math.Max(0, most - _depth.Transforms); transform--)
            {
                block.Transform = (byte)transform;
                Weight weight = default;
                CodeTried(block, part, transform, around, ref weight);
                double cost =
                    weight.Error + _price * (weight.Rate + rate + _costs.OfTransform(most, contextOfTransform, transform));
                if (cost < bestBright)
                    (bestBright, bestBlock) = (cost, block);
            }
        }

        if (bestBright + _price * (ofKind + empty) >= bestCost)
            return;
        double colour = SearchColour(ref bestBlock, around, row, column, out int ofColour);
        double all = bestBright + colour + _price * (ofKind + empty);
        if (all >= bestCost)
            return;
        (best, bestCost) = (bestBlock, all);
        side = ofKind + CostOfMode(around, bestBlock, bestBlock.Mode) + ofColour;
    }

    // What it costs to say whether a block is made from other pictures.
    private int CostOfKind(in Vp9Around around, bool isMoved) =>
        _frame.Header.IsStill ? 0 : _costs.OfChoice(Vp9Odds.Moved + around.MovedContext(), isMoved);

    private int CostOfMode(in Vp9Around around, in Vp9Block block, int mode) =>
        _frame.Header.IsStill
            ? Vp9Costs.OfKeyMode(around.ModeAbove(block, 0), around.ModeLeft(block, 0), mode)
            : _costs.OfMode(block.Size, mode);

    // Tells about what is left when a block is made in a way; the samples beside each transform are those that are wanted there.
    private double EstimateWithin(in Vp9Tile.Part part, int transform, int mode, in Vp9Around around)
    {
        int step = 1 << transform,
            width = 4 * step,
            stride = _frame.Picture.Sizes[part.Plane].Width;
        Span<ushort> made = _frame.Picture.Planes[part.Plane];
        ReadOnlySpan<ushort> source = _shared.Source.Planes[part.Plane];
        double sum = 0;
        for (int y = 0; y < Math.Min(part.Height, part.SeenHeight); y += step)
        {
            for (int x = 0; x < Math.Min(part.Width, part.SeenWidth); x += step)
            {
                Predict(part, x, y, transform, mode, around);
                int at = (part.Y + 4 * y) * stride + part.X + 4 * x;
                sum += SampleMatch.Patterns(source[at..], stride, made[at..], stride, width, width);
                if (step == part.Width && step == part.Height)
                    continue;
                for (int i = 0; i < width; i++)
                    source.Slice(at + i * stride, width).CopyTo(made[(at + i * stride)..]);
            }
        }

        return sum;
    }

    // Codes a plane without keeping it.
    private int CodeTried(in Vp9Block block, in Vp9Tile.Part part, int transform, in Vp9Around around, ref Weight weight)
    {
        AboveOf(part).CopyTo(_aboveTried);
        LeftOf(part).CopyTo(_leftTried);
        return Code(block, part, transform, false, _aboveTried, _leftTried, around, ref weight);
    }

    // Finds how the colours of a block are made.
    private double SearchColour(ref Vp9Block block, in Vp9Around around, int row, int column, out int rate)
    {
        Vp9Tile.Part first = Vp9Tile.PartOf(_frame, block.Size, 1, row, column),
            second = Vp9Tile.PartOf(_frame, block.Size, 2, row, column);
        int transform = Vp9Sizes.ColourTransform(block, _frame.Header.Format);
        Span<double> estimates = stackalloc double[Modes];
        Span<int> modes = stackalloc int[Modes];
        for (int mode = 0; mode < Modes; mode++)
        {
            modes[mode] = mode;
            estimates[mode] =
                EstimateWithin(first, transform, mode, around)
                + EstimateWithin(second, transform, mode, around)
                + _patternPrice * _costs.OfColourMode(block.Mode, mode);
        }

        estimates.Sort(modes);
        double best = double.MaxValue;
        int bestMode = 0;
        for (int i = 0; i < Math.Max(_depth.Within - 1, 1); i++)
        {
            block.ColourMode = (byte)modes[i];
            Weight weight = default;
            CodeTried(block, first, transform, around, ref weight);
            CodeTried(block, second, transform, around, ref weight);
            double cost = weight.Error + _price * (weight.Rate + _costs.OfColourMode(block.Mode, modes[i]));
            if (cost < best)
                (best, bestMode) = (cost, modes[i]);
        }

        block.ColourMode = (byte)bestMode;
        rate = _costs.OfColourMode(block.Mode, bestMode);
        return best;
    }

    // Finds how the quarters or halves of a block of 8 x 8 are made from what is around them, and makes them.
    private double SearchParts(int row, int column, int size)
    {
        Vp9Around around = Place(row, column, size);
        Vp9Block block = default;
        (block.Size, block.Second, block.Filter) = ((byte)size, -1, Vp9Around.NoFilter);
        Vp9Tile.Part part = Vp9Tile.PartOf(_frame, size, 0, row, column);
        Span<byte> above = _aboveTried.AsSpan(0, 2),
            left = _leftTried.AsSpan(0, 2);
        AboveOf(part).CopyTo(above);
        LeftOf(part).CopyTo(left);
        int side = CostOfKind(around, false),
            across = size is 0 or 1 ? 1 : 2,
            down = size is 0 or 2 ? 1 : 2;
        Span<byte> bestAbove = stackalloc byte[2],
            bestLeft = stackalloc byte[2],
            ownAbove = stackalloc byte[2],
            ownLeft = stackalloc byte[2];
        for (int own = 0; own < 4; own++)
        {
            if (!Vp9Sizes.IsOwnPart(size, own, out int same))
            {
                block.Modes[own] = block.Modes[same];
                continue;
            }

            double best = double.MaxValue;
            int bestMode = 0,
                bestRate = 0;
            for (int i = 0; i <= Modes; i++)
            {
                // At last the best is made once more, for those behind it.
                int mode = i < Modes ? i : bestMode;
                above.CopyTo(ownAbove);
                left.CopyTo(ownLeft);
                Weight weight = default;
                for (int y = own >> 1; y < (own >> 1) + down; y++)
                {
                    for (int x = own & 1; x < (own & 1) + across; x++)
                    {
                        int count = CodeOne(block, part, x, y, 0, mode, false, ownAbove, ownLeft, around, ref weight);
                        (ownAbove[x], ownLeft[y]) = (count > 0 ? (byte)1 : (byte)0, count > 0 ? (byte)1 : (byte)0);
                    }
                }

                int rate = _frame.Header.IsStill
                    ? Vp9Costs.OfKeyMode(around.ModeAbove(block, own), around.ModeLeft(block, own), mode)
                    : _costs.OfMode(0, mode);
                double cost = weight.Error + _price * (weight.Rate + rate);
                if (cost < best)
                {
                    (best, bestMode, bestRate) = (cost, mode, rate);
                }
            }

            ownAbove.CopyTo(above);
            ownLeft.CopyTo(left);
            block.Modes[own] = (byte)bestMode;
            side += bestRate;
        }

        block.Mode = block.Modes[3];
        SearchColour(ref block, around, row, column, out int ofColour);
        return Make(ref block, around, row, column, side + ofColour);
    }
}
