using System.Collections.Concurrent;
using Darkraise.Inference;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Inference.Translation;
using Darkraise.Tests.Inference.Architectures;

namespace Darkraise.Tests.Inference.Translation;

/// <summary>
/// A model that answers what a test says, with a tokenizer of the corpus: <c>markers</c> has four markers of each kind and the
/// categories <c>ui</c> and <c>dialog</c>, <c>base</c> has none.
/// </summary>
internal sealed class ScriptedModel
{
    internal static readonly SearchSizes Sizes = new(
        Texts: 32,
        Beams: 4,
        MostTokens: 128,
        CacheRows: 16_384,
        SourceRows: 4096,
        Positions: 128
    );

    private readonly Func<string, string?> _answer;
    private readonly MarianTokenizer _tokenizer;
    private readonly MarianTokenizer _writer;

    /// <param name="answer">
    /// Gives the translation of what the model reads, with markers in both as they are written; null for one that never ends.
    /// </param>
    /// <param name="id">The model of the corpus.</param>
    internal ScriptedModel(Func<string, string?> answer, string id = "markers")
    {
        _answer = answer;
        _tokenizer = Open("source.spm");
        _writer = Open("target.spm");

        MarianTokenizer Open(string source) =>
            MarianTokenizer.Open(
                name =>
                {
                    string file = name == "source.spm" ? source : name;
                    string path = Path.Combine(MarianCorpus.Folder(id, ".."), "tokenizer", file);
                    if (!File.Exists(path))
                        path = Path.Combine(MarianCorpus.Folder(id, ""), file);
                    return File.Exists(path) ? File.ReadAllBytes(path) : null;
                },
                InferenceLimits.Default
            );
    }

    /// <summary>What the model was given, as text with markers.</summary>
    internal List<string> Texts { get; } = [];

    internal ConcurrentQueue<SearchRequest> Requests { get; } = [];

    internal TextPipeline Pipeline(Action<MarianTranslatorOptions>? configure = null) => Pipeline(Search, configure);

    internal TextPipeline Pipeline(
        Func<IReadOnlyList<SearchRequest>, Task<SearchResult>[]> search,
        Action<MarianTranslatorOptions>? configure = null
    )
    {
        MarianTranslatorOptions options = new();
        configure?.Invoke(options);
        return new TextPipeline(_tokenizer, Sizes, search, options);
    }

    internal SearchResult Answer(SearchRequest request)
    {
        string text = string.Concat(_tokenizer.Decode(request.Source).Select(part => part.Text));
        lock (Texts)
            Texts.Add(text);
        Requests.Enqueue(request);
        string? answer = _answer(text);
        int[] tokens = _writer.Encode(Parts(answer ?? text))[..^1];
        return new SearchResult([new Hypothesis(tokens, -0.5f, answer is not null)]);
    }

    private Task<SearchResult>[] Search(IReadOnlyList<SearchRequest> requests) =>
        [.. requests.Select(request => Task.FromResult(Answer(request)))];

    private MarianPart[] Parts(string text)
    {
        List<MarianPart> parts = [];
        int done = 0;
        for (int start; (start = text.IndexOf('⦃', done)) >= 0; )
        {
            int end = text.IndexOf('⦄', start) + 1;
            parts.Add(new(text[done..start]));
            parts.Add(new("", _writer.Markers[text[start..end]]));
            done = end;
        }

        return [.. parts, new(text[done..])];
    }
}

internal static class TextPipelineExtensions
{
    internal static Task<IReadOnlyList<MarianTranslation>> TranslateManyAsync(
        this TextPipeline pipeline,
        IReadOnlyList<string> texts,
        IProgress<int>? progress,
        CancellationToken cancellationToken
    ) => pipeline.TranslateManyAsync([.. texts.Select(text => new MarianText(text))], progress, cancellationToken);
}
