using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Ocr.Models;

namespace Darkraise.Ocr.Network;

/// <summary>The weights between the inputs and the outputs of a layer, with one more for each output that is always added.</summary>
internal sealed class WeightMatrix
{
    private const int BytesFlag = 1;
    private const int DoublesFlag = 128;

    private readonly int _columns;
    private readonly sbyte[]? _bytes;
    private readonly float[]? _floats;
    private readonly float[] _scales = [];

    internal WeightMatrix(ref ModelReader reader)
    {
        byte mode = reader.ReadByte();
        bool isBytes = (mode & BytesFlag) != 0,
            isDouble = (mode & DoublesFlag) != 0;
        int itemBytes =
            isBytes ? 1
            : isDouble ? 8
            : 4;
        (int rows, _columns) = (reader.ReadInt32(), reader.ReadInt32());
        if (rows is <= 0 or > ushort.MaxValue || _columns is <= 1 or > ushort.MaxValue)
            throw new MalformedFileException("The OCR model is damaged: a layer has no weights, or too many.");
        // What a place without a weight would hold.
        reader.Take(itemBytes);
        Outputs = rows;
        ReadOnlySpan<byte> weights = reader.Take((long)rows * _columns * itemBytes);
        if (!isBytes)
        {
            _floats = isDouble
                ? Array.ConvertAll(MemoryMarshal.Cast<byte, double>(weights).ToArray(), weight => (float)weight)
                : MemoryMarshal.Cast<byte, float>(weights).ToArray();
            return;
        }

        _bytes = MemoryMarshal.Cast<byte, sbyte>(weights).ToArray();
        int scales = reader.ReadCount(isDouble ? 8 : 4);
        // Some models have scales for outputs that were only added to fill a register.
        if (scales < rows)
            throw new MalformedFileException("The OCR model is damaged: a layer has too few scales.");
        _scales = new float[scales];
        foreach (ref float scale in _scales.AsSpan())
            scale = isDouble ? (float)(reader.ReadDouble() / sbyte.MaxValue) : reader.ReadSingle();
    }

    internal int Inputs => _columns - 1;

    internal int Outputs { get; }

    internal bool IsBytes => _bytes is not null;

    internal void Multiply(ReadOnlySpan<sbyte> input, Span<float> output)
    {
        input = input[..Inputs];
        for (int i = 0; i < Outputs; i++)
        {
            ReadOnlySpan<sbyte> row = _bytes.AsSpan(i * _columns, _columns);
            output[i] = (DotProduct.Of(input, row) + row[^1] * sbyte.MaxValue) * _scales[i];
        }
    }

    internal void Multiply(ReadOnlySpan<float> input, Span<float> output)
    {
        input = input[..Inputs];
        for (int i = 0; i < Outputs; i++)
        {
            ReadOnlySpan<float> row = _floats.AsSpan(i * _columns, _columns);
            output[i] = DotProduct.Of(input, row) + row[^1];
        }
    }

    /// <summary>Multiplies what is at a place of a map.</summary>
    internal void Multiply(FeatureMap input, int place, Span<float> output)
    {
        if (IsBytes)
            Multiply(input.Bytes(place), output);
        else
            Multiply(input.Floats(place), output);
    }
}
