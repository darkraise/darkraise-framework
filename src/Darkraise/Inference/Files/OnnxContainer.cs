using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>
/// Reads the weights of an ONNX file and the few settings of its network that only the graph tells. The graph itself is not run.
/// </summary>
/// <remarks>
/// The exporter of PyTorch turns the matrix of a dense layer around and calls it <c>onnx::MatMul_</c> with a number. The product
/// that uses it is called after the layer, so the weight gets that name here: <c>/encoder/query/MatMul</c> makes it
/// <c>encoder.query.weight</c>.
/// </remarks>
internal sealed class OnnxContainer : MappedContainer
{
    private const string UnnamedPrefix = "onnx::";
    private const string QueryPath = "/self/query/";

    private const int FloatType = 1;
    private const int Int64Type = 7;
    private const int HalfType = 10;
    private const int BrainType = 16;

    private readonly Dictionary<string, WeightEntry> _weights = new(StringComparer.Ordinal);

    // The last number of each small list of whole numbers.
    private readonly Dictionary<string, long> _numbers = new(StringComparer.Ordinal);
    private readonly List<Node> _nodes = [];
    private readonly InferenceLimits _limits;
    private readonly CancellationToken _cancellationToken;
    private long _headerBytes;
    private int _items;
    private int _tensors;

    internal OnnxContainer(MappedFile file, InferenceLimits limits, CancellationToken cancellationToken)
        : base(file, limits)
    {
        if (file.Length > int.MaxValue)
            throw new UnsupportedFormatException(
                $"The ONNX model has {file.Length} bytes, which are more than the {int.MaxValue} that its format allows."
            );
        _limits = limits;
        _cancellationToken = cancellationToken;
        bool hasGraph = false;
        ProtobufReader model = new(file.Slice(0, (int)file.Length));
        while (model.ReadField())
        {
            if (model.Field != 7)
                continue;
            if (hasGraph)
                throw Damaged("it has two graphs");
            hasGraph = true;
            ReadOnlySpan<byte> graph = model.ReadBytes();
            ReadGraph(graph, model.Position - graph.Length);
        }

        if (!hasGraph)
            throw new MalformedFileException("The file is no ONNX model: it has no graph.");
        NameWeights();
        ReadSettings();
    }

    public override IReadOnlyDictionary<string, WeightEntry> Weights => _weights;

    /// <summary>What the layer norms add to the variance; null without one.</summary>
    internal float? Epsilon { get; private set; }

    /// <summary>The columns of one head of the attention; null when the graph does not tell them.</summary>
    internal int? HeadWidth { get; private set; }

    /// <summary>Whether a node with this operation is in the graph.</summary>
    internal bool Has(string operation) => _nodes.Exists(node => node.Operation == operation);

    private static MalformedFileException Damaged(string what) => new($"The ONNX model is damaged: {what}.");

