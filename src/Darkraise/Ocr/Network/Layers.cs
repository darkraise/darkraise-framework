using Darkraise.Imaging;

namespace Darkraise.Ocr.Network;

/// <summary>A step of a network, after the classes of the same names in Tesseract 5.5.0.</summary>
internal abstract class Layer
{
    /// <summary>How many features it takes; 0 when any number will do.</summary>
    internal abstract int Inputs { get; }

    internal abstract int Outputs { get; }

    /// <summary>By how much the result is narrower than the picture.</summary>
    internal virtual int WidthDivisor => 1;

    internal abstract FeatureMap Run(FeatureMap input, Noise noise, CancellationToken cancellationToken);
}

/// <summary>Puts the features of all places around a place together.</summary>
internal sealed class Convolve(int inputs, int halfWidth, int halfHeight) : Layer
{
    internal override int Inputs => inputs;

    internal override int Outputs { get; } = checked(inputs * (2 * halfWidth + 1) * (2 * halfHeight + 1));

    internal override FeatureMap Run(FeatureMap input, Noise noise, CancellationToken cancellationToken)
    {
        var output = new FeatureMap(input.IsBytes, input.Height, input.Width, Outputs);
        int column = (2 * halfHeight + 1) * inputs;
        for (int y = 0; y < input.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < input.Width; x++)
            {
                int place = y * input.Width + x,
                    offset = 0;
                for (int dx = -halfWidth; dx <= halfWidth; dx++)
                {
                    if ((uint)(x + dx) >= (uint)input.Width)
                    {
                        noise.Fill(output, place, offset, column);
                        offset += column;
                        continue;
                    }

                    for (int dy = -halfHeight; dy <= halfHeight; dy++, offset += inputs)
                    {
                        if ((uint)(y + dy) >= (uint)input.Height)
                            noise.Fill(output, place, offset, inputs);
                        else
                            output.Copy(place, offset, input, place + dy * input.Width + dx);
                    }
                }
            }
        }

        return output;
    }
}

/// <summary>Makes the picture smaller: of each block the highest value of each feature stays.</summary>
internal sealed class MaxPool(int inputs, int width, int height) : Layer
{
    internal override int Inputs => inputs;

    internal override int Outputs => inputs;

    internal override int WidthDivisor => width;

    internal override FeatureMap Run(FeatureMap input, Noise noise, CancellationToken cancellationToken)
    {
        var output = new FeatureMap(input.IsBytes, input.Height / height, input.Width / width, inputs);
        for (int place = 0; place < output.Count; place++)
        {
            int first = place / output.Width * height * input.Width + place % output.Width * width;
            output.Copy(place, 0, input, first);
            for (int i = 1; i < width * height; i++)
            {
                int other = first + i / width * input.Width + i % width;
                if (input.IsBytes)
                    Keep(output.Bytes(place), input.Bytes(other));
                else
                    Keep(output.Floats(place), input.Floats(other));
            }
        }

        return output;
    }

    private static void Keep<T>(Span<T> highest, ReadOnlySpan<T> values)
        where T : IComparable<T>
    {
        for (int i = 0; i < highest.Length; i++)
        {
            if (highest[i].CompareTo(values[i]) < 0)
                highest[i] = values[i];
        }
    }
}

/// <summary>Makes the picture smaller: the features of each block are put together.</summary>
internal sealed class Reconfigure(int inputs, int width, int height) : Layer
{
    internal override int Inputs => inputs;

    internal override int Outputs { get; } = checked(inputs * width * height);

    internal override int WidthDivisor => width;

    internal override FeatureMap Run(FeatureMap input, Noise noise, CancellationToken cancellationToken)
    {
        var output = new FeatureMap(input.IsBytes, input.Height / height, input.Width / width, Outputs);
        for (int place = 0; place < output.Count; place++)
        {
            int first = place / output.Width * height * input.Width + place % output.Width * width;
            for (int i = 0; i < width * height; i++)
                output.Copy(place, i * inputs, input, first + i % height * input.Width + i / height);
        }

        return output;
    }
}

/// <summary>Turns the picture for the layer in it, and its result back.</summary>
internal sealed class Turn(Layer inner, TurnKind kind) : Layer
{
    internal override int Inputs => inner.Inputs;

    internal override int Outputs => inner.Outputs;

    internal override int WidthDivisor => inner.WidthDivisor;

