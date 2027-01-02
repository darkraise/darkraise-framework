using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference.Running;

/// <summary>
/// A language model with its tokenizer, ready to answer several threads at the same time. After its device was lost the next
/// request loads it again.
/// </summary>
internal sealed class GenerationRunner : IDisposable
{
    private readonly ReloadingModel<LoadedGeneration> _model;
    private readonly GenerationQueue _queue;
    private readonly GenerationVocabulary _vocabulary;
    private readonly GenerationSettings _settings;
    private readonly int _columns;
    private volatile ComputeDevice _device;

    /// <param name="model">The model, which is disposed with this object.</param>
    /// <param name="tokenizer">Its tokenizer.</param>
    /// <param name="settings">What its files say about answers.</param>
    /// <param name="load">Loads the model again.</param>
    /// <param name="clock">Tells the time between two losses.</param>
    /// <exception cref="MalformedFileException">The vocabulary is not that of the model.</exception>
    internal GenerationRunner(
        GenerationModel model,
        TextTokenizer tokenizer,
        GenerationSettings settings,
        Func<CancellationToken, GenerationModel> load,
        TimeProvider clock
    )
    {
        if (tokenizer.ExceedsRows(model.Columns))
            throw new MalformedFileException(
                $"The vocabulary has {tokenizer.VocabularySize} tokens, but the model has {model.Columns} rows for them."
            );
        Info = model.Info;
        ContextLength = model.Sizes.ContextLength;
        KeepsTexts = model.KeepsTexts;
        _columns = model.Columns;
        _device = model.Device;
        _settings = settings;
        List<int> ends = [.. settings.EndTokens];
        foreach (string text in settings.EndTexts)
        {
            if (tokenizer.SpecialTokens.TryGetValue(text, out int end))
                ends.Add(end);
        }

        _vocabulary = new GenerationVocabulary(tokenizer, ends, model.Columns);
        _model = new ReloadingModel<LoadedGeneration>(
            new LoadedGeneration(model, new GenerationScheduler(model, _vocabulary)),
            token => LoadAgain(load, token),
            clock
        );
        _queue = new GenerationQueue((work, token) => _model.Use(loaded => loaded.Scheduler.Run(work, token), token));
    }

    internal LocalModelInfo Info { get; }

    /// <summary>Whether the model has both marks around a call of a tool.</summary>
    internal bool MarksCalls => _vocabulary.CallStart >= 0;

    /// <summary>Whether the model has the mark behind its reasoning.</summary>
    internal bool MarksReasoning => _vocabulary.ReasoningEnd >= 0;

    /// <summary>What the model runs on, which a loss can change.</summary>
    internal ComputeDevice Device => _device;

    /// <summary>Whether the model's own temperature is above 0.</summary>
    internal bool SamplesByDefault => _settings.SamplingFor(new SamplingChoice()).Temperature > 0;

    /// <summary>Whether the model can write the mark behind its reasoning.</summary>
    internal bool MarksReasoning => _vocabulary.ReasoningEnd >= 0;

    /// <summary>Whether the model can write the marks around a call of a tool.</summary>
    internal bool MarksCalls => _vocabulary.CallStart >= 0;

    /// <summary>The most tokens of a prompt and its answer together.</summary>
    internal int ContextLength { get; }

    /// <inheritdoc cref="GenerationModel.KeepsTexts"/>
    internal bool KeepsTexts { get; }

    /// <summary>Loads a language model.</summary>
    /// <param name="path">A <c>.gguf</c> file or a folder, which is read again when the device was lost.</param>
    /// <param name="readTokenizer">Reads the tokenizer of the opened model, before the weights are loaded.</param>
    /// <param name="options">What the model runs on, how much it does at the same time, and the limits of its files.</param>
    /// <param name="progress">Hears of each weight that is loaded; null for nobody.</param>
    /// <param name="cancellationToken">Ends the loading.</param>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such file or folder, or a file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing, or its memory is too small.</exception>
    /// <exception cref="ArgumentException">A number is out of range.</exception>
    internal static GenerationRunner Load(
        string path,
        Func<StoredModel, TextTokenizer> readTokenizer,
        LanguageModelOptions options,
        IProgress<ModelLoadProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        string fullPath = Path.GetFullPath(path);
        ModelLoadOptions kept = options.Copy();
        (int sequences, int? contextLength, int generationThreads) = (
            options.MaxSequences,
            options.ContextLength,
            options.GenerationThreads
        );
        using StoredModel stored = Open(cancellationToken);
        TextTokenizer tokenizer = readTokenizer(stored);
        GenerationSettings settings = stored.ReadGenerationSettings();
        GenerationModel model = LoadModel(stored, progress, cancellationToken);
        try
        {
            return new GenerationRunner(
                model,
                tokenizer,
                settings,
                token =>
                {
                    using StoredModel again = Open(token);
                    return LoadModel(again, progress: null, token);
                },
                TimeProvider.System
            );
        }
        catch
        {
            model.Dispose();
            throw;
        }

        StoredModel Open(CancellationToken token)
        {
            StoredModel opened = StoredModel.Open(fullPath, kept.Limits, token);
            try
            {
                opened.RequireLanguage();
                return opened;
            }
            catch
            {
                opened.Dispose();
                throw;
            }
        }

        GenerationModel LoadModel(StoredModel opened, IProgress<ModelLoadProgress>? progress, CancellationToken token) =>
            GenerationModel.Load(
                opened,
                GenerationSizes.For(sequences, contextLength, opened.Spec.Positions),
                kept,
                generationThreads,
                progress,
                token
            );
    }

