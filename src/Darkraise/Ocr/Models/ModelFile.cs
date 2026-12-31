using Darkraise.Imaging;

namespace Darkraise.Ocr.Models;

/// <summary>What a part of a model holds, by its place in the file.</summary>
internal enum ModelPart
{
    Config = 0,
    Network = 17,
    PunctuationWords = 18,
    Words = 19,
    NumberWords = 20,
    Characters = 21,
    Codes = 22,
    Version = 23,
}

/// <summary>The parts of a <c>.traineddata</c> file, after <c>TessdataManager</c> of Tesseract 5.5.0.</summary>
internal sealed class ModelFile
{
    private const int MaxParts = 1000;

    private readonly ReadOnlyMemory<byte> _file;
    private readonly (int Start, int Length)[] _parts;

    internal ModelFile(ReadOnlyMemory<byte> file)
    {
        _file = file;
        var reader = new ModelReader(file.Span);
        int count = reader.ReadInt32();
        if (count is <= 0 or > MaxParts)
            throw new UnsupportedFormatException("The file is no model of Tesseract 4 or 5.");
        var starts = new long[count];
        foreach (ref long start in starts.AsSpan())
            start = reader.ReadInt64();
        _parts = new (int, int)[count];
        long end = file.Length;
        for (int i = count - 1; i >= 0; i--)
        {
            if (starts[i] == -1)
                continue;
            if (starts[i] < 4 + 8L * count || starts[i] > end)
                throw new MalformedFileException("The OCR model is damaged: its parts are not where it says.");
            _parts[i] = ((int)starts[i], (int)(end - starts[i]));
            end = starts[i];
        }
    }

    /// <summary>The bytes of a part; empty when the model does not have it.</summary>
    internal ReadOnlySpan<byte> this[ModelPart part] =>
        (int)part < _parts.Length ? _file.Span.Slice(_parts[(int)part].Start, _parts[(int)part].Length) : default;
}
