using Darkraise.Imaging;
using Darkraise.Ocr.Models;

namespace Darkraise.Ocr.Network;

/// <summary>Reads the layers of a network, after <c>Network::CreateFromFile</c> of Tesseract 5.5.0.</summary>
internal ref struct LayerReader
{
    private const int MaxDepth = 32;
    private const int MaxFeatures = ushort.MaxValue;
    private const int RatesFlag = 64;

    private static readonly string[] s_names =
    [
        "Invalid",
        "Input",
        "Convolve",
        "Maxpool",
        "Parallel",
        "Replicated",
        "ParBidiLSTM",
        "DepParUDLSTM",
        "Par2dLSTM",
        "Series",
        "Reconfig",
        "RTLReversed",
        "TTBReversed",
        "XYTranspose",
        "LSTM",
        "SummLSTM",
        "Logistic",
        "LinLogistic",
        "LinTanh",
        "Tanh",
        "Relu",
        "Linear",
        "Softmax",
    ];

    /// <summary>Whether the weights are bytes; null before the first weights.</summary>
    internal bool? IsBytes { get; private set; }

    // Whether the probabilities were read, which are floats and no other layer takes.
    private bool _isAtEnd;

    /// <summary>The height of the lines that the network takes; 0 when any will do.</summary>
    internal int Height { get; private set; }

    /// <summary>Reads a network, which begins with its input and ends with probabilities.</summary>
    internal Layer Read(ref ModelReader reader)
    {
        Layer? network = Read(ref reader, 0);
        if (network is null || Height < 0)
            throw Damaged("it has no layers");
        return network;
    }

    // Null for the input, which does nothing here.
    private Layer? Read(ref ModelReader reader, int depth)
    {
        if (depth > MaxDepth)
            throw Damaged("its layers are too deep");
        if (_isAtEnd)
            throw Damaged("something follows its probabilities");
        int type = reader.ReadByte();
        string name =
            type == 0 ? reader.ReadText()
            : type < s_names.Length ? s_names[type]
            : "";
        reader.Take(2);
        int flags = reader.ReadInt32(),
            inputs = reader.ReadInt32();
        // How many outputs and weights there are says each layer itself.
        reader.Take(8);
        _ = reader.ReadText();
        if (inputs is < 0 or > MaxFeatures)
            throw Damaged("a layer has too many inputs");
        Layer? layer;
        switch (name)
        {
            case "Input":
                ReadInput(ref reader);
                return null;
            case "Convolve":
                (int halfWidth, int halfHeight) = (reader.ReadInt32(), reader.ReadInt32());
                if (halfWidth is < 0 or > MaxFeatures || halfHeight is < 0 or > MaxFeatures)
                    throw Damaged("a layer looks too far");
                if ((2.0 * halfWidth + 1) * (2.0 * halfHeight + 1) * inputs > MaxFeatures)
                    throw Damaged("a layer looks too far");
                layer = new Convolve(inputs, halfWidth, halfHeight);
                break;
            case "Maxpool":
            case "Reconfig":
                (int width, int height) = (reader.ReadInt32(), reader.ReadInt32());
                if (
                    width is <= 0 or > MaxFeatures
                    || height is <= 0 or > MaxFeatures
                    || (double)width * height * inputs > MaxFeatures
                )
                    throw Damaged("a layer takes too much together");
                layer = name == "Maxpool" ? new MaxPool(inputs, width, height) : new Reconfigure(inputs, width, height);
                break;
            case "Series":
            case "Parallel":
            case "Replicated":
            case "ParBidiLSTM":
            case "DepParUDLSTM":
                return ReadPlumbing(ref reader, name == "Series", (flags & RatesFlag) != 0, depth);
            case "RTLReversed":
            case "TTBReversed":
            case "XYTranspose":
                // It holds one layer, and is written like those that hold several.
                Layer inner = ReadPlumbing(ref reader, true, (flags & RatesFlag) != 0, depth);
                return new Turn(
                    inner,
                    name switch
                    {
                        "RTLReversed" => TurnKind.RightToLeft,
                        "TTBReversed" => TurnKind.BottomUp,
                        _ => TurnKind.Transposed,
                    }
                );
            case "LSTM":
            case "SummLSTM":
                layer = ReadLstm(ref reader, inputs, name == "SummLSTM");
                break;
            default:
                ActivationKind activation = FindActivation(name);
                _isAtEnd = activation == ActivationKind.Softmax;
                if (_isAtEnd && depth > 1)
                    throw Damaged("its probabilities are not at the end");
                layer = new FullyConnected(ReadWeights(ref reader), activation);
                break;
        }

        if (layer.Inputs != inputs || inputs == 0)
            throw Damaged("a layer does not take what it says");
        return layer;
    }

    private void ReadInput(ref ModelReader reader)
    {
        (int batch, int height, int width, int depth) = (
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32()
        );
        reader.Take(4);
        if (batch is < 0 or > 1 || width != 0 || height is < 0 or 1 or > 1024 || depth != 1)
            throw new UnsupportedFormatException("The OCR model does not take grey lines, which others do.");
        Height = height;
    }

    private Layer ReadPlumbing(ref ModelReader reader, bool isSeries, bool hasRates, int depth)
    {
        int count = reader.ReadCount(1);
        var layers = new List<Layer>();
        for (int i = 0; i < count; i++)
        {
            if (Read(ref reader, depth + 1) is { } layer)
                layers.Add(layer);
            else if (depth != 0 || i != 0)
                throw Damaged("its input is not at the start");
        }

        if (hasRates)
            reader.Take(4L * reader.ReadCount(4));
        if (layers.Count == 0)
            throw Damaged("a layer has nothing in it");
        for (int i = 1; i < layers.Count; i++)
        {
            if (layers[i].Inputs != (isSeries ? layers[i - 1].Outputs : layers[0].Inputs))
                throw Damaged("its layers do not fit together");
        }

        if (_isAtEnd && !isSeries)
            throw Damaged("its probabilities are beside another layer");
        Layer all = isSeries ? new Series([.. layers]) : new Parallel([.. layers]);
        if (all.Outputs > MaxFeatures || all.WidthDivisor > MaxFeatures)
            throw Damaged("it has too many features");
        return all;
    }

    private Lstm ReadLstm(ref ModelReader reader, int inputs, bool isSummary)
    {
        int all = reader.ReadInt32();
        var gates = new WeightMatrix[4];
        for (int i = 0; i < gates.Length; i++)
        {
            gates[i] = ReadWeights(ref reader);
            if (gates[i].Inputs != all || gates[i].Outputs != gates[0].Outputs)
                throw Damaged("the gates of a layer do not fit together");
            if (all != inputs + gates[0].Outputs)
                throw new UnsupportedFormatException("The OCR model has a layer in two dimensions, which is not supported.");
        }

        return new Lstm(inputs, gates, isSummary);
    }

    private WeightMatrix ReadWeights(ref ModelReader reader)
    {
        var weights = new WeightMatrix(ref reader);
        if (weights.IsBytes != (IsBytes ??= weights.IsBytes))
            throw Damaged("its weights are of two kinds");
        return weights;
    }

    private static ActivationKind FindActivation(string name) =>
        name switch
        {
            "Logistic" => ActivationKind.Logistic,
            "LinLogistic" => ActivationKind.ClippedLogistic,
            "LinTanh" => ActivationKind.ClippedTanh,
            "Tanh" => ActivationKind.Tanh,
            "Relu" => ActivationKind.Rectified,
            "Linear" => ActivationKind.Linear,
            "Softmax" => ActivationKind.Softmax,
            _ => throw new UnsupportedFormatException("The OCR model has a kind of layer that is not supported."),
        };

    private static MalformedFileException Damaged(string reason) => new($"The OCR model is damaged: {reason}.");
}
