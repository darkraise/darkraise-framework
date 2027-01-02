using System.Buffers.Binary;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Quantization;

namespace Darkraise.Tests.Inference.Cpu;

/// <summary>A weight of a test: its bytes as a file has them, and what they mean.</summary>
internal sealed class TestWeight : IWeightSource
{
    private readonly byte[] _rows;

    private TestWeight(WeightRequest request, byte[] rows, float[] scales, float[] numbers)
    {
        Request = request;
        _rows = rows;
        Scales = scales;
        Numbers = numbers;
    }

    internal WeightRequest Request { get; }

    internal float[] Scales { get; }

    /// <summary>The numbers; for 8-bit rows the bytes, not divided by the scales.</summary>
    internal float[] Numbers { get; }

    internal static TestWeight Random(string name, TensorType type, int rows, int columns, Random random)
    {
        int count = rows * columns;
        float[] numbers = new float[count];
        if (type.BlockColumns() > 1)
        {
            byte[] blocks = RandomBlocks(type, count / type.BlockColumns(), random);
            BlockCodec.Read(type, blocks, numbers);
            return new TestWeight(new(name, type, rows, columns), blocks, [], numbers);
        }

        float[] scales = [];
        using MemoryStream bytes = new();
        using BinaryWriter writer = new(bytes);
        if (type == TensorType.I8Row)
            scales = [.. Enumerable.Range(0, rows).Select(_ => 20 + 200 * random.NextSingle())];
        for (int i = 0; i < count; i++)
        {
            float number = random.NextSingle() * 2 - 1;
            switch (type)
            {
                case TensorType.F32:
                    writer.Write(number);
                    break;
                case TensorType.F16:
                    writer.Write((Half)number);
                    number = (float)(Half)number;
                    break;
                case TensorType.BF16:
                    ushort upper = (ushort)(BitConverter.SingleToUInt32Bits(number) >> 16);
                    writer.Write(upper);
                    number = BitConverter.UInt32BitsToSingle((uint)upper << 16);
                    break;
                case TensorType.I8Row:
                    sbyte value = (sbyte)random.Next(-127, 128);
                    writer.Write(value);
                    number = value;
                    break;
                default:
                    throw new NotSupportedException();
            }

            numbers[i] = number;
        }

        writer.Flush();
        return new TestWeight(new(name, type, rows, columns), bytes.ToArray(), scales, numbers);
    }

    /// <summary>Blocks of any bytes, but with scales that give numbers of about -1 to 1.</summary>
    internal static byte[] RandomBlocks(TensorType type, int count, Random random)
    {
        int blockBytes = type.BlockBytes();
        byte[] blocks = new byte[count * blockBytes];
        random.NextBytes(blocks);
        for (int i = 0; i < blocks.Length; i += blockBytes)
        {
            Span<byte> block = blocks.AsSpan(i, blockBytes);
            switch (type)
            {
                case TensorType.Q4_0:
                    Write(block, 1f / 8);
                    break;
                case TensorType.Q5_0:
                    Write(block, 1f / 16);
                    break;
                case TensorType.Q5_1:
                    Write(block, 1f / 31);
                    Write(block[2..], 1);
                    break;
                case TensorType.Q8_0:
                    Write(block, 1f / 128);
                    break;
                case TensorType.Q4_K or TensorType.Q5_K:
                    Write(block, type == TensorType.Q4_K ? 2f / 63 / 15 : 2f / 63 / 31);
                    Write(block[2..], 1f / 63);
                    break;
                default:
                    Write(block[^2..], 1f / 128 / 32);
                    break;
            }
        }

        return blocks;

        void Write(Span<byte> place, float most) =>
            BinaryPrimitives.WriteHalfLittleEndian(place, (Half)(most * (random.NextSingle() * 2 - 1)));
    }

    internal static TestWeight Stored(string name, TensorType type, int columns, byte[] rows) =>
        new(new(name, type, rows.Length / (int)type.RowBytes(columns), columns), rows, [], []);

    internal static TestWeight Bytes(string name, int columns, sbyte[] rows, float[] scales) =>
        new(new(name, TensorType.I8Row, scales.Length, columns), [.. rows.Select(b => (byte)b)], scales, []);

    /// <summary>The numbers that 8-bit rows stand for, so that plain loops do not round what they are multiplied with.</summary>
    internal TestWeight Divided() =>
        Request.Type == TensorType.I8Row
            ? new(Request, _rows, [], [.. Numbers.Select((number, i) => number / Scales[i / Request.Columns])])
            : this;