    private void ReadGraph(ReadOnlySpan<byte> message, int start)
    {
        ProtobufReader graph = new(message);
        while (graph.ReadField())
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (graph.Field == 1)
            {
                ReadOnlySpan<byte> node = graph.ReadBytes();
                CountHeader(node.Length);
                CountItem();
                ReadNode(node);
            }
            else if (graph.Field == 5)
            {
                ReadOnlySpan<byte> tensor = graph.ReadBytes();
                ReadWeight(tensor, start + graph.Position - tensor.Length);
            }
        }
    }

    private void ReadNode(ReadOnlySpan<byte> message)
    {
        string name = "",
            operation = "";
        List<string> inputs = [];
        string? output = null;
        float? epsilon = null;
        long? number = null;
        ProtobufReader node = new(message);
        while (node.ReadField())
        {
            switch (node.Field)
            {
                case 1:
                    CountItem();
                    inputs.Add(ReadText(ref node));
                    break;
                case 2:
                    output ??= ReadText(ref node);
                    break;
                case 3:
                    name = ReadText(ref node);
                    break;
                case 4:
                    operation = ReadText(ref node);
                    break;
                case 5:
                    ReadAttribute(node.ReadBytes(), ref epsilon, ref number);
                    break;
            }
        }

        if (operation is "MatMulInteger" or "QLinearMatMul" or "QGemm" or "DequantizeLinear")
            throw new UnsupportedFormatException(
                $"The ONNX model has the operation {operation}, so its weights are quantized, which is not read. The file with 16 or 32 bits is needed."
            );
        if (operation == "Constant" && output is not null && number is { } value)
            _numbers.TryAdd(output, value);
        _nodes.Add(new Node(name, operation, inputs, output ?? "", epsilon));
    }

    private void ReadAttribute(ReadOnlySpan<byte> message, ref float? epsilon, ref long? number)
    {
        string name = "";
        float? real = null;
        ProtobufReader attribute = new(message);
        while (attribute.ReadField())
        {
            switch (attribute.Field)
            {
                case 1:
                    name = ReadText(ref attribute);
                    break;
                case 2:
                    real = attribute.ReadSingle();
                    break;
                case 5:
                    number = ReadTensor(attribute.ReadBytes()).LastNumber;
                    break;
            }
        }

        if (name == "epsilon")
            epsilon = real;
    }

    private void ReadWeight(ReadOnlySpan<byte> message, int start)
    {
        if (_tensors++ == _limits.MaxTensors)
            throw new InferenceLimitExceededException(
                $"The ONNX model has more weights and numbers than the {_limits.MaxTensors} that are allowed."
            );
        CountHeader(message.Length - DataLengthOf(message));
        Tensor tensor = ReadTensor(message);
        string what = $"the weight {FileCursor.Quote(tensor.Name)}";
        if (tensor.LastNumber is { } number)
            _numbers.TryAdd(tensor.Name, number);
        if (tensor.IsOutside)
            throw new UnsupportedFormatException($"In the ONNX model {what} lies in another file, which is not read.");
        TensorType? type = tensor.Type switch
        {
            FloatType => TensorType.F32,
            HalfType => TensorType.F16,
            BrainType => TensorType.BF16,
            _ => null,
        };
        // A number without dimensions belongs to the arithmetic of the graph, as does everything that is no fraction.
        if (type is not { } format || tensor.Shape.Count == 0)
            return;
        if (tensor.DataLength < 0)
            throw new UnsupportedFormatException(
                $"In the ONNX model {what} is written as a list of numbers, and only raw bytes are read."
            );
        long count = WeightEntry.CountOf([.. tensor.Shape]);
        if (count < 0 || tensor.DataLength != count * format.BlockBytes())
            throw Damaged(
                $"{what} has {tensor.DataLength} bytes, which is not its size of [{string.Join(", ", tensor.Shape)}] in {format}"
            );
        AddWeight(tensor.Name, new WeightEntry(format, tensor.Shape, start + tensor.DataStart, tensor.DataLength));
    }

    private static int DataLengthOf(ReadOnlySpan<byte> message)
    {
        int length = 0;
        ProtobufReader tensor = new(message);
        while (tensor.ReadField())
        {
            if (tensor.Field == 9)
                length = tensor.ReadBytes().Length;
        }

        return length;
    }

    private Tensor ReadTensor(ReadOnlySpan<byte> message)
    {
        string name = "";
        List<int> shape = [];
        int type = 0,
            dataStart = 0,
            dataLength = -1;
        long? last = null;
        bool isOutside = false;
        ReadOnlySpan<byte> data = default;
        ProtobufReader tensor = new(message);
        while (tensor.ReadField())
        {
            switch (tensor.Field)
            {
                case 1 when tensor.WireType == ProtobufWireType.Bytes:
                    ProtobufReader list = new(tensor.ReadBytes());
                    while (!list.AtEnd)
                        AddDimension((long)list.ReadRawVarint());
                    break;
                case 1:
                    AddDimension(tensor.ReadInt64());
                    break;
                case 2:
                    type = tensor.ReadInt32();
                    break;
                case 7 when tensor.WireType == ProtobufWireType.Bytes:
                    ProtobufReader numbers = new(tensor.ReadBytes());
                    while (!numbers.AtEnd)
                        last = (long)numbers.ReadRawVarint();
                    break;
                case 7:
                    last = tensor.ReadInt64();
                    break;
                case 8:
                    name = ReadText(ref tensor);
                    break;
                case 9:
                    data = tensor.ReadBytes();
                    dataStart = tensor.Position - data.Length;
                    dataLength = data.Length;
                    break;
                case 13:
                    isOutside = true;
                    break;
                case 14:
                    isOutside |= tensor.ReadInt32() != 0;
                    break;
            }
        }

        if (type != Int64Type)
            last = null;
        else if (data.Length >= sizeof(long))
            last = BinaryPrimitives.ReadInt64LittleEndian(data[^sizeof(long)..]);
        return new Tensor(name, type, shape, dataStart, dataLength, last, isOutside);

        void AddDimension(long dimension)
        {
            if (dimension is < 0 or > int.MaxValue || shape.Count == WeightEntry.MaxRank)
                throw Damaged("a weight has an impossible size");
            shape.Add((int)dimension);
        }
    }

    private string ReadText(ref ProtobufReader reader)
    {
        ReadOnlySpan<byte> text = reader.PeekBytes();
        if (text.Length > _limits.MaxStringBytes)
            throw new InferenceLimitExceededException(
                $"The ONNX model has a text of {text.Length} bytes, and {_limits.MaxStringBytes} are allowed."
            );
        return reader.ReadString();
    }

    // A node or an input of one takes two bytes in the file and far more in memory.
    private void CountItem()
    {
        if (_items++ == _limits.MaxMetadataItems)
            throw new InferenceLimitExceededException(
                $"The ONNX model has more nodes and inputs than the {_limits.MaxMetadataItems} that are allowed."
            );
    }

    private void CountHeader(int bytes)
    {
        _headerBytes += bytes;
        if (_headerBytes > _limits.MaxHeaderBytes)
            throw new InferenceLimitExceededException(
                $"The ONNX model has more than the {_limits.MaxHeaderBytes} bytes beside its weights that are allowed."
            );
    }

    private void AddWeight(string name, WeightEntry entry)
    {
        if (!_weights.TryAdd(name, entry))
            throw Damaged($"the weight {FileCursor.Quote(name)} is there twice");
    }

    private void NameWeights()
    {
        foreach (Node node in _nodes)
        {
            // The exporter stores equal weights once and gives the others their names with such nodes.
            if (node.Operation == "Identity" && node.Inputs is [var same] && _weights.TryGetValue(same, out WeightEntry? shared))
                AddWeight(node.Output, shared);
        }

        HashSet<string> named = new(StringComparer.Ordinal);
        foreach (Node node in _nodes)
        {
            if (
                node.Operation != "MatMul"
                || node.Inputs is not [_, var stored]
                || !stored.StartsWith(UnnamedPrefix, StringComparison.Ordinal)
                || !_weights.TryGetValue(stored, out WeightEntry? entry)
            )
                continue;
            if (entry.Shape is not [var columns, var rows])
                throw Damaged($"the weight {FileCursor.Quote(stored)} of a product is no matrix");
            string path = node.Name.Trim('/');
            int end = path.LastIndexOf('/');
            if (end < 0)
                continue;
            AddWeight(path[..end].Replace('/', '.') + ".weight", entry with { Shape = [rows, columns], IsTransposed = true });
            named.Add(stored);
        }

        foreach (string name in named)
            _weights.Remove(name);
    }

    private void ReadSettings()
    {
        Dictionary<string, Node> byOutput = new(StringComparer.Ordinal);
        foreach (Node node in _nodes)
            byOutput.TryAdd(node.Output, node);
        foreach (Node node in _nodes)
        {
            if (node.Operation == "LayerNormalization")
                Epsilon = Same(Epsilon, node.Epsilon ?? 1e-5f, "epsilon of its norms");
            if (
                node.Operation != "Reshape"
                || node.Inputs is not [var reshaped, var shape]
                || !reshaped.Contains(QueryPath, StringComparison.Ordinal)
            )
                continue;
            // The queries are cut into heads, and the last dimension of the new shape is the width of one.
            if (byOutput.GetValueOrDefault(shape) is { Operation: "Concat", Inputs: [.., var last] })
                shape = last;
            if (_numbers.TryGetValue(shape, out long width) && width is > 0 and <= int.MaxValue)
                HeadWidth = Same(HeadWidth, (int)width, "width of its heads");
        }

        static T Same<T>(T? known, T found, string what)
            where T : struct =>
            known is null || known.Value.Equals(found)
                ? found
                : throw new UnsupportedFormatException(
                    $"The layers of the ONNX model differ in the {what}, which is not supported."
                );
    }

    private sealed record Node(string Name, string Operation, IReadOnlyList<string> Inputs, string Output, float? Epsilon);

    /// <param name="Name">Its name.</param>
    /// <param name="Type">The number of its type.</param>
    /// <param name="Shape">Its dimensions.</param>
    /// <param name="DataStart">The place of its bytes in the message.</param>
    /// <param name="DataLength">How many there are, or -1 when it has none.</param>
    /// <param name="LastNumber">The last of its numbers when it is a list of whole ones.</param>
    /// <param name="IsOutside">Whether its bytes lie in another file.</param>
    private sealed record Tensor(
        string Name,
        int Type,
        IReadOnlyList<int> Shape,
        int DataStart,
        int DataLength,
        long? LastNumber,
        bool IsOutside
    );
}
