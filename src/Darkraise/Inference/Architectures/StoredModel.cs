using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Architectures;

/// <summary>
/// A model as its files hold it: what its network is, and where its weights lie. Nothing of it is loaded. It is only needed
/// until a backend has the weights.
/// </summary>
internal sealed class StoredModel : IDisposable
{
    private static readonly Family Decoders = new(DecoderFamily.Read, DecoderFamily.Names);
    private static readonly Family Encoders = new(EncoderFamily.Read, (config, _) => EncoderFamily.Names(config));

    private static readonly SortedDictionary<string, Family> Families = new(StringComparer.Ordinal)
    {
        [DecoderFamily.HunYuan] = Decoders,
        [DecoderFamily.Llama] = Decoders,
        [DecoderFamily.Mistral] = Decoders,
        [DecoderFamily.Qwen2] = Decoders,
        [DecoderFamily.Qwen3] = Decoders,
        [EncoderFamily.Bert] = Encoders,
        [EncoderFamily.Roberta] = Encoders,
        [EncoderFamily.XlmRoberta] = Encoders,
        [MarianFamily.Name] = new(MarianFamily.Read, (config, _) => MarianFamily.Names(config)),
    };

    private readonly NameMap _names;
    private readonly WeightNeed[] _needs;

    private StoredModel(ModelFolder folder, ModelConfig config, TransformerSpec spec, NameMap names)
    {
        Folder = folder;
        Config = config;
        Spec = spec;
        Graphs = new TransformerBuilder(spec);
        _names = names;
        _needs = [.. Graphs.Needs()];
        if (config.Naming == WeightNaming.CTranslate2)
            RefuseOthers();
        WeightEntry[] stored =
        [
            .. folder.Weights.Weights.Values.Where(entry => entry.Length > 0).DistinctBy(entry => entry.Offset),
        ];
        Info = new LocalModelInfo(
            folder.Name,
            spec.Architecture,
            stored.Sum(entry => WeightEntry.CountOf([.. entry.Shape])),
            (spec.Encoder?.Layers ?? 0) + (spec.Decoder?.Layers ?? 0),
            spec.Positions,
            string.Join(
                ", ",
                stored
                    .GroupBy(entry => entry.Type)
                    .OrderByDescending(group => group.Sum(e => e.Length))
                    .Select(group => group.Key)
            ),
            HasChatTemplate: false
        );
    }

    /// <summary>Its files.</summary>
    internal ModelFolder Folder { get; }

    internal LocalModelInfo Info { get; }

    /// <summary>What the files say about the network.</summary>
    internal ModelConfig Config { get; }

    internal TransformerSpec Spec { get; }

    /// <summary>What makes the graphs of the network.</summary>
    internal TransformerBuilder Graphs { get; }

    /// <summary>Opens the folder of a model.</summary>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such folder, or a file is missing.</exception>
    internal static StoredModel Open(string path, InferenceLimits limits, CancellationToken cancellationToken)
    {
        ModelFolder folder = ModelFolder.Open(path, limits, cancellationToken);
        try
        {
            ModelConfig config = ModelConfig.Read(folder, limits);
            Family family = Families.GetValueOrDefault(config.Architecture)
                ?? throw new UnsupportedFormatException(
                    $"The model is a {FileCursor.Quote(config.Architecture)}. Supported are {ListOf(Families.Keys)}."
                );
            TransformerSpec spec = family.Read(config, limits);
            return new StoredModel(folder, config, spec, family.Names(config, spec));
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    /// <summary>Refuses a model that another class loads.</summary>
    /// <param name="head">The head that the caller needs; null for a translator.</param>
    /// <exception cref="UnsupportedFormatException">The model is made for something else.</exception>
    internal void Require(HeadKind? head)
    {
        if (Spec.Language is not null || Spec.Head?.Kind != head)
            throw MadeForOther();
    }

    /// <summary>Refuses a model that is no language model.</summary>
    /// <exception cref="UnsupportedFormatException">The model is made for something else.</exception>
    internal void RequireLanguage()
    {
        if (Spec.Language is null)
            throw MadeForOther();
    }

    /// <exception cref="FileFormatException">A file is damaged or over a limit, or a setting cannot be.</exception>
    internal GenerationSettings ReadGenerationSettings() => GenerationSettings.Read(Folder);

    /// <summary>Reads a small file of the model; null when it is not there.</summary>
    /// <param name="name">A plain name that the engine knows, never one that a file gave.</param>
    internal byte[]? ReadFile(string name) => Folder.ReadFile(name);

    /// <inheritdoc cref="ModelFolder.ReadTokenizerFile"/>
    internal byte[]? ReadTokenizerFile(string name) => Folder.ReadTokenizerFile(name);

    /// <inheritdoc cref="WeightSet(IWeightContainer, NameMap, IReadOnlyList{WeightNeed}, WeightForm, IReadOnlyList{int}?)"/>
    internal WeightSet Weights(WeightForm form, IReadOnlyList<int>? outputTokens) =>
        new(Folder.Weights, _names, _needs, form, outputTokens);

    public void Dispose() => Folder.Dispose();

    /// <summary>Names as a list for a message, such as <c>'a', 'b' and 'c'</c>.</summary>
    internal static string ListOf(IEnumerable<string> names)
    {
        string[] quoted = [.. names.Select(name => $"'{name}'")];
        return $"{string.Join(", ", quoted[..^1])} and {quoted[^1]}";
    }

    private UnsupportedFormatException MadeForOther()
    {
        (string does, string loader) = Spec switch
        {
            { Language: not null } => ("continues texts", "LanguageModel"),
            { Head.Kind: HeadKind.Text } => ("labels whole texts", "TextClassifier"),
            { Head.Kind: HeadKind.Words } => ("labels words", "TokenTagger"),
            { Head.Kind: HeadKind.Edits } => ("corrects texts", "GrammarTagger"),
            _ => ("translates", "MarianTranslator"),
        };
        return new UnsupportedFormatException($"The model '{Info.Name}' {does}. It is loaded with {loader}.");
    }

    // A file of CTranslate2 does not say of which family it is. A weight that Marian does not have means that it is another.
    private void RefuseOthers()
    {
        HashSet<string> known = [.. _needs.SelectMany(need => _names.Find(need.Name))];
        foreach (string name in Folder.Weights.Weights.Keys)
        {
            if (!known.Contains(name))
                throw new UnsupportedFormatException(
                    $"The CTranslate2 model has the weight {FileCursor.Quote(name)}, which no model of '{MarianFamily.Name}' has. No other kind is supported."
                );
        }
    }

    /// <summary>What knows the networks of some architectures.</summary>
    /// <param name="Read">Makes the specification.</param>
    /// <param name="Names">Gives the names of the weights.</param>
    private sealed record Family(
        Func<ModelConfig, InferenceLimits, TransformerSpec> Read,
        Func<ModelConfig, TransformerSpec, NameMap> Names
    );
}
