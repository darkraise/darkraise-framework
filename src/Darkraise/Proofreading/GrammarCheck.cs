using Darkraise.Inference;

namespace Darkraise.Proofreading;

/// <summary>Finds errors of grammar, spelling and punctuation with a GECToR model. The confidence is the probability that the model gives.</summary>
/// <remarks>The model knows one language, and takes the words of another one for errors.</remarks>
public sealed class GrammarCheck : IProofreadingCheck
{
    // Enough for the model to put sentences of the same length together.
    private const int SentencesAtOnce = 256;

    private readonly GrammarTagger _tagger;
    private readonly GrammarOptions? _options;

    /// <summary>A check over a model, which it does not dispose.</summary>
    /// <param name="tagger">The model.</param>
    /// <param name="options">How much is corrected; null for the defaults of the model.</param>
    public GrammarCheck(GrammarTagger tagger, GrammarOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tagger);
        _tagger = tagger;
        _options = options;
    }

    /// <inheritdoc/>
    public string Name => "grammar";

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">An option cannot be.</exception>
    /// <exception cref="ObjectDisposedException">The model was disposed.</exception>
    /// <exception cref="ComputeDeviceException">The device was lost or ran out of memory.</exception>
    public async Task<IReadOnlyList<CheckedPassage>> CheckAsync(
        IReadOnlyList<string> passages,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(passages);
        List<TextIssue>[] issues = [.. passages.Select(_ => new List<TextIssue>())];
        foreach (PassagePart[] chunk in passages.SelectMany((text, i) => PassagePart.Cut(i, text, 0)).Chunk(SentencesAtOnce))
        {
            IReadOnlyList<IReadOnlyList<TextEdit>> edits = await _tagger
                .CorrectAsync([.. chunk.Select(sentence => sentence.Text)], _options, cancellationToken)
                .ConfigureAwait(false);
            foreach ((PassagePart sentence, IReadOnlyList<TextEdit> found) in chunk.Zip(edits))
            {
                issues[sentence.Passage]
                    .AddRange(
                        found.Select(edit => new TextIssue(
                            sentence.Start + edit.Start,
                            edit.Length,
                            sentence.Text.Substring(edit.Start, edit.Length),
                            edit.Replacement,
                            Name,
                            edit.Probability
                        ))
                    );
            }

            // The last passage may go on in the next chunk.
            progress?.Report(chunk[^1].Passage);
        }

        progress?.Report(passages.Count);
        return [.. issues.Select(found => new CheckedPassage(found))];
    }
}
