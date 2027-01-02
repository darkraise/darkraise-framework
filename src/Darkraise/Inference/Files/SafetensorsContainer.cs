using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>
/// Reads safetensors files, the format of Hugging Face, in one file or in several with an index. Tensors of whole numbers that
/// are no weights, such as <c>position_ids</c>, are checked and left out.
/// </summary>
internal sealed class SafetensorsContainer : MappedContainer
{
    private const int MaxHeaderBytes = 100_000_000;
    private const string Notes = "__metadata__";

    private readonly Dictionary<string, WeightEntry> _weights = new(StringComparer.Ordinal);

    /// <param name="files">The file, or all that an index names, in its order.</param>
    /// <param name="places">The number of its file for each weight, from the index; null for a file without one.</param>
    /// <param name="limits">The sizes that are allowed.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal SafetensorsContainer(
        IReadOnlyList<MappedFile> files,
        IReadOnlyDictionary<string, int>? places,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
        : base(files, limits)
    {
        if (places is null && files.Count != 1)
            throw new ArgumentException("Several files need an index.", nameof(places));
        HashSet<string> missing = new(places?.Keys ?? [], StringComparer.Ordinal);
        for (int i = 0; i < files.Count; i++)
        {
            FileCursor cursor = new(files[i], 0, KindOf("safetensors file", i), limits.MaxHeaderBytes);
            foreach ((string name, WeightEntry? entry) in ReadFile(cursor, StartOf(i), limits, cancellationToken))
            {
                if (places is not null && (!places.TryGetValue(name, out int place) || place != i))
                    continue;
                missing.Remove(name);
                if (entry is not null)
                    _weights.Add(name, entry);
            }
        }

        if (missing.Count > 0)
            throw new MalformedFileException(
                $"The model is damaged: the weight {FileCursor.Quote(missing.First())} is not in the file that {SafetensorsIndex.FileName} names."
            );
    }

    /// <summary>The weights. No two names share one.</summary>
    public override IReadOnlyDictionary<string, WeightEntry> Weights => _weights;

    // All tensors of a file, null for those that are left out.
    private static Dictionary<string, WeightEntry?> ReadFile(
        FileCursor cursor,
        long start,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        const string what = "its header";
        ulong length = cursor.ReadUInt64(what);
        if (length > MaxHeaderBytes)
            throw cursor.Damaged($"{what} has {length} bytes, and {MaxHeaderBytes} are the most");
        ReadOnlySpan<byte> json = cursor.Read((int)length, what);
        if (!json.StartsWith("{"u8))
            throw cursor.Damaged($"{what} is no JSON object");
        List<Tensor> tensors;
        try
        {
            tensors = ReadHeader(cursor, json, limits, cancellationToken);
        }
        // The last one is for a text with half of a surrogate pair.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw cursor.Damaged($"{what} is no JSON data: {e.Message.TrimEnd('.')}", e);
        }

        Dictionary<string, WeightEntry?> entries = new(tensors.Count, StringComparer.Ordinal);
        tensors.Sort((a, b) => (a.Begin, a.End).CompareTo((b.Begin, b.End)));
        long end = 0;
        foreach (Tensor tensor in tensors)
        {
            if (tensor.Begin != end)
                throw cursor.Damaged(
                    $"the weight {FileCursor.Quote(tensor.Name)} begins at byte {tensor.Begin}, and the one before it ends at {end}"
                );
            end = tensor.End;
            WeightEntry? entry = tensor.Type is { } type
                ? new WeightEntry(type, tensor.Shape, start + cursor.Position + tensor.Begin, tensor.End - tensor.Begin)
                : null;
            if (!entries.TryAdd(tensor.Name, entry))
                throw cursor.Damaged($"the weight {FileCursor.Quote(tensor.Name)} is there twice");
        }

