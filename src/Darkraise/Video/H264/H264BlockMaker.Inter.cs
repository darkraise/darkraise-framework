namespace Darkraise.Video.H264;

/// <content>Predicts samples from other pictures (ITU-T H.264, 8.4.2).</content>
internal abstract partial class H264BlockMaker
{
    private const int BlockSize = H264Interpolation.BlockStride * 16;

    // Blocks that lie at or behind the edge of a picture are copied here.
    private const int CopyStride = 32;

    private readonly ushort[][] _taken = [new ushort[BlockSize], new ushort[BlockSize]];
    private readonly ushort[] _copy = new ushort[CopyStride * CopyStride];

    private protected void PredictInter()
    {
        LocateSamples();
        if (IsEven(0, 0, 4))
        {
            PredictBlock(0, 0, 4);
            return;
        }

        for (int y = 0; y < 4; y += 2)
        {
            for (int x = 0; x < 4; x += 2)
            {
                if (IsEven(x, y, 2))
                {
                    PredictBlock(x, y, 2);
                    continue;
                }

                for (int i = 0; i < 4; i++)
                    PredictBlock(x + (i & 1), y + (i >> 1), 1);
            }
        }
    }

    // Whether all blocks of a part move together.
    private bool IsEven(int x, int y, int size)
    {
        int at = CacheStart + y * CacheRow + x;
        for (int list = 0; list < Lists; list++)
        {
            int index = _indexes[list][at];
            // Quarters that do not use a list may have other vectors there.
            for (int row = 0; row < size; row++)
            {
                if (_indexes[list].AsSpan(at + row * CacheRow, size).ContainsAnyExcept((sbyte)index))
                    return false;
                if (index >= 0 && _vectors[list].AsSpan(at + row * CacheRow, size).ContainsAnyExcept(_vectors[list][at]))
                    return false;
            }
        }

        return true;
    }

    private void PredictBlock(int x, int y, int size)
    {
        int at = CacheStart + y * CacheRow + x,
            first = _indexes[0][at],
            second = Lists == 2 ? _indexes[1][at] : NotThere;
        H264Reference before = first >= 0 ? ReferenceOf(0, first) : default,
            after = second >= 0 ? ReferenceOf(1, second) : default;
        // Without a word of the slice both count the same, or by how near they are.
        int? near = null;
        if (_slice.Kind == H264SliceKind.B && _slice.Set.WeightsOfBoth == 2 && first >= 0 && second >= 0)
        {
            int part = before.IsLongTerm || after.IsLongTerm ? 32 : (ScaleOf(before, after) ?? 128) >> 2;
            near = part is < -64 or > 128 ? 32 : part;
        }

        for (int plane = 0; plane < _planes.Length; plane++)
        {
            bool isSmall = plane > 0 && _picture.Sequence.Chroma != 3;
            int width = size * (isSmall ? 2 : 4),
                height = size * (isSmall && _picture.Sequence.Chroma == 1 ? 2 : 4),
                left = x * width / size,
                top = y * height / size;
            if (first >= 0)
                Take(0, plane, isSmall, before, _vectors[0][at], left, top, width, height);
            if (second >= 0)
                Take(1, plane, isSmall, after, _vectors[1][at], left, top, width, height);
            Span<ushort> target = _planes[plane].AsSpan(_starts[plane] + top * _strides[plane] + left);
            if (_slice.HasWeights)
                PutWeighted(target, plane, first, second, width, height);
            else if (near is { } share && share != 32)
                PutBoth(target, plane, width, height, 64 - share, share, 6, 0);
            else if (first >= 0 && second >= 0)
                H264Interpolation.PutMean(_taken[0], _taken[1], target, _strides[plane], width, height);
            else
                PutOne(target, _strides[plane], first >= 0 ? 0 : 1, width, height);
        }
    }

