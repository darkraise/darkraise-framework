using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Running;
using Darkraise.Inference.Templates;
using Darkraise.Inference.Tokenization;
using Darkraise.Llm;

namespace Darkraise.Inference;

/// <summary>
/// A decoder language model, such as Qwen3, Llama or HunYuan, that is loaded and ready. Several threads can use it at the same
/// time; their requests share steps, which changes no answer.
/// </summary>
public sealed class LanguageModel : IDisposable
{
    private readonly GenerationRunner _runner;
    private readonly ConversationWriter? _conversations;
    private readonly bool _marksReasoning;
    private int _isDisposed;

    /// <param name="runner">The model, which is disposed with this object.</param>
    /// <param name="tokenizer">Its tokenizer.</param>
    /// <param name="conversations">Writes its conversations; null when nobody knows how.</param>
    /// <param name="hasOwnTemplate">Whether the files of the model have a template.</param>
    internal LanguageModel(
        GenerationRunner runner,
        TextTokenizer tokenizer,
        ConversationWriter? conversations,
        bool hasOwnTemplate
    )
    {
        _runner = runner;
        _conversations = conversations;
        _marksReasoning = tokenizer.SpecialTokens.ContainsKey("</think>");
        Tokenizer = tokenizer;
        if (
            conversations?.ToolForm is { } form
            && (!ToolGrammar.HasMarksIn(form) || HasToken(ToolGrammar.Start) && HasToken(ToolGrammar.End))
        )
            ToolForm = form;
        Info = runner.Info with { HasChatTemplate = hasOwnTemplate };

        bool HasToken(string text) => tokenizer.SpecialTokens.ContainsKey(text);
    }

    /// <summary>What the files of the model say.</summary>
    public LocalModelInfo Info { get; }

    /// <summary>What the model runs on.</summary>
    public ComputeDevice Device => _runner.Device;

    /// <summary>What turns texts into the tokens of the model.</summary>
    public TextTokenizer Tokenizer { get; }

    /// <summary>The most tokens of a prompt and its answer together.</summary>
    public int ContextLength => _runner.ContextLength;

    /// <summary>Whether a request can say that the model is to think first, or not.</summary>
    internal bool HasThinkingSwitch => _conversations?.HasThinkingSwitch ?? false;

    /// <summary>
    /// How the model writes calls of tools. Null when its template has a form that is not supported, or its vocabulary lacks a mark
    /// of the form; a model without a template refuses every conversation anyway.
    /// </summary>
    internal ToolCallForm? ToolForm { get; }

    /// <summary>Whether the model knows marks around its reasoning.</summary>
    internal bool MarksReasoning => _marksReasoning;

    /// <summary>Whether chance has a part in an answer whose request names no temperature.</summary>
    internal bool SamplesByDefault => _runner.SamplesByDefault;

    /// <summary>
    /// Loads a <c>.gguf</c> file, or a folder with a model of transformers: its <c>.safetensors</c> files, <c>config.json</c> and
    /// the files of its tokenizer.
    /// </summary>
    /// <param name="path">The file or the folder.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <returns>The model, which holds its memory until it is disposed.</returns>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such file or folder, or a file is missing.</exception>
    /// <exception cref="ComputeDeviceException">
    /// The caller requires a graphics card that is missing or too small, or the memory of the machine is too small.
    /// </exception>
    /// <exception cref="ArgumentException">An option cannot be.</exception>
    public static LanguageModel Load(string path, Action<LanguageModelOptions>? configure = null) =>
        Load(path, configure, progress: null, CancellationToken.None);

    /// <summary>Loads a model as <see cref="Load(string, Action{LanguageModelOptions}?)"/> does, on another thread.</summary>
    /// <inheritdoc cref="Load(string, Action{LanguageModelOptions}?)"/>
    /// <param name="path">The file or the folder.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <param name="progress">Hears how much of the weights is loaded; null for nobody.</param>
    /// <param name="cancellationToken">Ends the loading.</param>
    public static Task<LanguageModel> LoadAsync(
        string path,
        Action<LanguageModelOptions>? configure = null,
        IProgress<ModelLoadProgress>? progress = null,
        CancellationToken cancellationToken = default
    ) => Task.Run(() => Load(path, configure, progress, cancellationToken), cancellationToken);

    /// <summary>Answers one message of a user, written as the chat template of the model wants it.</summary>
    /// <param name="message">The message. What looks like a special token in it stays text.</param>
    /// <param name="options">How the answer is made; null for the model's own settings.</param>
    /// <param name="cancellationToken">Drops the request, also while the model works on it.</param>
    /// <returns>The answer, or why there is none.</returns>
    /// <exception cref="ArgumentException">An option cannot be.</exception>
    /// <exception cref="ObjectDisposedException">The model was disposed before the answer was done.</exception>
    public async Task<GenerationResult> AskAsync(
        string message,
        GenerationOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(message);
        GenerationResult? result = null;
        await foreach (
            GenerationUpdate update in AnswerAsync(
                    [new TemplateMessage("user", message)],
                    [],
                    options ?? new(),
                    cancellationToken
                )
                .ConfigureAwait(false)
        )
            result = update.Result;
        return result!;
    }

