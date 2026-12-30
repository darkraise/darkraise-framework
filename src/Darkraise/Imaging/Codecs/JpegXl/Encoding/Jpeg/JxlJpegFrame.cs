// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_frame.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Jpeg;

// ComputeJPEGTranscodingData: the frame that holds a JPEG's coefficients. Its blocks are the JPEG's transposed, its
// quantiser scales by 1, and in a 4:4:4 picture of three components each tile's chroma is stored less a share of its luma.
internal sealed class JxlJpegFrame
{
    private const int GroupDimInBlocks = JxlFrameDimensions.GroupDimDefault / JxlFrameDimensions.BlockDim;
    private const int Precision = JxlColorCorrelation.CflFixedPointPrecision;

    // Quantizer::kGlobalScaleDenom.
    private const int GlobalScale = 1 << 16;

    // 1 / the raw table's denominator: a JPEG step of q is q / (8 * 255) of the sample range.
    private const float JpegScale = 255 * 8.0f;

    // JPEG DC runs from -1024 to 1023.
    private const int DcOffset = 1024;
    private const int DcCounts = 2048;

    // kNumOrders.
    private const int CoefficientOrders = 13;

    // The correlation factor a map holds as 0, among the 256 tried.
    private const int FactorOffset = 127;
    private const float ColorFactor = 84;

    // kZeroBiasDefault times the factor, a little less for better rounding.
    private const float ZeroThreshold = ColorFactor * 0.5f * 0.9999f;

    // What is held per block of a component beside its coefficients: its DC twice, the maps of strategies, quantiser and
    // sharpness and their copies, and what the tree learner keeps of all of them.
    private const int BytesPerBlock = 64;

    private readonly JxlVarDctState _state;
    private readonly JxlChromaSubsampling _subsampling;
    private readonly CancellationToken _cancellationToken;
    private readonly bool _gray;

    // The JPEG component of each channel.
    private readonly JxlJpegComponent[] _channels;

    // The steps, 64 per channel, transposed as the frame's blocks are.
    private readonly int[] _steps = new int[3 * 64];

    // Each step of the luma over the channel's, in fixed point.
    private readonly int[] _ratios = new int[3 * 64];

    // What a channel's DC is raised by: a picture without a colour transform has its samples from 0 up.
    private readonly int[] _dcOffsets = new int[3];
    private readonly int[][] _dcCounts = [new int[DcCounts], new int[DcCounts], new int[DcCounts]];

    private JxlJpegFrame(JxlJpegData jpeg, JxlVarDctState state, CancellationToken cancellationToken)
    {
        _state = state;
        _subsampling = state.Header.ChromaSubsampling;
        _cancellationToken = cancellationToken;
        _gray = jpeg.Components.Length == 1;
        int[] order = JpegXl.Jpeg.JxlJpegFrame.Order(state.Header.ColorTransform, _gray);
        _channels = Array.ConvertAll(order, component => jpeg.Components[component]);
        for (int c = 0; c < 3; c++)
        {
            int[] table = jpeg.Quant[_channels[c].QuantIndex].Values;
            for (int i = 0; i < 64; i++)
            {
                _steps[(c * 64) + ((i & 7) * 8) + (i >> 3)] = table[i];
            }

            if (state.Header.ColorTransform == JxlColorTransform.None)
            {
                _dcOffsets[c] = DcOffset / table[0];
            }
        }

        for (int i = 0; i < 3 * 64; i++)
        {
            _ratios[i] = (1 << Precision) * _steps[64 + (i & 63)] / _steps[i];
        }
    }

    // The buffer a group is tokenised in and the tables of the codes, whatever the size of the picture.
    public const int FixedBytes = 1 << 21;

    // The most the frame of components takes: the JPEG's coefficients, and while Fill turns those of one component after
    // the other into groups, twice as wide, both, the first component last.
    public static long Bytes(JxlJpegComponent[] components)
    {
        long held = components.Sum(Coefficients) * sizeof(short);
        long most = held;
        foreach (var component in components.Skip(1).Append(components[0]))
        {
            held += Coefficients(component) * sizeof(int);
            most = Math.Max(most, held);
            held -= Coefficients(component) * sizeof(short);
        }

        return most + (components.Sum(Coefficients) / 64 * BytesPerBlock);

        static long Coefficients(JxlJpegComponent component) => 64L * component.WidthInBlocks * component.HeightInBlocks;
    }

    // The tokens of a block: its count of non-zeros, then its coefficients up to the last that is not 0. The order the
    // frame gets puts the coefficients most often 0 last, so it takes about as many.
    public static int Tokens(ReadOnlySpan<short> block)
    {
        int last = block[1..].ContainsAnyExcept((short)0) ? 63 : 0;
        while (last > 0 && block[JxlJpegData.NaturalOrder[last]] == 0)
        {
            last--;
        }

        return last + 1;
    }

