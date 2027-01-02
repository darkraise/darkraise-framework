using Darkraise.Inference.NGrams;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Proofreading;

/// <summary>
/// Finds damaged words, such as those of a bad scan, with a model of the characters of the language: the words that are the least
/// likely of the whole text. It cannot say what should stand there.
/// </summary>
/// <remarks>
/// The confidence says how far a word is below the limit. Rare names are unlikely too, so this is a list to look at.
/// </remarks>
public sealed class UnlikelyTextCheck : IProofreadingCheck
{
    private readonly NgramModel _model;
    private readonly double _share;

    /// <summary>A check over a model, which it does not dispose.</summary>
    /// <param name="model">A model that counts characters.</param>
    /// <param name="share">The most words of the text that are issues, as a share of all. Of fewer words than 1 / share none is.</param>
    /// <exception cref="ArgumentException">The model counts words, or the share is not between 0 and 1.</exception>
    public UnlikelyTextCheck(NgramModel model, double share = 0.001)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Unit != NgramUnit.Character)
            throw new ArgumentException(
                "The model counts words, and damaged words are found by their characters.",
                nameof(model)
            );
        if (share is not (> 0 and < 1))
            throw new ArgumentException($"The share is {share}, and has to be between 0 and 1.", nameof(share));
        _model = model;
        _share = share;
    }

    /// <inheritdoc/>
    public string Name => "unlikely";

    /// <inheritdoc/>
    /// <exception cref="Darkraise.Imaging.MalformedFileException">The model is a damaged binary.</exception>
    /// <exception cref="ObjectDisposedException">The model was disposed.</exception>
    public Task<IReadOnlyList<CheckedPassage>> CheckAsync(
        IReadOnlyList<string> passages,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(passages);
        return Task.Run(() => Check(passages, progress, cancellationToken), cancellationToken);
    }

    private IReadOnlyList<CheckedPassage> Check(
        IReadOnlyList<string> passages,
        IProgress<int>? progress,
        CancellationToken cancellationToken
    )
    {
        List<(int Passage, TextWord Word, double Mean)> words = [];
        for (int i = 0; i < passages.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<NgramUnitScore> characters = _model.ScoreUnits(passages[i], cancellationToken);
            int next = 0;
            foreach (TextWord word in WordScanner.Scan(passages[i]))
            {
                while (characters[next].Start < word.Start)
                    next++;
                double sum = 0;
                int count = 0;
                for (; next < characters.Count && characters[next].Start < word.End; next++, count++)
                    sum += characters[next].Log10Probability;
                if (PassagePart.HasLetter(passages[i].AsSpan(word.Start, word.End - word.Start)))
                    words.Add((i, word, sum / count));
            }

            progress?.Report(i + 1);
        }

        List<TextIssue>[] issues = [.. passages.Select(_ => new List<TextIssue>())];
        double[] means = [.. words.Select(word => word.Mean).Order()];
        double limit = means.Length > 0 ? means[(int)(means.Length * _share)] : 0;
        foreach ((int passage, TextWord word, double mean) in words.Where(word => word.Mean < limit))
            issues[passage]
                .Add(
                    new TextIssue(
                        word.Start,
                        word.End - word.Start,
                        passages[passage][word.Start..word.End],
                        null,
                        Name,
                        (float)(1 - Math.Pow(10, mean - limit))
                    )
                );
        return [.. issues.Select(found => new CheckedPassage(found))];
    }
}