    /// <summary>
    /// Continues a text as it is, without a chat template. What looks like a special token in it stays text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="options">How it goes on; null for the model's own settings.</param>
    /// <param name="cancellationToken">Drops the request. Leaving the loop early does so too.</param>
    /// <returns>The parts of what comes next as soon as they are there. The last one holds the whole result.</returns>
    /// <exception cref="ArgumentException">
    /// An option cannot be, or the text is empty and the model has no token for the beginning of one.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The model was disposed before the end.</exception>
    public IAsyncEnumerable<GenerationUpdate> StreamAsync(
        string text,
        GenerationOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        ThrowIfDisposed();
        return _runner.StreamAsync(
            new GenerationPrompt([.. Tokenizer.Before, .. Tokenizer.Encode(text)]) { IsText = true },
            options ?? new(),
            cancellationToken
        );
    }

    /// <summary>
    /// The model behind the interface that hosted providers have too. Disposing the client leaves the model alone. Keep one client:
    /// it remembers what it worked out for the schemas of typed answers.
    /// </summary>
    public IChatClient AsChatClient() => new LocalChatClient(this);

    /// <summary>
    /// Waits for the running step and frees the model. Requests that are not done end with an <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
            _runner.Dispose();
    }

    /// <summary>What is wrong with options, for a message; null when they can be.</summary>
    internal string? FindMistake(GenerationOptions options) => _runner.FindMistake(options);

    /// <summary>Answers a conversation.</summary>
    /// <param name="messages">Its messages, the oldest first.</param>
    /// <param name="tools">The tools that the model reads of.</param>
    /// <param name="options">How the answer is made.</param>
    /// <param name="cancellationToken">Drops the request.</param>
    /// <returns>The parts of the answer, and last the whole result.</returns>
    internal async IAsyncEnumerable<GenerationUpdate> AnswerAsync(
        IReadOnlyList<TemplateMessage> messages,
        IReadOnlyList<TemplateTool> tools,
        GenerationOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        ThrowIfDisposed();
        if (_conversations is null)
        {
            yield return Failed(
                GenerationFailure.NoTemplate,
                $"The model '{Info.Name}' does not say how a conversation is written. {nameof(LanguageModelOptions)}.{nameof(LanguageModelOptions.ChatTemplate)} can give it a template."
            );
            yield break;
        }

        TemplatePrompt prompt = _conversations.Write(messages, tools, options.Thinking, cancellationToken);
        List<TextToken> tokens = prompt.Error is null
            ? Tokenizer.Encode(prompt.Text, prompt.Trusted, cancellationToken: cancellationToken)
            : [];
        if (tokens.Count == 0)
        {
            yield return Failed(
                GenerationFailure.Template,
                prompt.Error ?? "The chat template of the model writes nothing for these messages."
            );
            yield break;
        }

        GenerationPrompt start = new([.. tokens.Select(token => token.Token)])
        {
            StartsInReasoning = _marksReasoning && prompt.StartsInReasoning,
        };
        if (_runner.KeepsTexts)
        {
            int answer = _conversations.FindAnswerStart(prompt, messages, tools, options.Thinking, cancellationToken);
            start = start with
            {
                AnswerStart = CountBefore([answer], tokens)[0],
                TextStarts = CountBefore(prompt.MessageStarts, tokens),
                EndsWithToolResult = messages is [.., { Answered: not null }],
            };
        }

        await foreach (GenerationUpdate update in _runner.StreamAsync(start, options, cancellationToken).ConfigureAwait(false))
            yield return update;
    }

    private static LanguageModel Load(
        string path,
        Action<LanguageModelOptions>? configure,
        IProgress<ModelLoadProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        LanguageModelOptions options = new();
        configure?.Invoke(options);
        TextTokenizer? tokenizer = null;
        ConversationWriter? conversations = null;
        string? ownTemplate = null;
        GenerationRunner runner = GenerationRunner.Load(
            path,
            stored =>
            {
                tokenizer = TextTokenizer.Open(stored.Folder, options.Limits, cancellationToken);
                ownTemplate = ConversationWriter.FindTemplate(stored.Folder);
                if ((options.ChatTemplate ?? ownTemplate) is { } template)
                    conversations = ConversationWriter.Create(
                        template,
                        stored.Folder,
                        tokenizer,
                        options.Limits,
                        options.TimeProvider,
                        cancellationToken
                    );
                return tokenizer;
            },
            options,
            progress,
            cancellationToken
        );
        return new LanguageModel(runner, tokenizer!, conversations, ownTemplate is not null);
    }

    /// <summary>Counts the tokens that end before each place of a text or at it.</summary>
    /// <param name="places">The places, in rising order.</param>
    /// <param name="tokens">The tokens of the text.</param>
    private static int[] CountBefore(IEnumerable<int> places, List<TextToken> tokens)
    {
        int count = 0;
        return
        [
            .. places.Select(place =>
            {
                while (count < tokens.Count && tokens[count].End <= place)
                    count++;
                return count;
            }),
        ];
    }

    private static GenerationUpdate Failed(GenerationFailure failure, string error) =>
        new(
            "",
            IsReasoning: false,
            new GenerationResult
            {
                End = GenerationEnd.Failed,
                Error = error,
                Failure = failure,
            }
        );

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _isDisposed) != 0, this);
}
