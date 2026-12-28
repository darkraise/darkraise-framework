using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

internal sealed partial class Vp9BlockSearch
{
    // What is added before a fraction is left out: less where nothing is improved afterwards.
    private const float RoundTried = 0.38f,
        RoundMade = 0.5f;

    private readonly short[][] _differences = [new short[64 * Stride], new short[32 * Stride], new short[32 * Stride]];
    private readonly short[] _own = new short[32 * Stride];
    private readonly float[] _transformed = new float[32 * 32];
    private readonly int[] _steps = new int[32 * 32];
    private readonly int[] _values = new int[32 * 32];
    private readonly byte[] _aboveTried = new byte[Behind];
    private readonly byte[] _leftTried = new byte[Behind];

    /// <summary>What something costs in bits and in errors.</summary>
    private struct Weight
    {
        internal int Rate;
        internal double Error;
    }

    // Makes a block as it was chosen, with the best values, and gives what it costs with what it says besides.
    private double Make(ref Vp9Block block, in Vp9Around around, int row, int column, int side)
    {
        Vp9Format format = _frame.Header.Format;
        bool hasValues = false;
        Weight all = default;
        double energy = 0;
        Span<int> places = stackalloc int[Vp9Frame.Planes];
        for (int plane = 0; plane < Vp9Frame.Planes; plane++)
        {
            Vp9Tile.Part part = Vp9Tile.PartOf(_frame, block.Size, plane, row, column);
            int transform = plane == 0 ? block.Transform : Vp9Sizes.ColourTransform(block, format);
            if (!block.IsWithin)
                energy += MakeDifferences(block, part, row, column);
            hasValues |= Code(block, part, transform, true, AboveOf(part), LeftOf(part), around, ref all) > 0;
        }

        int context = around.EmptyContext,
            most = Vp9Sizes.Transform(block.Size);
        int ofTransform =
            block.Size < Vp9Sizes.Smallest || _frame.Modes.Transform != Vp9Header.ChosenTransform
                ? 0
                : _costs.OfTransform(most, around.TransformContext(most), block.Transform);
        double full = all.Error + _price * (all.Rate + side + _costs.OfChoice(Vp9Odds.Empty + context, false) + ofTransform);
        ref Vp9Block to = ref _grid.Blocks[row * _grid.Columns + column];
        if (block.IsWithin)
        {
            block.IsEmpty = !hasValues;
            to = block;
            return hasValues ? full : all.Error + _price * (side + _costs.OfChoice(Vp9Odds.Empty + context, true) + ofTransform);
        }

        double empty = energy + _price * (side + _costs.OfChoice(Vp9Odds.Empty + context, true));
        if (hasValues && full < empty)
        {
            to = block;
            return full;
        }

        block.IsEmpty = true;
        block.Transform = (byte)Math.Min(most, _frame.Modes.Transform);
        to = block;
        for (int plane = 0; plane < Vp9Frame.Planes; plane++)
        {
            Vp9Tile.Part part = Vp9Tile.PartOf(_frame, block.Size, plane, row, column);
            if (hasValues)
                Predict(block, part, row, column);
            AboveOf(part).Clear();
            LeftOf(part).Clear();
        }

        return empty;
    }

    private void Predict(in Vp9Block block, in Vp9Tile.Part part, int row, int column)
    {
        Vp9Format format = _frame.Header.Format;
        bool isColour = part.Plane > 0;
        _motion.Make(
            _frame,
            block,
            part,
            row,
            column,
            isColour && format.IsHalfWide ? 1 : 0,
            isColour && format.IsHalfHigh ? 1 : 0
        );
    }

    // Makes a part of a block from other pictures, and tells how far it is from what it is to be.
    private double MakeDifferences(in Vp9Block block, in Vp9Tile.Part part, int row, int column)
    {
        Predict(block, part, row, column);
        int stride = _frame.Picture.Sizes[part.Plane].Width,
            at = part.Y * stride + part.X,
            width = 4 * part.Width,
            height = 4 * part.Height;
        ReadOnlySpan<ushort> source = _shared.Source.Planes[part.Plane].AsSpan(at),
            made = _frame.Picture.Planes[part.Plane].AsSpan(at);
        SampleMatch.Subtract(source, stride, made, stride, _differences[part.Plane], Stride, width, height);
        return SampleMatch.Squares(source, stride, made, stride, width, height);
    }

    // Codes a plane of a block. What is made from around it is made on the way.
    private int Code(
        in Vp9Block block,
        in Vp9Tile.Part part,
        int transform,
        bool isLast,
        Span<byte> above,
        Span<byte> left,
        in Vp9Around around,
        ref Weight weight
    )
    {
        int step = 1 << transform,
            all = 0;
        for (int y = 0; y < Math.Min(part.Height, part.SeenHeight); y += step)
        {
            for (int x = 0; x < Math.Min(part.Width, part.SeenWidth); x += step)
            {
                int mode =
                    part.Plane > 0 ? block.ColourMode
                    : block.Size < Vp9Sizes.Smallest ? block.Modes[2 * y + x]
                    : block.Mode;
                int count = CodeOne(block, part, x, y, transform, mode, isLast, above, left, around, ref weight);
                all += count;
                Vp9Tile.KeepContexts(part, x, y, step, count > 0, above, left);
            }
        }

        return all;
    }

