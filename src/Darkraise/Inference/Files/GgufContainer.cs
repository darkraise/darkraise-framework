using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>
/// Reads GGUF files of the versions 2 and 3, the format of llama.cpp, in one file or split into parts. The dimensions of a
/// weight are given in the order of PyTorch, which is the reverse of the file's.
/// </summary>
internal sealed class GgufContainer : MappedContainer
{
    private const int MaxRank = 4;
    private const int MaxNameBytes = 64;
    private const uint DefaultAlignment = 32;
    private const int QuantizationVersion = 2;

    // An empty name with its length, a rank, a type and an offset.
    private const int SmallestWeight = 24;

    private readonly Dictionary<string, WeightEntry> _weights = new(StringComparer.Ordinal);

    /// <param name="files">The file, or all parts in their order.</param>
    /// <param name="limits">The sizes that are allowed.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal GgufContainer(IReadOnlyList<MappedFile> files, InferenceLimits limits, CancellationToken cancellationToken)
        : base(files, limits)
    {
        ArgumentOutOfRangeException.ThrowIfZero(files.Count);
        GgufMetadata? first = null;
        for (int i = 0; i < files.Count; i++)
        {
            string kind = KindOf("GGUF file", i);
            FileCursor cursor = new(files[i], 0, kind, limits.MaxHeaderBytes);
            (ulong weights, ulong items) = ReadStart(cursor, kind);
            GgufMetadata metadata = new(files[i], cursor, items, kind, limits, cancellationToken);
            RequirePart(cursor, metadata, i, files.Count);
            first ??= metadata;
            ReadWeights(cursor, metadata, weights, StartOf(i), kind, limits, cancellationToken);
        }

        Metadata = first!;
        // The parts after the first one say nothing about the model.
        if (
            Metadata.Number("general.quantization_version") is { } version and not QuantizationVersion
            && _weights.Values.Any(weight => weight.Type.BlockColumns() > 1)
        )
            throw new UnsupportedFormatException(
                $"The GGUF model has blocks of the version {version}, and only {QuantizationVersion} is read."
            );
        if (files.Count > 1 && Metadata.Number("split.tensors.count") != _weights.Count)
            throw new MalformedFileException(
                $"The GGUF model is damaged: its {files.Count} files have {_weights.Count} weights together, which is not what the first one says."
            );
    }

    /// <summary>The weights. No two names share one.</summary>
    public override IReadOnlyDictionary<string, WeightEntry> Weights => _weights;

    /// <summary>The settings of the model and its tokenizer, from the first file.</summary>
    internal GgufMetadata Metadata { get; }

    private static (ulong Weights, ulong Items) ReadStart(FileCursor cursor, string kind)
    {
        if (!cursor.Read(4, "the start").SequenceEqual("GGUF"u8))
            throw cursor.Damaged("it does not begin with GGUF");
        uint version = cursor.ReadUInt32("the version");
        if (version is not (2 or 3))
            throw new UnsupportedFormatException(
                version != 0 && (version & 0xFFFF) == 0
                    ? $"The {kind} is in big-endian order, which is not read."
                    : $"The {kind} has the version {version}, and only 2 and 3 are read."
            );
        return (cursor.ReadUInt64("the number of weights"), cursor.ReadUInt64("the number of its items"));
    }

    private static void RequirePart(FileCursor cursor, GgufMetadata metadata, int part, int parts)
    {
        double? count = metadata.Number("split.count");
        if (parts == 1)
        {
            if (count > 1)
                throw new UnsupportedFormatException(
                    $"The GGUF file is one of {count} parts of a model. All of them have to lie in one folder, with names that end like -00001-of-{count:00000}.gguf."
                );
            return;
        }

        double? number = metadata.Number("split.no");
        if (count is null || number is null)
            throw cursor.Damaged("it does not say which part it is");
        if (count != parts || number != part)
            throw cursor.Damaged($"it is the part {number + 1} of {count} by its metadata");
    }

