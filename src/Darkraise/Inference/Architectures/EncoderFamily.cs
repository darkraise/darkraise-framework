using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Architectures;

/// <summary>
/// BERT, RoBERTa and XLM-RoBERTa with a head that labels texts or words, or without one for vectors. Their networks are the same but
/// for the first row of the position table and the names of the weights.
/// </summary>
internal static class EncoderFamily
{
    internal const string Bert = "bert";
    internal const string Roberta = "roberta";
    internal const string XlmRoberta = "xlm-roberta";

    /// <summary>What the names of the encoder's weights begin with in a GECToR model.</summary>
    internal const string GectorPrefix = "m.encoder.";

    // More positions than this are never used, however many a file declares.
    private const int MostPositions = 8192;

    private const string TextSuffix = "ForSequenceClassification";
    private const string WordSuffix = "ForTokenClassification";

    /// <param name="config">What the files say about the network.</param>
    /// <param name="vectors">The head of a model that makes vectors; null for one that labels.</param>
    /// <param name="limits">The sizes that the files may declare.</param>
    /// <exception cref="FileFormatException">A setting is missing, over a limit, or asks for what is not supported.</exception>
    internal static TransformerSpec Read(ModelConfig config, HeadSpec? vectors, InferenceLimits limits)
    {
        int width = config.Columns("hidden_size"),
            heads = config.Columns("num_attention_heads");
        if (width % heads != 0)
            throw new MalformedFileException(
                string.Create(CultureInfo.InvariantCulture, $"The model has {width} columns, which {heads} heads cannot share.")
            );
        Refuse(config.Flag("is_decoder", false), "a mask that hides what follows");
        Refuse(
            config.Has("position_embedding_type") && config.Text("position_embedding_type") != "absolute",
            "positions that are not absolute"
        );
        HeadSpec head = vectors ?? ReadHead(config, limits);
        int first = config.Architecture == Bert ? 0 : (int)PadToken(config) + 1,
            rows = config.Count("max_position_embeddings", int.MaxValue);
        if (rows <= first)
            throw new MalformedFileException("The model has no row of positions for a token.");
        return new TransformerSpec
        {
            Architecture = config.Architecture,
            Width = width,
            Encoder = new StackSpec(config.Layers("num_hidden_layers"), heads, config.Columns("intermediate_size")),
            Head = head,
            Activation = config.Activation("hidden_act"),
            Epsilon = config.Positive("layer_norm_eps", 1e-12f),
            TokenRows = config.Count("vocab_size", limits.MaxVocabulary),
            EmbeddingScale = 1,
            Positions = Math.Min(rows - first, MostPositions),
            FirstPosition = first,
        };
    }

    /// <summary>The names of the weights.</summary>
    /// <param name="config">What the files say about the network.</param>
    /// <param name="head">The kind of its head.</param>
    /// <param name="weights">
    /// The weights that are there. transformers leaves out the name of the family when it saves a network without a head.
    /// </param>
    internal static NameMap Names(ModelConfig config, HeadKind head, IReadOnlyDictionary<string, WeightEntry> weights)
    {
        const string tokens = "embeddings.word_embeddings.weight";
        string prefix =
            config.Naming == WeightNaming.Gector ? GectorPrefix
            : head == HeadKind.Vectors && weights.ContainsKey(tokens) ? ""
            : config.Architecture == Bert ? "bert."
            : "roberta.";
        Dictionary<string, string[]> lines = new(StringComparer.Ordinal)
        {
            ["enc.token_embd.weight"] = [prefix + tokens],
            ["enc.position_embd.weight"] = [prefix + "embeddings.position_embeddings.weight"],
            ["enc.token_types.weight"] = [prefix + "embeddings.token_type_embeddings.weight"],
        };
        Add("enc.embd_norm", prefix + "embeddings.LayerNorm");
        const string layer = "enc.blk.N.";
        string stored = prefix + "encoder.layer.{N}.",
            attention = stored + "attention.self.";
        Add(layer + "attn_qkv", attention + "query", attention + "key", attention + "value");
        Add(layer + "attn_output", stored + "attention.output.dense");
        Add(layer + "attn_norm", stored + "attention.output.LayerNorm");
        Add(layer + "ffn_up", stored + "intermediate.dense");
        Add(layer + "ffn_down", stored + "output.dense");
        Add(layer + "ffn_norm", stored + "output.LayerNorm");

        // The names of every head are here; a network only asks for those of its own.
        bool isBert = config.Architecture == Bert;
        Add(
            "cls",
            config.Naming == WeightNaming.Gector ? "m.labels_head"
                : isBert || head == HeadKind.Words ? "classifier"
                : "classifier.out_proj"
        );
        Add("cls_dense", isBert ? "bert.pooler.dense" : "classifier.dense");
        Add("cls_detect", "m.detect_head");
        return new NameMap(lines);

        void Add(string name, params string[] from)
        {
            foreach (string kind in new[] { ".weight", ".bias" })
                lines.Add(name + kind, Array.ConvertAll(from, part => part + kind));
        }
    }

    private static HeadSpec ReadHead(ModelConfig config, InferenceLimits limits)
    {
        HeadKind kind = KindOf(config);
        // Labels that nobody named are written as transformers writes them.
        IReadOnlyList<string> labels = config.Labels(ModelConfig.LabelNames)
            ??
            [
                .. Enumerable
                    .Range(0, config.Has("num_labels") ? config.Count("num_labels", limits.MaxVocabulary) : 2)
                    .Select(label => string.Create(CultureInfo.InvariantCulture, $"LABEL_{label}")),
            ];
        if (labels.Count < 2)
            throw new UnsupportedFormatException(
                "The model has a head that gives one number and no labels, which is not supported."
            );
        if (config.Has("problem_type") && config.Text("problem_type") is not "single_label_classification" and var problem)
            throw new UnsupportedFormatException(
                $"The model has a head for {FileCursor.Quote(problem)}, and only one with a single label is supported."
            );
        return new HeadSpec(kind, labels);
    }

    private static HeadKind KindOf(ModelConfig config)
    {
        if (config.Naming == WeightNaming.Gector)
            return HeadKind.Edits;
        string network = config.Texts("architectures") is [var only]
            ? only
            : throw new MalformedFileException("The config.json of the model does not say what its network is made for.");
        return network.EndsWith(TextSuffix, StringComparison.Ordinal) ? HeadKind.Text
            : network.EndsWith(WordSuffix, StringComparison.Ordinal) ? HeadKind.Words
            : throw new UnsupportedFormatException(
                $"The model is a {FileCursor.Quote(network)}. Only networks that label texts (…{TextSuffix}) or words (…{WordSuffix}) are supported, and those that make vectors when the {VectorSettings.ModulesFile} of sentence-transformers lies beside them."
            );
    }

    // The positions of these families begin behind the number of the pad token.
    private static float PadToken(ModelConfig config) =>
        config.Number("pad_token_id", 1) is >= 0 and <= ushort.MaxValue and float token && token == MathF.Floor(token)
            ? token
            : throw new MalformedFileException("The config.json of the model has a pad_token_id that is no token.");

    private static void Refuse(bool condition, string what)
    {
        if (condition)
            throw new UnsupportedFormatException($"The model has {what}, which is not supported.");
    }
}