    /// <summary>What is wrong with options, for a message; null when they can be.</summary>
    internal string? FindMistake(GenerationOptions options) =>
        options.MaxTokens < 1 ? $"The answer cannot have {options.MaxTokens} tokens at most."
        : options.StopTexts is null || options.StopTexts.Any(string.IsNullOrEmpty) ? "A stop text is empty."
        : Combine(options).FindMistake();

    /// <summary>
    /// Answers a prompt. Requests that run at the same time share steps, which changes no answer. Who stops reading the updates
    /// ends the work on them.
    /// </summary>
    /// <returns>The parts of the answer as they come, and last the whole result, which also says what failed.</returns>
    /// <exception cref="ArgumentException">The prompt is empty or has no tokens of the model, or an option cannot be.</exception>
    internal IAsyncEnumerable<GenerationUpdate> StreamAsync(
        GenerationPrompt prompt,
        GenerationOptions options,
        CancellationToken cancellationToken
    )
    {
        // The caller may use the list again while the answer runs.
        if (options.StopTexts is { } stops)
            options = options with { StopTexts = [.. stops] };
        SamplingSettings sampling = Check(prompt, options);
        return StreamCheckedAsync(prompt, options, sampling, cancellationToken);
    }

    /// <summary>Waits for the running step. Requests that are not done end with an <see cref="ObjectDisposedException"/>.</summary>
    public void Dispose()
    {
        _queue.Dispose();
        _model.Dispose();
    }

    private async IAsyncEnumerable<GenerationUpdate> StreamCheckedAsync(
        GenerationPrompt prompt,
        GenerationOptions options,
        SamplingSettings sampling,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        if (prompt.Tokens.Length >= ContextLength)
        {
            GenerationResult tooLong = new()
            {
                End = GenerationEnd.Failed,
                PromptTokens = prompt.Tokens.Length,
                Error =
                    $"The prompt has {prompt.Tokens.Length} tokens. The model takes {ContextLength}, and the answer needs some of them.",
                Failure = GenerationFailure.PromptTooLong,
            };
            yield return new GenerationUpdate("", false, tooLong);
            yield break;
        }

        // Here and not on the thread of the model, which others wait for.
        if (options.Constraint is not null || options.Tools?.Grammar is not null)
            _vocabulary.TrieFor(cancellationToken);
        using CancellationTokenSource abandoned = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        GenerationRequest request = new(prompt, options, sampling, abandoned.Token);
        Task<GenerationResult> answer = _queue.Add(request);
        _ = answer.ContinueWith(
            static (_, request) => ((GenerationRequest)request!).Updates.Writer.TryComplete(),
            request,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        try
        {
            while (await request.Updates.Reader.WaitToReadAsync(CancellationToken.None).ConfigureAwait(false))
            {
                while (request.Updates.Reader.TryRead(out GenerationUpdate update))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return update;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            yield return new GenerationUpdate("", false, await answer.ConfigureAwait(false));
        }
        finally
        {
            await abandoned.CancelAsync().ConfigureAwait(false);
        }
    }

    private SamplingSettings Check(GenerationPrompt prompt, GenerationOptions options)
    {
        int size = _vocabulary.Size;
        if (prompt.Tokens.Length == 0)
            throw new ArgumentException("The prompt is empty.", nameof(prompt));
        if (Array.FindIndex(prompt.Tokens, token => (uint)token >= (uint)size) is >= 0 and int wrong)
            throw new ArgumentException($"{prompt.Tokens[wrong]} is none of the {size} tokens.", nameof(prompt));
        if (FindMistake(options) is { } mistake)
            throw new ArgumentException(mistake, nameof(options));
        return Combine(options);
    }

    private SamplingSettings Combine(GenerationOptions options) =>
        _settings.SamplingFor(
            new SamplingChoice
            {
                Temperature = options.Temperature,
                TopP = options.TopP,
                TopK = options.TopK,
                MinP = options.MinP,
                RepetitionPenalty = options.RepetitionPenalty,
                PresencePenalty = options.PresencePenalty,
            }
        );

    private LoadedGeneration LoadAgain(Func<CancellationToken, GenerationModel> load, CancellationToken cancellationToken)
    {
        GenerationModel model = load(cancellationToken);
        if ((model.Sizes.ContextLength, model.Columns) != (ContextLength, _columns))
        {
            model.Dispose();
            throw new ComputeDeviceException("The model could not be loaded again: its files have changed.");
        }

        _device = model.Device;
        return new LoadedGeneration(model, new GenerationScheduler(model, _vocabulary));
    }

    private sealed record LoadedGeneration(GenerationModel Model, GenerationScheduler Scheduler) : IDisposable
    {
        public void Dispose() => Model.Dispose();
    }
}
