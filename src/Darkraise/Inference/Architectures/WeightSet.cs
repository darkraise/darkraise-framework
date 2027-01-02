using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.Inference.Quantization;

namespace Darkraise.Inference.Architectures;

internal enum WeightUse
{
    /// <summary>The matrix of a product, or a table of tokens, which can be 8-bit rows.</summary>
    Matrix,

    /// <summary>One row, such as a bias.</summary>
    Vector,

    /// <summary>A table of positions, which is computed when the file has none.</summary>
    Positions,

    /// <summary>A small table of rows that were learned. It stays F32, and the file can have it with a dimension of 1 within.</summary>
    Table,

    /// <summary>The same with a row for each channel, of which a file has no more and no fewer.</summary>
    Convolution,
}

/// <summary>A weight that a network has.</summary>
/// <param name="Name">The engine's name for it.</param>
/// <param name="Use">What it is for.</param>
/// <param name="Rows">Its rows.</param>
/// <param name="Columns">Its columns.</param>
internal readonly record struct WeightNeed(string Name, WeightUse Use, int Rows, int Columns);

/// <summary>What becomes of the matrices of a file when they are loaded.</summary>
internal enum WeightForm
{
    AsStored,

    /// <summary>Rows of 16 and 32 bits become 8-bit rows.</summary>
    Bytes,

    /// <summary>
    /// Rows of 16 and 32 bits become 8-bit numbers in blocks, which are more exact, or 8-bit rows when they are no whole blocks.
    /// </summary>
    Blocks,

    /// <summary>8-bit rows become F32, for comparisons without their rounding.</summary>
    Floats,
}

/// <summary>The weights of a network in the form that a backend loads.</summary>
internal sealed class WeightSet
{
    /// <summary>The columns of the output's product.</summary>
    internal const string Output = "output.weight";

    /// <summary>What is added to them.</summary>
    internal const string OutputBias = "output.bias";

    private readonly Dictionary<string, WeightRequest> _requests = new(StringComparer.Ordinal);
    private readonly List<(WeightRequest Request, IWeightSource Source)> _sources = [];

    /// <param name="container">The file.</param>
    /// <param name="names">Its names.</param>
    /// <param name="needs">What the network has.</param>
    /// <param name="form">What becomes of the matrices.</param>
    /// <param name="outputTokens">The tokens whose logits are computed, in this order; null for all rows.</param>
    /// <exception cref="FileFormatException">A weight is missing, or has another size or type than the network needs.</exception>
    internal WeightSet(
        IWeightContainer container,
        NameMap names,
        IReadOnlyList<WeightNeed> needs,
        WeightForm form,
        IReadOnlyList<int>? outputTokens
    ) => Add(container, names, needs, form, outputTokens);

    /// <summary>Adds the weights of another file, whose names in the network are others than those before.</summary>
    /// <inheritdoc cref="WeightSet(IWeightContainer, NameMap, IReadOnlyList{WeightNeed}, WeightForm, IReadOnlyList{int}?)"/>
    internal void Add(
        IWeightContainer container,
        NameMap names,
        IReadOnlyList<WeightNeed> needs,
        WeightForm form,
        IReadOnlyList<int>? outputTokens = null
    )
    {
        // Names that a file ties to one weight are loaded once.
        Dictionary<string, WeightRequest> known = new(StringComparer.Ordinal);
        foreach (WeightNeed need in needs)
        {
            IReadOnlyList<int>? chosen = need.Name is Output or OutputBias ? outputTokens : names.RowsOf(need.Name)?.Rows;
            WeightEntry[] parts = FindParts(container, names, need);
            string places = string.Join(
                ' ',
                parts
                    .Select(part => part.Offset.ToString(CultureInfo.InvariantCulture))
                    .Append(chosen is null ? need.Use.ToString() : need.Name)
            );
            if (known.TryGetValue(places, out WeightRequest shared) && shared.Rows == need.Rows && shared.Columns == need.Columns)
            {
                _requests.Add(need.Name, shared);
                continue;
            }

            (WeightRequest request, IWeightSource source) = Convert(container, names, need, parts, form, chosen);
            known.TryAdd(places, request);
            _requests.Add(need.Name, request);
            _sources.Add((request, source));
        }
    }

    /// <summary>What a graph asks for, by the engine's name. Two names can have the same request.</summary>
    internal IReadOnlyDictionary<string, WeightRequest> Requests => _requests;

    /// <summary>Everything that is loaded, each once. The sources live as long as the file is open.</summary>
    internal IReadOnlyList<(WeightRequest Request, IWeightSource Source)> Sources => _sources;