    public void ReadRows(int firstRow, Span<byte> rows)
    {
        int rowBytes = (int)Request.Type.RowBytes(Request.Columns);
        _rows.AsSpan(firstRow * rowBytes, rows.Length).CopyTo(rows);
    }

    public void ReadScales(int firstRow, Span<float> scales) => Scales.AsSpan(firstRow, scales.Length).CopyTo(scales);
}

/// <summary>Does what a graph says with plain loops, one number at a time and mostly in F64.</summary>
internal sealed class PlainMachine
{
    private readonly Dictionary<GraphValue, float[]> _values = [];
    private readonly Dictionary<GraphValue, int[]> _numbers = [];

    internal Dictionary<string, TestWeight> Weights { get; } = [];

    /// <summary>Whether rows go through 8 bits before they are multiplied with a weight in blocks.</summary>
    internal bool RoundsForBlocks { get; init; } = true;

    internal Dictionary<string, float[]> States { get; } = [];

    internal void Set(GraphValue input, float[] numbers) => _values[input] = numbers;

    internal void Set(GraphValue input, int[] numbers) => _numbers[input] = numbers;

    internal int[] Integers(GraphValue input) => _numbers[input];

    internal float[] Read(GraphValue value) =>
        value.Kind switch
        {
            GraphValueKind.Constant => value.Data.ToArray(),
            GraphValueKind.Weight => Weights[value.Name].Numbers,
            GraphValueKind.State => States[value.Name],
            _ => _values[value],
        };

    internal void Run(ComputeGraph graph)
    {
        foreach (GraphNode node in graph.Nodes)
        {
            float[] result = Make(node);
            if (node.Result is not null)
                _values[node.Result] = result;
        }
    }

    private float[] Make(GraphNode node) =>
        node switch
        {
            GetRows get => Make(get),
            Product product => Make(product),
            AddNormalize normalize => Make(normalize),
            Normalize normalize => Make(normalize),
            Multiply multiply => [.. Read(multiply.A).Zip(Read(multiply.B), (a, b) => a * b)],
            Unary unary => [.. Read(unary.X).Select(x => (float)Apply(unary.Kind, x))],
            Rotate rotate => Make(rotate),
            Add add => [.. Read(add.A).Zip(Read(add.B), (a, b) => a + b)],
            Slice slice =>
            [
                .. Read(slice.X)
                    .Where((_, i) => i % slice.X.Columns >= slice.Start && i % slice.X.Columns < slice.Start + slice.Columns),
            ],
            SelectRows select => [.. _numbers[select.Indexes].SelectMany(row => Row(select.X, row))],
            SelectLargest select => [.. Read(select.X).Chunk(select.X.Columns).SelectMany(row => Make(select, row))],
            StoreRows store => Make(store),
            Convolve convolve => Make(convolve),
            DeltaRule rule => Make(rule),
            Attention attention => Make(attention),
            _ => throw new NotSupportedException(),
        };

    private float[] Row(GraphValue value, int row) => Read(value)[(row * value.Columns)..((row + 1) * value.Columns)];

    private static float[] Make(SelectLargest node, float[] row)
    {
        (float Number, int Column)[] others =
        [
            .. row.Select((number, column) => (number, column)).Skip(node.Kept).OrderByDescending(other => other.number),
        ];
        double rest = others.Skip(node.Count).Sum(other => Math.Exp(other.Number));
        return
        [
            .. row[..node.Kept],
            .. others[..node.Count].Select(other => other.Number),
            (float)Math.Log(rest),
            .. others[..node.Count].Select(other => (float)other.Column),
        ];
    }

    private float[] Make(GetRows node)
    {
        float[] scales = node.Weight.Kind == GraphValueKind.Weight ? Weights[node.Weight.Name].Scales : [];
        return
        [
            .. _numbers[node.Ids]
                .SelectMany(id =>
                    id < 0
                        ? new float[node.Weight.Columns]
                        : Row(node.Weight, id).Select(w => (scales.Length > 0 ? w / scales[id] : w) * node.Scale)
                ),
        ];
    }