    // Codes one transform, and gives behind which value it ends.
    private int CodeOne(
        in Vp9Block block,
        in Vp9Tile.Part part,
        int x,
        int y,
        int transform,
        int mode,
        bool isLast,
        ReadOnlySpan<byte> above,
        ReadOnlySpan<byte> left,
        in Vp9Around around,
        ref Weight weight
    )
    {
        int plane = part.Plane,
            width = 4 << transform,
            stride = _frame.Picture.Sizes[plane].Width,
            depth = _frame.Header.Format.Depth,
            across = part.X + 4 * x,
            down = part.Y + 4 * y,
            at = down * stride + across,
            kind = 0;
        bool isWithin = block.IsWithin,
            isColour = plane > 0;
        Span<ushort> samples = _frame.Picture.Planes[plane].AsSpan(at);
        short[] differences = _differences[plane];
        int from = 4 * (y * Stride + x);
        if (isWithin)
        {
            Predict(part, x, y, transform, mode, around);
            kind = isColour || transform == 3 ? 0 : Vp9Within.KindOf(mode);
            (differences, from) = (_own, 0);
            ReadOnlySpan<ushort> source = _shared.Source.Planes[plane].AsSpan(at);
            SampleMatch.Subtract(source, stride, samples, stride, differences, Stride, width, width);
        }

        ReadOnlySpan<short> steps = _frame.StepsOf(0).Slice(isColour ? 2 : 0, 2);
        // The largest transform has steps of half the size, and its values are half as large.
        float scale = transform == 3 ? 0.5f : 1,
            mean = steps[0] * scale,
            other = steps[1] * scale;
        // How much of the squares of the values is one of the samples'.
        float share = transform == 3 ? 16 : 64;
        int length = width * width,
            order = 4 * transform + kind,
            context = Vp9Tile.ContextOf(above.Slice(x, 1 << transform), left.Slice(y, 1 << transform));
        Span<float> values = _transformed.AsSpan(0, length);
        Span<int> levels = _steps.AsSpan(0, length);
        Vp9ForwardTransforms.Transform(differences.AsSpan(from), Stride, values, transform, kind);
        int count = Vp9Quantiser.Divide(
            values,
            levels,
            mean,
            other,
            isLast ? RoundMade : RoundTried,
            order,
            out float energy,
            out float error
        );
        ReadOnlySpan<int> costs = _costs.ValuesOf(transform, isColour, isWithin);
        int rate;
        if (isLast)
        {
            error = energy;
            float price = (float)(_price * share);
            count = _quantiser.Improve(
                values,
                levels,
                count,
                mean,
                other,
                price,
                costs,
                transform,
                order,
                context,
                out rate,
                ref error
            );
        }
        else
        {
            rate = _quantiser.CostOf(levels, count, costs, transform, order, context);
        }

        weight.Rate += rate;
        weight.Error += error / share;
        if (isLast)
            KeepValues(levels, count, plane, across >> 2, down >> 2, order);
        if (count > 0 && (isLast || isWithin))
            Add(levels, count, steps, transform, kind, samples, stride, depth);
        return count;
    }

    private void KeepValues(ReadOnlySpan<int> levels, int count, int plane, int x, int y, int order)
    {
        int place = _levels.PlaceOf(plane, x, y);
        _levels.Counts[plane][place] = (ushort)count;
        ReadOnlySpan<short> places = Vp9Scans.Of(order >> 2, order & 3).Places;
        Span<short> to = _levels.Values[plane].AsSpan(16 * place, count);
        for (int i = 0; i < to.Length; i++)
            to[i] = (short)levels[places[i]];
    }

    // Adds what the values stand for, as a decoder does.
    private void Add(
        ReadOnlySpan<int> levels,
        int count,
        ReadOnlySpan<short> steps,
        int transform,
        int kind,
        Span<ushort> samples,
        int stride,
        int depth
    )
    {
        ReadOnlySpan<short> places = Vp9Scans.Of(transform, kind).Places;
        int used = 0,
            shift = transform == 3 ? 1 : 0;
        Span<int> values = _values;
        for (int i = 0; i < count; i++)
        {
            int place = places[i],
                level = levels[place];
            if (level == 0)
                continue;
            int size = Math.Abs(level) * steps[i == 0 ? 0 : 1] >> shift;
            values[place] = level < 0 ? -size : size;
            used |= place;
        }

        Vp9Transforms.Add(values, used, transform, kind, samples, stride, depth);
    }

    // Makes the samples of one transform from those around it.
    private void Predict(in Vp9Tile.Part part, int x, int y, int transform, int mode, in Vp9Around around)
    {
        (int Width, int Height) size = _frame.Picture.Sizes[part.Plane];
        int shift = part.Plane > 0 ? 1 : 0;
        _within.Make(
            _frame.Picture.Planes[part.Plane],
            size.Width,
            part.X + 4 * x,
            part.Y + 4 * y,
            8 * _grid.Columns >> shift,
            8 * _grid.Rows >> shift,
            transform,
            mode,
            y > 0 || around.HasAbove,
            x > 0 || around.HasLeft,
            x + (1 << transform) < part.Width,
            _frame.Header.Format.Depth
        );
    }
}