    public static JxlVarDctState Create(JxlJpegData jpeg, JxlVarDctState state, CancellationToken cancellationToken)
    {
        new JxlJpegFrame(jpeg, state, cancellationToken).Fill();
        return state;
    }

    private void Fill()
    {
        Array.Fill(_state.Strategy, (byte)(((int)JxlAcStrategyType.Dct << 1) | 1));
        Array.Fill(_state.QuantField, 1);
        _state.GlobalScale = GlobalScale;
        _state.QuantDc = 1;
        _state.QuantTables[(int)JxlAcStrategyType.Dct] = new JxlQuantEncoding(
            JxlQuantMode.Raw,
            RawTable: _steps,
            RawDenominator: 1.0f / JpegScale
        );
        _state.DcQuant = [DcStep(0), DcStep(1), DcStep(2)];

        bool correlated = !_gray && _subsampling.Is444;
        if (correlated)
        {
            FindCorrelation(0, _state.YToX);
            FindCorrelation(2, _state.YToB);
        }

        for (int c = 0; c < 3; c++)
        {
            int width = _state.XBlocks >> _subsampling.HShift(c);
            int height = _state.YBlocks >> _subsampling.VShift(c);
            _state.Dc[c] = new int[width * height];
            if (!_gray || c == 1)
            {
                FillDc(c, width, height);
            }
        }

        _state.BlockContexts = ChooseContexts();
        for (int group = 0; group < _state.Coefficients.Length; group++)
        {
            _state.Coefficients[group] = new int[3][];
        }

        // The luma last, because the chroma groups are built from it too; each component's own coefficients go when its
        // groups hold them.
        foreach (int c in (ReadOnlySpan<int>)[0, 2, 1])
        {
            bool empty = _gray && c != 1;
            int[] zeros = empty ? Group(0, c, false) : [];
            for (int group = 0; group < _state.Coefficients.Length; group++)
            {
                _state.Coefficients[group][c] = empty ? zeros : Group(group, c, correlated && c != 1);
            }

            if (!empty)
            {
                _channels[c].Coefficients = [];
            }
        }

        // SetDCQuant inverts the inverse, whose rounding the half floats of the header can show.
        float DcStep(int c) => 1.0f / (JpegScale / _steps[c * 64]);
    }

    // The factor of each tile that leaves the most coefficients of channel c zero, when it leaves over one more zero than
    // no factor does.
    private void FindCorrelation(int c, sbyte[] map)
    {
        short[] luma = _channels[1].Coefficients;
        short[] chroma = _channels[c].Coefficients;
        Span<int> zeros = stackalloc int[257];
        for (int tileY = 0; tileY < _state.TilesY; tileY++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            for (int tileX = 0; tileX < _state.TilesX; tileX++)
            {
                zeros.Clear();
                int x0 = tileX * JxlColorCorrelation.TileDimInBlocks;
                int x1 = Math.Min(_state.XBlocks, x0 + JxlColorCorrelation.TileDimInBlocks);
                int y0 = tileY * JxlColorCorrelation.TileDimInBlocks;
                int y1 = Math.Min(_state.YBlocks, y0 + JxlColorCorrelation.TileDimInBlocks);
                for (int y = y0; y < y1; y++)
                {
                    int start = y * _state.XBlocks * 64;
                    for (int i = start + (x0 * 64); i < start + (x1 * 64); i++)
                    {
                        // libjxl takes the ratio of the transposed position here, though not where it uses the factor.
                        if ((i & 63) != 0 && luma[i] != 0)
                        {
                            CountZeros(luma[i], chroma[i], _ratios[(c * 64) + (i & 63)], zeros);
                        }
                    }
                }

                int sum = 0;
                int most = 0;
                int best = 0;
                int unchanged = 0;
                for (int i = 0; i < 256; i++)
                {
                    sum += zeros[i];
                    if (sum > most)
                    {
                        most = sum;
                        best = i;
                    }

                    if (i == FactorOffset)
                    {
                        unchanged = sum;
                    }
                }

                map[(tileY * _state.TilesX) + tileX] = most > unchanged + 1 ? unchecked((sbyte)(best - FactorOffset)) : (sbyte)0;
            }
        }
    }

    // Adds the factors that make one chroma coefficient zero to the differences whose running sum counts them.
    private static void CountZeros(short luma, short chroma, int ratio, Span<int> zeros)
    {
        float share = unchecked(luma * ratio) * (1.0f / (1 << Precision));
        float size = MathF.Abs(share);
        if (size <= 1e-8f)
        {
            return;
        }

        // The quotients of a negative share are those of both signs turned; a branch on it would be a coin toss.
        float target = (ColorFactor * chroma) + (FactorOffset * share);
        target = BitConverter.Int32BitsToSingle(
            BitConverter.SingleToInt32Bits(target) ^ (BitConverter.SingleToInt32Bits(share) & int.MinValue)
        );
        float from = (target - ZeroThreshold) / size;
        float to = (target + ZeroThreshold) / size;
        from = Math.Max(from, 0);
        to = Math.Min(to, 255);
        if (from <= to)
        {
            zeros[(int)MathF.Ceiling(from)]++;
            zeros[(int)MathF.Floor(to + 1)]--;
        }
    }