    private float[] Make(Product node)
    {
        float[] x = Read(node.X),
            w = Read(node.Weight);
        float[]? bias = node.Bias is null ? null : Read(node.Bias);
        float[] scales = Weights[node.Weight.Name].Scales;
        int inputs = node.Weight.Columns,
            outputs = node.Weight.Rows,
            rows = x.Length / inputs;
        if (RoundsForBlocks && node.Weight.Type.BlockColumns() > 1)
            x = [.. x.Chunk(inputs).SelectMany(row => row.Chunk(256)).SelectMany(Quantized)];
        float[] result = new float[rows * outputs];
        for (int r = 0; r < rows; r++)
        {
            float scale = ScaleOf(x.AsSpan(r * inputs, inputs));
            for (int o = 0; o < outputs; o++)
            {
                double y;
                if (scales.Length > 0)
                {
                    int sum = 0;
                    for (int i = 0; i < inputs; i++)
                        sum += Quantize(x[r * inputs + i], scale) * (int)w[o * inputs + i];

                    y = (double)sum / scale / scales[o];
                }
                else
                {
                    y = 0;
                    for (int i = 0; i < inputs; i++)
                        y += (double)x[r * inputs + i] * w[o * inputs + i];
                }

                y += bias is null ? 0 : bias[o];
                result[r * outputs + o] = (float)(
                    node.Activation switch
                    {
                        Activation.Relu => Math.Max(y, 0),
                        Activation.Swish => Apply(UnaryKind.Swish, y),
                        Activation.Gelu => Apply(UnaryKind.Gelu, y),
                        Activation.GeluTanh => Apply(UnaryKind.GeluTanh, y),
                        Activation.Sigmoid => Apply(UnaryKind.Sigmoid, y),
                        _ => y,
                    }
                );
            }
        }

        return result;
    }

    private static float ScaleOf(ReadOnlySpan<float> numbers)
    {
        float largest = 0;
        foreach (float number in numbers)
            largest = Math.Max(largest, Math.Abs(number));
        return largest == 0 ? 1 : 127 / largest;
    }

    private static int Quantize(float number, float scale) =>
        (int)Math.Round(number * scale + 128, MidpointRounding.ToEven) - 128;

    // What is left of the numbers of a block that has gone through 8 bits.
    private static float[] Quantized(float[] block)
    {
        float scale = ScaleOf(block);
        return [.. block.Select(number => (float)(Quantize(number, scale) / (double)scale))];
    }

    private static double Apply(UnaryKind kind, double x) =>
        kind switch
        {
            UnaryKind.Swish => x / (1 + Math.Exp(-x)),
            UnaryKind.Gelu => x * (1 + Erf(x / Math.Sqrt(2))) / 2,
            UnaryKind.GeluTanh => x / 2 * (1 + Math.Tanh(Math.Sqrt(2 / Math.PI) * (x + 0.044715 * x * x * x))),
            UnaryKind.Sigmoid => 1 / (1 + Math.Exp(-x)),
            _ => Math.Tanh(x),
        };

    private float[] Make(Normalize node)
    {
        float[] weight = Read(node.Weight);
        return
        [
            .. Read(node.X)
                .Chunk(node.Width)
                .SelectMany(part =>
                {
                    double root = Math.Sqrt(part.Average(v => (double)v * v) + node.Epsilon);
                    return part.Select((v, i) => (float)(v / root * weight[i]));
                }),
        ];
    }

    private float[] Make(Rotate node)
    {
        float[] x = Read(node.X),
            frequencies = Read(node.Frequencies);
        int[] positions = _numbers[node.Positions];
        int half = node.TurnedWidth / 2;
        float[] result = [.. x];
        for (int i = 0; i < x.Length; i++)
        {
            int column = i % node.HeadWidth;
            if (column >= node.TurnedWidth)
                continue;
            int pair = column % half,
                other = column < half ? i + half : i - half;
            double angle = positions[i / node.X.Columns] * frequencies[pair];
            double turned = x[i] * Math.Cos(angle) + (other > i ? -1 : 1) * x[other] * Math.Sin(angle);
            result[i] = (float)(turned * node.Magnitude);
        }

        return result;
    }

    // The power series, which is exact enough where the rest is not 1 anyway.
    private static double Erf(double x)
    {
        if (Math.Abs(x) > 5)
            return Math.Sign(x);
        double term = x,
            sum = x;
        for (int n = 1; n < 120; n++)
        {
            term *= -x * x / n;
            sum += term / (2 * n + 1);
        }

        return sum * 2 / Math.Sqrt(Math.PI);
    }

    private float[] Make(AddNormalize node)
    {
        int columns = node.X.Columns;
        float[] gamma = Read(node.Gamma),
            beta = Read(node.Beta);
        double[] sums = [.. Read(node.X).Zip(Read(node.Y), (a, b) => (double)a + b)];
        return
        [
            .. sums.Chunk(columns)
                .SelectMany(row =>
                {
                    double mean = row.Average();
                    double deviation = Math.Sqrt(row.Average(v => (v - mean) * (v - mean)) + node.Epsilon);
                    return row.Select((v, i) => (float)((v - mean) / deviation * gamma[i] + beta[i]));
                }),
        ];
    }