    private void Take(
        int list,
        int plane,
        bool isSmall,
        in H264Reference from,
        Vector vector,
        int left,
        int top,
        int width,
        int height
    )
    {
        Picture<ushort> samples = from.Frame.Samples!;
        (int columns, int rows) = samples.Sizes[plane];
        int stride = columns,
            start = 0;
        if (from.Fields != H264Frame.Both)
        {
            start = from.Fields == H264Frame.Bottom ? stride : 0;
            (stride, rows) = (stride * 2, rows / 2);
        }

        int unit = isSmall && _picture.Sequence.Chroma == 1 ? 8 : 16,
            x = _column * (isSmall ? 8 : 16) + left,
            y = (_isField ? _row >> 1 : _row) * unit + top,
            partX,
            partY;
        if (isSmall)
        {
            int down = vector.Y;
            if (_picture.Sequence.Chroma == 1)
            {
                // The colours of the two fields do not lie where their brightness does.
                if (_isField)
                    down +=
                        from.Fields == Current.Fields ? 0
                        : from.Fields == H264Frame.Bottom ? -2
                        : 2;
                (y, partY) = (y + (down >> 3), down & 7);
            }
            else
                (y, partY) = (y + (down >> 2), (down & 3) * 2);
            (x, partX) = (x + (vector.X >> 3), vector.X & 7);
        }
        else
        {
            (x, partX) = (x + (vector.X >> 2), vector.X & 3);
            (y, partY) = (y + (vector.Y >> 2), vector.Y & 3);
        }

        int before = isSmall ? 0 : H264Interpolation.Before,
            around = isSmall ? 1 : H264Interpolation.Around;
        ReadOnlySpan<ushort> source = samples.Planes[plane];
        int at = start + y * stride + x;
        if (x < before || y < before || x + width + around - before > columns || y + height + around - before > rows)
        {
            Copy(source[start..], stride, columns, rows, x - before, y - before, width + around, height + around);
            source = _copy;
            (stride, at) = (CopyStride, before * CopyStride + before);
        }

        if (isSmall)
            H264Interpolation.TakeColor(source, at, stride, _taken[list], width, height, partX, partY, _most);
        else
            H264Interpolation.TakeBrightness(source, at, stride, _taken[list], width, height, partX, partY, _most);
    }

    // Behind the edges the last samples go on.
    private void Copy(ReadOnlySpan<ushort> source, int stride, int columns, int rows, int x, int y, int width, int height)
    {
        for (int row = 0; row < height; row++)
        {
            ReadOnlySpan<ushort> from = source.Slice(Math.Clamp(y + row, 0, rows - 1) * stride, columns);
            Span<ushort> to = _copy.AsSpan(row * CopyStride, width);
            for (int i = 0; i < width; i++)
                to[i] = from[Math.Clamp(x + i, 0, columns - 1)];
        }
    }

    private void PutOne(Span<ushort> target, int stride, int list, int width, int height)
    {
        for (int y = 0; y < height; y++)
            _taken[list].AsSpan(y * H264Interpolation.BlockStride, width).CopyTo(target[(y * stride)..]);
    }

    private void PutWeighted(Span<ushort> target, int plane, int first, int second, int width, int height)
    {
        int halved = _isAdaptive && _isField ? 1 : 0,
            shift = _slice.WeightShifts[plane == 0 ? 0 : 1];
        H264Slice.Weight a = first >= 0 ? _slice.Weights[0][(first >> halved) * 3 + plane] : default,
            b = second >= 0 ? _slice.Weights[1][(second >> halved) * 3 + plane] : default;
        if (first >= 0 && second >= 0)
        {
            PutBoth(target, plane, width, height, a.Factor, b.Factor, shift + 1, a.Offset + b.Offset + 1 >> 1);
            return;
        }

        H264Slice.Weight weight = first >= 0 ? a : b;
        ushort[] taken = _taken[first >= 0 ? 0 : 1];
        H264Interpolation.PutWeighted(
            taken,
            taken,
            target,
            _strides[plane],
            width,
            height,
            weight.Factor,
            0,
            shift,
            weight.Offset,
            _most
        );
    }

    private void PutBoth(
        Span<ushort> target,
        int plane,
        int width,
        int height,
        int ofFirst,
        int ofSecond,
        int shift,
        int offset
    ) =>
        H264Interpolation.PutWeighted(
            _taken[0],
            _taken[1],
            target,
            _strides[plane],
            width,
            height,
            ofFirst,
            ofSecond,
            shift,
            offset,
            _most
        );
}