        if (end != cursor.Left)
            throw cursor.Damaged($"its weights end at byte {end}, and {cursor.Left} bytes follow its header");
        return entries;
    }

    private static List<Tensor> ReadHeader(
        FileCursor cursor,
        ReadOnlySpan<byte> json,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        List<Tensor> tensors = [];
        bool hasNotes = false;
        Utf8JsonReader reader = new(json);
        reader.Read();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = reader.GetString()!;
            reader.Read();
            if (name == Notes)
            {
                if (hasNotes)
                    throw cursor.Damaged($"{Notes} is there twice");
                hasNotes = true;
                PassNotes(cursor, ref reader);
                continue;
            }

            if (tensors.Count == limits.MaxTensors)
                throw new InferenceLimitExceededException(
                    $"The safetensors file has more weights than the {limits.MaxTensors} that are allowed."
                );
            tensors.Add(ReadTensor(cursor, ref reader, name));
        }

        // Fails on anything but spaces.
        reader.Read();
        return tensors;
    }

    private static void PassNotes(FileCursor cursor, ref Utf8JsonReader reader)
    {
        bool isMap = reader.TokenType == JsonTokenType.StartObject;
        while (isMap && reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            isMap = reader.Read() && reader.TokenType == JsonTokenType.String;
        if (!isMap)
            throw cursor.Damaged($"{Notes} is no map of texts");
    }

    private static Tensor ReadTensor(FileCursor cursor, ref Utf8JsonReader reader, string name)
    {
        string what = $"the weight {FileCursor.Quote(name)}";
        if (reader.TokenType != JsonTokenType.StartObject)
            throw cursor.Damaged($"{what} is not described by a JSON object");
        string? type = null;
        List<long>? shape = null,
            offsets = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool isType = reader.ValueTextEquals("dtype"u8),
                isShape = reader.ValueTextEquals("shape"u8),
                isOffsets = reader.ValueTextEquals("data_offsets"u8);
            reader.Read();
            if ((isType && type is not null) || (isShape && shape is not null) || (isOffsets && offsets is not null))
                throw cursor.Damaged($"{what} is described twice");
            if (isType)
                type =
                    reader.TokenType == JsonTokenType.String ? reader.GetString() : throw cursor.Damaged($"{what} has no type");
            else if (isShape)
                shape = ReadNumbers(cursor, ref reader, what);
            else if (isOffsets)
                offsets = ReadNumbers(cursor, ref reader, what);
            else
                reader.Skip();
        }

        if (type is null || shape is null || offsets is not [long begin, long end])
            throw cursor.Damaged($"{what} needs a type, a shape and two offsets");
        (TensorType? read, int size) = TypeOf(type, name);
        if (shape.Exists(dimension => dimension > int.MaxValue))
            throw cursor.Damaged($"{what} has a dimension of {shape.Max()}");
        int[] dimensions = [.. shape.Select(dimension => (int)dimension)];
        long count = WeightEntry.CountOf(dimensions);
        if (count < 0 || end < begin || end - begin != count * size)
            throw cursor.Damaged(
                $"{what} lies from byte {begin} to {end}, which is not what {type} [{string.Join(", ", dimensions)}] has"
            );
        return new Tensor(name, read, dimensions, begin, end);
    }

    // The numbers of a shape or of a place, which are at most as many as a weight has dimensions.
    private static List<long> ReadNumbers(FileCursor cursor, ref Utf8JsonReader reader, string what)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
            throw cursor.Damaged($"{what} has no list of numbers for its shape or its place");
        List<long> numbers = [];
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt64(out long number) || number < 0)
                throw cursor.Damaged($"{what} has something else than whole numbers from zero up in its shape or its place");
            if (numbers.Count == WeightEntry.MaxRank)
                throw cursor.Damaged($"{what} has more than {WeightEntry.MaxRank} dimensions");
            numbers.Add(number);
        }

        return numbers;
    }

    private static (TensorType? Type, int Size) TypeOf(string type, string name)
    {
        (TensorType? Type, int Size) known = type switch
        {
            "F32" => (TensorType.F32, 4),
            "F16" => (TensorType.F16, 2),
            "BF16" => (TensorType.BF16, 2),
            "I32" => (TensorType.I32, 4),
            "BOOL" or "I8" or "U8" => (null, 1),
            "I16" or "U16" => (null, 2),
            "U32" => (null, 4),
            "I64" or "U64" => (null, 8),
            _ => (null, 0),
        };
        // Whole numbers under such a name are weights in a form that only the program that made them knows.
        return known.Size > 0 && (known.Type is not null || !name.EndsWith("weight", StringComparison.Ordinal))
            ? known
            : throw new UnsupportedFormatException(
                $"The safetensors file has weights of the type {FileCursor.Quote(type)} ({FileCursor.Quote(name)}), which are not read."
            );
    }

    /// <param name="Name">Its name.</param>
    /// <param name="Type">Null for one that is left out.</param>
    /// <param name="Shape">Its dimensions.</param>
    /// <param name="Begin">Its first byte behind the header.</param>
    /// <param name="End">The byte behind its last one.</param>
    private sealed record Tensor(string Name, TensorType? Type, int[] Shape, long Begin, long End);
}