    internal override FeatureMap Run(FeatureMap input, Noise noise, CancellationToken cancellationToken) =>
        Apply(inner.Run(Apply(input), noise, cancellationToken));

    private FeatureMap Apply(FeatureMap input)
    {
        bool isSwapped = kind == TurnKind.Transposed;
        var output = new FeatureMap(
            input.IsBytes,
            isSwapped ? input.Width : input.Height,
            isSwapped ? input.Height : input.Width,
            input.Features
        );
        for (int y = 0; y < input.Height; y++)
        {
            for (int x = 0; x < input.Width; x++)
            {
                int place = kind switch
                {
                    TurnKind.RightToLeft => y * input.Width + input.Width - 1 - x,
                    TurnKind.BottomUp => (input.Height - 1 - y) * input.Width + x,
                    _ => x * input.Height + y,
                };
                output.Copy(place, 0, input, y * input.Width + x);
            }
        }

        return output;
    }
}

internal enum TurnKind
{
    RightToLeft,
    BottomUp,
    Transposed,
}

/// <summary>Layers one after another.</summary>
internal sealed class Series(Layer[] layers) : Layer
{
    internal override int Inputs => layers[0].Inputs;

    internal override int Outputs => layers[^1].Outputs;

    internal override int WidthDivisor { get; } = layers.Aggregate(1, (all, layer) => checked(all * layer.WidthDivisor));

    internal override FeatureMap Run(FeatureMap input, Noise noise, CancellationToken cancellationToken)
    {
        foreach (Layer layer in layers)
            input = layer.Run(input, noise, cancellationToken);
        return input;
    }
}

/// <summary>Layers that all take the same, whose results are put together.</summary>
internal sealed class Parallel(Layer[] layers) : Layer
{
    internal override int Inputs => layers[0].Inputs;

    internal override int Outputs { get; } = layers.Aggregate(0, (all, layer) => checked(all + layer.Outputs));

    internal override int WidthDivisor => layers[0].WidthDivisor;

    internal override FeatureMap Run(FeatureMap input, Noise noise, CancellationToken cancellationToken)
    {
        FeatureMap? output = null;
        int offset = 0;
        foreach (Layer layer in layers)
        {
            FeatureMap result = layer.Run(input, noise, cancellationToken);
            if (output is not null && (output.Height, output.Width) != (result.Height, result.Width))
                throw new MalformedFileException("The OCR model is damaged: layers beside each other do not fit.");
            output ??= new FeatureMap(result.IsBytes, result.Height, result.Width, Outputs);
            for (int place = 0; place < output.Count; place++)
                output.Copy(place, offset, result, place);
            offset += layer.Outputs;
        }

        return output!;
    }
}

/// <summary>What a fully connected layer does with its sums.</summary>
internal enum ActivationKind
{
    Linear,
    Logistic,
    Tanh,
    Rectified,
    ClippedLogistic,
    ClippedTanh,
    Softmax,
}

/// <summary>A layer each of whose outputs depends on all features of the place.</summary>
internal sealed class FullyConnected(WeightMatrix weights, ActivationKind activation) : Layer
{
    internal override int Inputs => weights.Inputs;

    internal override int Outputs => weights.Outputs;

    internal override FeatureMap Run(FeatureMap input, Noise noise, CancellationToken cancellationToken)
    {
        // Bytes are too coarse for probabilities.
        var output = new FeatureMap(input.IsBytes && activation != ActivationKind.Softmax, input.Height, input.Width, Outputs);
        var line = new float[Outputs];
        for (int place = 0; place < input.Count; place++)
        {
            if (place % input.Width == 0)
                cancellationToken.ThrowIfCancellationRequested();
            weights.Multiply(input, place, line);
            switch (activation)
            {
                case ActivationKind.Logistic:
                    Activations.Logistic(line);
                    break;
                case ActivationKind.Tanh:
                    Activations.Tanh(line);
                    break;
                case ActivationKind.Rectified:
                    Activations.Clip(line, 0, float.MaxValue);
                    break;
                case ActivationKind.ClippedLogistic:
                    Activations.Clip(line, 0, 1);
                    break;
                case ActivationKind.ClippedTanh:
                    Activations.Clip(line, -1, 1);
                    break;
                case ActivationKind.Softmax:
                    Activations.Softmax(line);
                    break;
            }

            output.Write(place, 0, line);
        }

        return output;
    }
}
