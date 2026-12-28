using Darkraise.Imaging;
using Darkraise.Ocr.Models;

namespace Darkraise.Ocr.Network;

/// <summary>What a network makes of a line: for each place along it, how likely each label is.</summary>
/// <param name="Labels">The likelihoods.</param>
/// <param name="Scale">How many pixels of the line a place stands for.</param>
internal readonly record struct LineLabels(FeatureMap Labels, float Scale);

/// <summary>The network of a model, after <c>LSTMRecognizer</c> of Tesseract 5.5.0.</summary>
internal sealed class LineNetwork
{
    /// <summary>Below it, a line may be light on dark, and is read so too.</summary>
    internal const float DefaultInvertThreshold = 0.7f;

    private const int MaxFreeHeight = 48;
    private const int MaxWidth = 1 << 16;
    private const int BytesFlag = 1;
    private const int CodesFlag = 64;

    private readonly Layer _network;
    private readonly bool _isBytes;
    private readonly int _height;
    private readonly int _seed;

    internal LineNetwork(ReadOnlySpan<byte> part)
    {
        var reader = new ModelReader(part);
        var layers = new LayerReader();
        _network = layers.Read(ref reader);
        (_height, _isBytes) = (layers.Height, layers.IsBytes == true);
        // How the network was described, and how long it learned.
        _ = reader.ReadText();
        int flags = reader.ReadInt32();
        reader.Take(4);
        _seed = reader.ReadInt32();
        NullLabel = reader.ReadInt32();
        if ((flags & CodesFlag) == 0)
            throw new UnsupportedFormatException("The OCR model is of a trial version of Tesseract 4.");
        if ((flags & BytesFlag) != 0 != _isBytes || (uint)NullLabel >= (uint)LabelCount || _network.Inputs != 1)
            throw new MalformedFileException("The OCR model is damaged: its network does not fit the rest.");
    }

    /// <summary>The label that says that there is no character, or none beyond the last one.</summary>
    internal int NullLabel { get; }

    internal int LabelCount => _network.Outputs;

    /// <summary>Reads a line; null when it is too small to have any text.</summary>
    /// <param name="line">The line, dark on light.</param>
    /// <param name="invertThreshold">When the mean likelihood is below it, the line is read light on dark too; 0 never.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal LineLabels? Run(LineImage line, float invertThreshold, CancellationToken cancellationToken)
    {
        int height = _height == 0 ? Math.Min(line.Height, MaxFreeHeight) : _height;
        float factor = (float)height / line.Height;
        if (factor * line.Width > MaxWidth)
            throw new ImageLimitExceededException("The line is longer than any text is.");
        LineImage scaled = LineScaler.Scale(line, factor);
        int divisor = _network.WidthDivisor;
        if (scaled.Width < divisor || scaled.Height < divisor)
            return null;
        FeatureMap labels = Run(scaled, cancellationToken);
        if (invertThreshold > 0 && FindLikelihood(labels) is var likelihood && likelihood < invertThreshold)
        {
            FeatureMap inverted = Run(scaled.Invert(), cancellationToken);
            if (FindLikelihood(inverted) > likelihood)
                labels = inverted;
        }

        return new LineLabels(labels, divisor / factor);
    }

    /// <summary>Turns a line into what the network takes: the ink is about -1, and the paper about 1.</summary>
    internal static FeatureMap ToFeatures(LineImage line, int height, bool isBytes)
    {
        (float black, float white) = FindInk(line);
        float contrast = (white - black) / 2;
        if (contrast <= 0)
            contrast = 1;
        var values = new float[256];
        for (int i = 0; i < values.Length; i++)
            values[i] = (i - black) / contrast - 1;
        var map = new FeatureMap(isBytes, height, line.Width, 1);
        for (int place = 0; place < Math.Min(line.Pixels.Length, map.Count); place++)
        {
            float value = values[line.Pixels[place]];
            if (isBytes)
                map.Bytes(place)[0] = FeatureMap.ToByte(value * (sbyte.MaxValue + 1));
            else
                map.Floats(place)[0] = value;
        }

        return map;
    }

    private FeatureMap Run(LineImage line, CancellationToken cancellationToken)
    {
        FeatureMap labels = _network.Run(
            ToFeatures(line, _height == 0 ? line.Height : _height, _isBytes),
            new NetworkRun(_seed, line.Width, cancellationToken)
        );
        if (labels.IsBytes || labels.Height != 1)
            throw new MalformedFileException("The OCR model is damaged: it does not end in the labels of a line.");
        return labels;
    }

    // The darkness of the ink and the paper, from the darkest and lightest places along the middle of the line.
    private static (float Black, float White) FindInk(LineImage line)
    {
        int[] darkest = new int[256],
            lightest = new int[256];
        int dark = 0,
            light = 0;
        ReadOnlySpan<byte> row = line.Row(line.Height / 2);
        for (int x = 1; x + 1 < row.Length; x++)
        {
            byte before = row[x - 1],
                own = row[x],
                after = row[x + 1];
            if ((own < before && own <= after) || (own <= before && own < after))
            {
                darkest[own]++;
                dark++;
            }

            if ((own > before && own >= after) || (own >= before && own > after))
            {
                lightest[own]++;
                light++;
            }
        }

        if (dark == 0)
            darkest[0] = dark = 1;
        if (light == 0)
            lightest[255] = light = 1;
        return ((float)FindQuantile(darkest, dark * 0.25), (float)FindQuantile(lightest, light * 0.75));
    }

    private static double FindQuantile(int[] counts, double target)
    {
        target = Math.Max(target, 1);
        int sum = 0,
            index = 0;
        while (index < counts.Length && sum < target)
            sum += counts[index++];
        return index - (sum - target) / counts[index - 1];
    }

    // The mean of the best labels where there are characters.
    private float FindLikelihood(FeatureMap labels)
    {
        double sum = 0;
        int count = 0;
        for (int place = 0; place < labels.Count; place++)
        {
            ReadOnlySpan<float> line = labels.Floats(place);
            int best = 0;
            for (int i = 1; i < line.Length; i++)
            {
                if (line[i] > line[best])
                    best = i;
            }

            if (best == NullLabel)
                continue;
            sum += (int)(sbyte.MaxValue * line[best]);
            count++;
        }

        return count == 0 ? 0 : (float)(sum / count) / sbyte.MaxValue;
    }
}