    // libjxl multiplies by the step and divides by the one the header holds, which rounds back to the same integer for
    // the DC of 8-bit samples; the integer itself is right for every step and value.
    private void FillDc(int c, int width, int height)
    {
        short[] coefficients = _channels[c].Coefficients;
        int[] counts = _dcCounts[c];
        for (int i = 0; i < width * height; i++)
        {
            int dc = coefficients[i * 64] + _dcOffsets[c];
            _state.Dc[c][i] = dc;
            counts[(int)Math.Min((uint)(dc + DcOffset), DcCounts - 1)]++;
        }
    }

    // The blocks of channel c in a group, transposed, without their DC.
    private int[] Group(int group, int c, bool correlated)
    {
        int columns = (int)_state.Dimensions.XSizeGroups;
        int shiftX = _subsampling.HShift(c);
        int shiftY = _subsampling.VShift(c);
        int x0 = group % columns * GroupDimInBlocks;
        int y0 = group / columns * GroupDimInBlocks;
        int x1 = Math.Min(_state.XBlocks, x0 + GroupDimInBlocks) >> shiftX;
        int y1 = Math.Min(_state.YBlocks, y0 + GroupDimInBlocks) >> shiftY;
        x0 >>= shiftX;
        y0 >>= shiftY;
        int[] target = AllocationHook.Allocate<int>((x1 - x0) * (y1 - y0) * 64);
        if (_gray && c != 1)
        {
            return target;
        }

        var component = _channels[c];
        sbyte[] map = c == 0 ? _state.YToX : _state.YToB;
        int position = 0;
        for (int y = y0; y < y1; y++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            for (int x = x0; x < x1; x++, position += 64)
            {
                int source = ((y * component.WidthInBlocks) + x) * 64;
                var block = target.AsSpan(position, 64);
                Transpose(component.Coefficients.AsSpan(source, 64), block);
                if (correlated)
                {
                    int factor = map[((y >> 3) * _state.TilesX) + (x >> 3)];
                    if (factor != 0)
                    {
                        Decorrelate(
                            _channels[1].Coefficients.AsSpan(source, 64),
                            c,
                            JxlColorCorrelation.RatioJpeg(factor),
                            block
                        );
                    }
                }

                block[0] = 0;
            }
        }

        return target;
    }

    private static void Transpose(ReadOnlySpan<short> source, Span<int> target)
    {
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                target[(y * 8) + x] = source[(x * 8) + y];
            }
        }
    }

    // Takes the luma's share from a chroma block in the decoder's fixed point, wrapping as it does, so it adds the same.
    private void Decorrelate(ReadOnlySpan<short> luma, int c, int scale, Span<int> block)
    {
        const int Half = 1 << (Precision - 1);
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                int i = (y * 8) + x;
                unchecked
                {
                    int ratio = ((scale * _ratios[(c * 64) + i]) + Half) >> Precision;
                    block[i] -= ((luma[(x * 8) + y] * ratio) + Half) >> Precision;
                }
            }
        }
    }

    // Splits each channel's DC into up to three parts of about equal count, and gives the luma a context by the chroma
    // parts and the chroma one by the luma's.
    private JxlBlockContexts ChooseContexts()
    {
        int[][] thresholds = Array.ConvertAll(_dcCounts, Thresholds);
        int lumaParts = thresholds[1].Length + 1;
        int dcContexts = (thresholds[0].Length + 1) * lumaParts * (thresholds[2].Length + 1);
        var map = new byte[3 * CoefficientOrders * dcContexts];
        for (int i = 0; i < dcContexts; i++)
        {
            byte chroma = (byte)((dcContexts / lumaParts) + (i % lumaParts));
            map[i] = (byte)(i / lumaParts);
            map[(CoefficientOrders * dcContexts) + i] = chroma;
            map[(2 * CoefficientOrders * dcContexts) + i] = chroma;
        }

        return new JxlBlockContexts(thresholds, [], map, map.Max() + 1);
    }

    private static int[] Thresholds(int[] counts)
    {
        long total = counts.Sum(count => (long)count);
        if (total == 0)
        {
            return [];
        }

        int log2 = BitOperations.Log2((ulong)total) + (BitOperations.IsPow2(total) ? 0 : 1);
        int count = Math.Clamp((log2 - 12) / 2, 0, 2);
        var thresholds = new List<int>(count);
        long sum = 0;
        long cut = total / (count + 1);
        for (int i = 0; i < counts.Length; i++)
        {
            sum += counts[i];
            if (sum > cut)
            {
                thresholds.Add(i - DcOffset - 1);
                cut = total * (thresholds.Count + 1) / (count + 1);
            }
        }

        return [.. thresholds];
    }
}