    private static WeightEntry[] FindParts(IWeightContainer container, NameMap names, WeightNeed need)
    {
        string[] stored = names.Find(need.Name);
        if (need.Use == WeightUse.Positions && !container.Weights.ContainsKey(stored[0]))
            return [];
        WeightEntry[] parts = Array.ConvertAll(stored, name =>
            container.Weights.TryGetValue(name, out WeightEntry? entry)
                ? entry
                : throw new MalformedFileException($"The model has no weight '{name}'.")
        );
        long rows = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            IReadOnlyList<int> shape =
                parts[i].Shape is [int first, 1, int last] && need.Use is WeightUse.Table or WeightUse.Convolution
                    ? [first, last]
                    : parts[i].Shape;
            bool isFlat = need.Use == WeightUse.Vector && (shape.Count == 1 || shape is [1, _]);
            if ((need.Use != WeightUse.Vector && shape.Count != 2) || (need.Use == WeightUse.Vector && !isFlat))
                throw WrongShape(stored[i], shape, need);
            if (parts[i].Type == TensorType.I32)
                throw new UnsupportedFormatException(
                    $"The weight '{stored[i]}' of the model is {parts[i].Type}, which is not supported."
                );
            if (parts[i].Type != parts[0].Type)
                throw new UnsupportedFormatException(
                    $"The weights '{stored[0]}' and '{stored[i]}' have the types {parts[0].Type} and {parts[i].Type}, which are not joined."
                );
            rows += isFlat ? shape[^1] : shape[0];
            if (!isFlat && shape[1] != need.Columns)
                throw WrongShape(stored[i], shape, need);
        }

        // A longer table is cut.
        bool fits = need.Use switch
        {
            WeightUse.Vector => rows == need.Columns,
            WeightUse.Positions or WeightUse.Table => rows >= need.Rows,
            _ => rows == (names.RowsOf(need.Name)?.Stored ?? need.Rows),
        };
        if (!fits)
            throw WrongShape(stored[0], parts[0].Shape, need);
        return parts;
    }

    private static MalformedFileException WrongShape(string name, IReadOnlyList<int> shape, WeightNeed need) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The weight '{name}' of the model is [{string.Join(", ", shape)}], but '{need.Name}' of its network has {need.Rows} x {need.Columns}."
            )
        );

    private static (WeightRequest Request, IWeightSource Source) Convert(
        IWeightContainer container,
        NameMap names,
        WeightNeed need,
        WeightEntry[] parts,
        WeightForm form,
        IReadOnlyList<int>? chosen
    )
    {
        WeightRequest asFloats = new(need.Name, TensorType.F32, chosen?.Count ?? need.Rows, need.Columns);
        if (parts.Length == 0)
            return (asFloats, NumberRows.Positions(need.Rows, need.Columns));
        TensorType type = parts[0].Type;
        if (need.Use == WeightUse.Vector)
        {
            float[] numbers = ReadVector(container, need, parts);
            if (names.NumbersOf(need.Name) is { } convert)
                numbers = Array.ConvertAll(numbers, number => convert(number));

            if (chosen is not null)
                numbers = [.. chosen.Select(token => numbers[token])];
            return (new WeightRequest(need.Name, TensorType.F32, 1, numbers.Length), new NumberRows(numbers, numbers.Length));
        }

        WeightRequest request = asFloats with { Type = type };
        IWeightSource source = new StoredRows(container, parts, type, need.Columns);
        if (chosen is not null)
            source = new ChosenRows(source, chosen, checked((int)type.RowBytes(need.Columns)));
        if (
            need.Use is WeightUse.Positions or WeightUse.Table or WeightUse.Convolution
                ? type != TensorType.F32
                : form == WeightForm.Floats && type == TensorType.I8Row
        )
            return (asFloats, new WideRows(source, type, need.Columns));
        if (need.Use == WeightUse.Matrix && form == WeightForm.Blocks && BlockQuantizer.CanQuantize(request))
        {
            BlockQuantizer blocks = new(request, source);
            return (blocks.Request, blocks);
        }

        if (need.Use == WeightUse.Matrix && form is WeightForm.Bytes or WeightForm.Blocks && FloatRows.CanRead(type))
        {
            RowQuantizer quantizer = new(request, source);
            return (quantizer.Request, quantizer);
        }

        return (request, source);
    }

    private static float[] ReadVector(IWeightContainer container, WeightNeed need, WeightEntry[] parts)
    {
        float[] numbers = new float[need.Columns];
        int start = 0;
        foreach (WeightEntry part in parts)
        {
            if (!FloatRows.CanRead(part.Type))
                throw new UnsupportedFormatException(
                    $"The weight '{need.Name}' of the model is {part.Type}, which is not supported."
                );
            int count = part.Shape[^1];
            FloatRows.Read(part.Type, container.Slice(part, 0, checked((int)part.Length)), numbers.AsSpan(start, count));
            start += count;
        }

        return numbers;
    }
}
