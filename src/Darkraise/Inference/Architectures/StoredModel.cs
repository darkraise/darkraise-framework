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
    private readonly ModelFolder _folder;
    private readonly NameMap _names;
    private readonly WeightNeed[] _needs;

    private StoredModel(ModelFolder folder, ModelConfig config, TransformerSpec spec)
    {
        _folder = folder;
        Spec = spec;
        Graphs = new TransformerBuilder(spec);
        _names = MarianFamily.Names(config.Naming);
        _needs = [.. Graphs.Needs()];
        if (config.Naming == WeightNaming.CTranslate2)
            RefuseOthers();
        WeightEntry[] stored = [.. folder.Weights.Weights.Values.DistinctBy(entry => entry.Offset)];
        Info = new LocalModelInfo(
            folder.Name,
            spec.Architecture,
            stored.Sum(entry => WeightEntry.CountOf([.. entry.Shape])),
            spec.Encoder.Layers + spec.Decoder.Layers,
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

    internal LocalModelInfo Info { get; }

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
            if (config.Architecture != MarianFamily.Name)
                throw new UnsupportedFormatException(
                    $"The model is a {FileCursor.Quote(config.Architecture)}, and only '{MarianFamily.Name}' is supported."
                );
            return new StoredModel(folder, config, MarianFamily.Read(config, limits));
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    /// <summary>Reads a small file of the model; null when it is not there.</summary>
    /// <param name="name">A plain name that the engine knows, never one that a file gave.</param>
    internal byte[]? ReadFile(string name) => _folder.ReadFile(name);

    /// <inheritdoc cref="WeightSet(IWeightContainer, NameMap, IReadOnlyList{WeightNeed}, WeightForm, IReadOnlyList{int}?)"/>
    internal WeightSet Weights(WeightForm form, IReadOnlyList<int>? outputTokens) =>
        new(_folder.Weights, _names, _needs, form, outputTokens);

    public void Dispose() => _folder.Dispose();

    // A file of CTranslate2 does not say of which family it is. A weight that Marian does not have means that it is another.
    private void RefuseOthers()
    {
        HashSet<string> known = [.. _needs.SelectMany(need => _names.Find(need.Name))];
        foreach (string name in _folder.Weights.Weights.Keys)
        {
            if (!known.Contains(name))
                throw new UnsupportedFormatException(
                    $"The CTranslate2 model has the weight {FileCursor.Quote(name)}, which no model of '{MarianFamily.Name}' has. No other kind is supported."
                );
        }
    }
}
