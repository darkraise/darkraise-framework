using System.Threading.Channels;
using Darkraise.Inference.Architectures;

namespace Darkraise.Inference.Running;

/// <summary>What a language model goes on from.</summary>
/// <param name="Tokens">The tokens, at least one.</param>
internal sealed record GenerationPrompt(int[] Tokens)
{
    /// <summary>Whether the mark that begins the reasoning is its end.</summary>
    internal bool StartsInReasoning { get; init; }

    /// <summary>Whether it is a text that goes on, and not a question that the answer is a text of its own to.</summary>
    internal bool IsText { get; init; }
}

/// <summary>A prompt that was checked, with what is wanted of its answer.</summary>
/// <param name="Prompt">The prompt, which leaves room for an answer.</param>
/// <param name="Options">What the caller asked for.</param>
/// <param name="Sampling">How tokens are drawn, with the settings of the model where the caller has none.</param>
/// <param name="CancellationToken">Ends the work on it.</param>
internal sealed record GenerationRequest(
    GenerationPrompt Prompt,
    GenerationOptions Options,
    SamplingSettings Sampling,
    CancellationToken CancellationToken
)
{
    /// <summary>The parts of the answer as they come.</summary>
    internal Channel<GenerationUpdate> Updates { get; } =
        Channel.CreateUnbounded<GenerationUpdate>(new UnboundedChannelOptions { SingleReader = true });
}

/// <summary>The queue of a language model.</summary>
/// <param name="run">Answers what waits. It is only called on the thread of the queue.</param>
internal sealed class GenerationQueue(Action<IWork<GenerationRequest, GenerationResult>, CancellationToken> run)
    : WorkQueue<GenerationRequest, GenerationResult>(run)
{
    /// <summary>Adds a request. The task ends when its answer does, with a result also when the model failed.</summary>
    internal Task<GenerationResult> Add(GenerationRequest request) => Enqueue([request])[0];

    /// <summary>The result of a request whose model failed.</summary>
    /// <param name="failure">The reason.</param>
    /// <param name="before">What there was before.</param>
    internal static GenerationResult ToResult(Exception failure, GenerationResult before) =>
        before with
        {
            End = GenerationEnd.Failed,
            Error = $"The model failed: {failure.Message}",
            Failure = GenerationFailure.Model,
        };

    /// <summary>Whether an exception is a failure of the model, which is a result and none for the caller.</summary>
    internal static bool IsFailure(Exception exception) => exception is NotFiniteNumberException or ComputeDeviceException;

    protected override int LengthOf(GenerationRequest request) => request.Prompt.Tokens.Length;

    protected override CancellationToken TokenOf(GenerationRequest request) => request.CancellationToken;

    protected override GenerationResult? ResultOf(GenerationRequest request, Exception failure) =>
        IsFailure(failure) ? ToResult(failure, new GenerationResult { PromptTokens = request.Prompt.Tokens.Length }) : null;
}