    private void ReadWeights(
        FileCursor cursor,
        GgufMetadata metadata,
        ulong count,
        long start,
        string kind,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (count > (ulong)(cursor.Left / SmallestWeight))
            throw cursor.Damaged($"it says that it has {count} weights, and {cursor.Left} bytes are left");
        if ((ulong)_weights.Count + count > (ulong)limits.MaxTensors)
            throw new InferenceLimitExceededException(
                $"The {kind} has {count} weights, and {limits.MaxTensors} are allowed for a model."
            );
        long alignment = ReadAlignment(cursor, metadata);
        List<(string Name, WeightEntry Entry)> weights = new((int)count);
        for (ulong i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            weights.Add(ReadWeight(cursor, kind));
        }

        long data = cursor.Position + ((alignment - (cursor.Position % alignment)) % alignment),
            available = cursor.Position + cursor.Left - data;
        foreach ((string name, WeightEntry entry) in weights)
        {
            string what = $"the weight {FileCursor.Quote(name)}";
            if (entry.Offset % alignment != 0)
                throw cursor.Damaged($"{what} is at byte {entry.Offset}, which is no multiple of {alignment}");
            if (entry.Offset > available || entry.Length > available - entry.Offset)
                throw cursor.Damaged($"{what} goes over the end of the file");
            if (!_weights.TryAdd(name, entry with { Offset = start + data + entry.Offset }))
                throw cursor.Damaged($"{what} is there twice");
        }

        weights.Sort((a, b) => (a.Entry.Offset, a.Entry.Length).CompareTo((b.Entry.Offset, b.Entry.Length)));
        long end = 0;
        foreach ((string name, WeightEntry entry) in weights)
        {
            if (entry.Offset < end)
                throw cursor.Damaged($"the weight {FileCursor.Quote(name)} lies on the bytes of another");
            end = entry.Offset + entry.Length;
        }
    }

    private static long ReadAlignment(FileCursor cursor, GgufMetadata metadata)
    {
        double alignment = metadata.Number("general.alignment") ?? DefaultAlignment;
        return
            alignment is >= 1 and <= uint.MaxValue && Math.Floor(alignment) == alignment && BitOperations.IsPow2((long)alignment)
            ? (long)alignment
            : throw cursor.Damaged($"its weights are aligned to {alignment}, which is no power of two");
    }

    // The offset of the entry is that of the file, which counts from the first weight.
    private static (string Name, WeightEntry Entry) ReadWeight(FileCursor cursor, string kind)
    {
        string name = GgufMetadata.ReadName(cursor, MaxNameBytes, "the name of a weight");
        string what = $"the weight {FileCursor.Quote(name)}";
        uint rank = cursor.ReadUInt32(what);
        if (rank > MaxRank)
            throw cursor.Damaged($"{what} has {rank} dimensions, and {MaxRank} are the most");
        int[] shape = new int[rank];
        for (int i = shape.Length - 1; i >= 0; i--)
        {
            ulong dimension = cursor.ReadUInt64(what);
            shape[i] =
                dimension <= int.MaxValue ? (int)dimension : throw cursor.Damaged($"{what} has a dimension of {dimension}");
        }

        TensorType type = TypeOf(cursor.ReadUInt32(what), what, kind);
        long count = WeightEntry.CountOf(shape);
        if (count < 0)
            throw cursor.Damaged($"{what} has an impossible size");
        int columns = shape is [.., int last] ? last : 1,
            block = type.BlockColumns();
        if (columns % block != 0)
            throw cursor.Damaged($"{what} is {type} with rows of {columns}, which is no multiple of {block}");
        ulong offset = cursor.ReadUInt64(what);
        if (offset > long.MaxValue)
            throw cursor.Damaged($"{what} goes over the end of the file");
        return (name, new WeightEntry(type, shape, (long)offset, count / block * type.BlockBytes()));
    }

    private static TensorType TypeOf(uint number, string what, string kind) =>
        number switch
        {
            0 => TensorType.F32,
            1 => TensorType.F16,
            2 => TensorType.Q4_0,
            6 => TensorType.Q5_0,
            7 => TensorType.Q5_1,
            8 => TensorType.Q8_0,
            12 => TensorType.Q4_K,
            13 => TensorType.Q5_K,
            14 => TensorType.Q6_K,
            26 => TensorType.I32,
            30 => TensorType.BF16,
            _ => throw new UnsupportedFormatException(
                NameOf(number) is { } name
                    ? $"In the {kind} {what} has the type {name}, which is not read."
                    : $"In the {kind} {what} has the unknown type {number}."
            ),
        };

    // The types that exist and are not read.
    private static string? NameOf(uint number) =>
        number switch
        {
            3 => "Q4_1",
            9 => "Q8_1",
            10 => "Q2_K",
            11 => "Q3_K",
            15 => "Q8_K",
            16 => "IQ2_XXS",
            17 => "IQ2_XS",
            18 => "IQ3_XXS",
            19 => "IQ1_S",
            20 => "IQ4_NL",
            21 => "IQ3_S",
            22 => "IQ2_S",
            23 => "IQ4_XS",
            24 => "I8",
            25 => "I16",
            27 => "I64",
            28 => "F64",
            29 => "IQ1_M",
            34 => "TQ1_0",
            35 => "TQ2_0",
            39 => "MXFP4",
            40 => "NVFP4",
            41 => "Q1_0",
            42 => "Q2_0",
            43 => "F8_E4M3",
            _ => null,
        };
}
