using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference.Running;

/// <summary>
/// A translator's model with its tokenizer, ready to search translations for several threads at the same time. After its device
/// was lost the next texts load it again.
/// </summary>
internal sealed class SequenceRunner : IDisposable
{
    private const int MostBeams = 64;

    private readonly ReloadingModel<LoadedSearch> _model;
    private readonly BatchQueue _queue;
    private readonly HashSet<int> _markers;
    private volatile ComputeDevice _device;

    private SequenceRunner(SequenceModel model, MarianTokenizer tokenizer, Func<CancellationToken, SequenceModel> load)
    {
        Info = model.Info;
        Sizes = model.Sizes;
        Tokenizer = tokenizer;
        _device = model.Device;
        _markers = [.. tokenizer.Markers.Values];
        _model = new ReloadingModel<LoadedSearch>(
            new LoadedSearch(model, MakeSearch(model)),
            token => LoadAgain(load, token),
            TimeProvider.System
        );
        _queue = new BatchQueue(Run, Sizes);
    }

    internal LocalModelInfo Info { get; }

    /// <summary>What the model runs on, which a loss can change.</summary>
    internal ComputeDevice Device => _device;

    internal MarianTokenizer Tokenizer { get; }

    /// <summary>How long texts and translations can be.</summary>
    internal SearchSizes Sizes { get; }

    /// <summary>Loads a folder with the model of CTranslate2 or of transformers.</summary>
    /// <param name="path">The folder, which is read again when the device was lost.</param>
    /// <param name="beams">The translations of a text that are followed at the same time.</param>
    /// <param name="usesWholeVocabulary">Lets a translation have tokens that only the source language has.</param>
    /// <param name="options">What the model runs on, and the limits of its files.</param>
    /// <param name="cancellationToken">Ends the loading.</param>
    /// <param name="expandsRows">Computes with F32 where the file has 8-bit rows, for comparisons without their rounding.</param>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such folder, or a file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing, or its memory is too small.</exception>
    /// <exception cref="ArgumentException">There are no beams or too many.</exception>
    internal static SequenceRunner Load(
        string path,
        int beams,
        bool usesWholeVocabulary,
        ModelLoadOptions options,
        CancellationToken cancellationToken,
        bool expandsRows = false
    )
    {
        if (beams is < 1 or > MostBeams)
            throw new ArgumentOutOfRangeException(nameof(beams), beams, $"There can be 1 to {MostBeams} beams.");
        string folder = Path.GetFullPath(path);
        ModelLoadOptions kept = options.Copy();
        using StoredModel stored = Open(cancellationToken);
        MarianTokenizer tokenizer = MarianTokenizer.Open(stored.ReadFile, kept.Limits, cancellationToken);
        RequireRows(tokenizer, stored.Spec.TokenRows);
        // Those that the search has rules for come first.
        int[] ruled = [.. tokenizer.Markers.Values.Order().Prepend(tokenizer.EndToken).Distinct()];
        int[] tokens = [.. ruled, .. (usesWholeVocabulary ? AllTokens(tokenizer) : tokenizer.TargetTokens).Except(ruled)];
        SequenceModel model = LoadModel(stored, cancellationToken);
        try
        {
            return new SequenceRunner(model, tokenizer, token =>
            {
                using StoredModel again = Open(token);
                return LoadModel(again, token);
            });
        }
        catch
        {
            model.Dispose();
            throw;
        }

        StoredModel Open(CancellationToken token)
        {
            StoredModel opened = StoredModel.Open(folder, kept.Limits, token);
            try
            {
                opened.Require(head: null);
                return opened;
            }
            catch
            {
                opened.Dispose();
                throw;
            }
        }

        SequenceModel LoadModel(StoredModel opened, CancellationToken token) =>
            SequenceModel.Load(opened, tokens, beams, kept, token, ruled.Length, expandsRows);
    }

    /// <summary>
    /// Searches translations. Texts that wait at the same time share batches, which changes no result.
    /// </summary>
    /// <returns>A task for each text, in their order.</returns>
    /// <exception cref="ArgumentException">A text is empty or too long, or names a marker that the model does not have.</exception>
    internal Task<SearchResult>[] Search(IReadOnlyList<SearchRequest> requests)
    {
        foreach (int marker in requests.SelectMany(request => request.Values.Concat(request.Tags)))
        {
            if (!_markers.Contains(marker))
                throw new ArgumentException($"The model has no marker with the token {marker}.", nameof(requests));
        }

        return _queue.Add(requests);
    }

    /// <summary>Waits for the running step. Texts that are not done end with an <see cref="ObjectDisposedException"/>.</summary>
    public void Dispose()
    {
        _queue.Dispose();
        _model.Dispose();
    }

    private void Run(IWork<SearchRequest, SearchResult> work, CancellationToken cancellationToken) =>
        _model.Use(loaded => loaded.Search.Run(work, cancellationToken), cancellationToken);

    private LoadedSearch LoadAgain(Func<CancellationToken, SequenceModel> load, CancellationToken cancellationToken)
    {
        SequenceModel model;
        try
        {
            model = load(cancellationToken);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileFormatException)
        {
            throw new ComputeDeviceException($"The model could not be loaded again: {e.Message}", e);
        }

        if ((model.Sizes.Positions, model.Sizes.MostTokens) != (Sizes.Positions, Sizes.MostTokens))
        {
            model.Dispose();
            throw new ComputeDeviceException("The model could not be loaded again: its files have changed.");
        }

        _device = model.Device;
        return new LoadedSearch(model, MakeSearch(model));
    }

    private BeamSearch MakeSearch(SequenceModel model) => new(model, Tokenizer.EndToken, _markers);

    // The pad token has a number but no row in the files of CTranslate2, and no text ever has it.
    private static void RequireRows(MarianTokenizer tokenizer, int rows)
    {
        int size = tokenizer.VocabularySize;
        if (size > rows && !(size == rows + 1 && tokenizer.PadToken == rows))
            throw new MalformedFileException($"The vocabulary has {size} tokens, but the model has {rows} rows for them.");
    }

    // Neither of the two tokens that are left out is ever a part of a translation.
    private static IEnumerable<int> AllTokens(MarianTokenizer tokenizer) =>
        Enumerable
            .Range(0, tokenizer.VocabularySize)
            .Where(token => token != tokenizer.PadToken && token != tokenizer.UnknownToken);

    private sealed record LoadedSearch(SequenceModel Model, BeamSearch Search) : IDisposable
    {
        public void Dispose() => Model.Dispose();
    }
}