    private float[] Make(StoreRows node)
    {
        float[] state = States[node.State.Name];
        int[] targets = _numbers[node.Targets];
        for (int i = 0; i < targets.Length; i++)
        {
            float[] row = Row(node.X, i);
            for (int c = 0; c < row.Length; c++)
                state[targets[i] * row.Length + c] = node.State.Type == TensorType.F16 ? (float)(Half)row[c] : row[c];
        }

        return [];
    }

    private float[] Make(Convolve node)
    {
        float[] x = Read(node.X),
            weight = Read(node.Weight),
            state = States[node.State.Name];
        int columns = node.X.Columns,
            taps = node.Weight.Columns,
            cell = (taps - 1) * columns;
        float[] result = new float[x.Length];
        foreach (int[] run in _numbers[node.Runs].Chunk(4))
        {
            float[] rows =
            [
                .. run[2] < 0 ? new float[cell] : state[(run[2] * cell)..((run[2] + 1) * cell)],
                .. x[(run[0] * columns)..((run[0] + run[1]) * columns)],
            ];
            for (int i = 0; i < run[1] * columns; i++)
                result[run[0] * columns + i] = (float)
                    Enumerable.Range(0, taps).Sum(j => (double)weight[i % columns * taps + j] * rows[i + j * columns]);
            rows[^cell..].CopyTo(state, run[3] * cell);
        }

        return result;
    }

    private float[] Make(DeltaRule node)
    {
        float[] q = Read(node.Q),
            k = Read(node.K),
            v = Read(node.V),
            write = Read(node.Write),
            decay = Read(node.Decay),
            rates = Read(node.Rates),
            state = States[node.State.Name];
        int width = node.Width,
            heads = node.ValueHeads;
        float[] result = new float[v.Length];
        double[,] matrix = new double[width, width];
        foreach (int[] run in _numbers[node.Runs].Chunk(4))
        {
            for (int head = 0; head < heads; head++)
            {
                int keyHead = node.Sharing == HeadSharing.Alternating ? head % node.KeyHeads : head * node.KeyHeads / heads;
                for (int i = 0; i < width * width; i++)
                    matrix[i / width, i % width] = run[2] < 0 ? 0 : state[(run[2] * heads + head) * width * width + i];
                for (int row = run[0]; row < run[0] + run[1]; row++)
                {
                    int key = (row * node.KeyHeads + keyHead) * width,
                        value = (row * heads + head) * width,
                        place = row * heads + head;
                    double factor = Math.Exp(rates[head] * Math.Log(1 + Math.Exp(decay[place])));
                    for (int c = 0; c < width; c++)
                    {
                        double predicted = 0,
                            answer = 0;
                        for (int i = 0; i < width; i++)
                            predicted += (matrix[i, c] *= factor) * k[key + i];
                        for (int i = 0; i < width; i++)
                            answer += (matrix[i, c] += k[key + i] * write[place] * (v[value + c] - predicted)) * q[key + i];
                        result[value + c] = (float)answer;
                    }
                }

                for (int i = 0; i < width * width; i++)
                    state[(run[3] * heads + head) * width * width + i] = (float)matrix[i / width, i % width];
            }
        }

        return result;
    }

    private float[] Make(Attention node)
    {
        float[] queries = Read(node.Q),
            keys = Read(node.Keys),
            values = Read(node.Values);
        int[] ranges = _numbers[node.Ranges];
        int[]? table = node.Table is null ? null : _numbers[node.Table];
        int width = node.HeadWidth,
            keyColumns = node.Keys.Columns;
        float[] result = new float[queries.Length];
        for (int r = 0; r < ranges.Length / 2; r++)
        {
            int[] rows = [.. Enumerable.Range(ranges[2 * r], ranges[2 * r + 1]).Select(j => table is null ? j : table[j])];
            for (int h = 0; h < node.Heads; h++)
            {
                int query = r * node.Q.Columns + h * width,
                    column = h * node.KeyValueHeads / node.Heads * width;
                double[] scores =
                [
                    .. rows.Select(k =>
                        Enumerable.Range(0, width).Sum(i => (double)queries[query + i] * keys[k * keyColumns + column + i])
                        * node.Scale
                    ),
                ];
                double largest = scores.Max();
                double[] weights = [.. scores.Select(s => Math.Exp(s - largest))];
                for (int i = 0; i < width; i++)
                    result[query + i] = (float)(
                        rows.Select((k, j) => weights[j] * values[k * keyColumns + column + i]).Sum() / weights.Sum()
                    );
            }
        }

        return result;
    }
}
