namespace Darkraise.Inference;

/// <summary>How a <see cref="LanguageModel"/> is loaded.</summary>
public sealed class LanguageModelOptions : ModelLoadOptions
{
    /// <summary>The most tokens of one text, prompt and answer together; null for the model's own limit, and at most 4096.</summary>
    public int? ContextLength { get; set; }

    /// <summary>
    /// The texts that run at the same time; others wait. Memory is reserved for all of them, and fewer run when it is too small,
    /// which <see cref="ComputeDevice.FallbackReason"/> says.
    /// </summary>
    public int MaxSequences { get; set; } = 4;

    /// <summary>
    /// The threads on the processor for steps of a few tokens, which wait for memory more than they compute; 0, the default, takes
    /// 4 at most.
    /// </summary>
    public int GenerationThreads { get; set; }

    /// <summary>A template for conversations, in the language Jinja, in place of the model's own; null for that one.</summary>
    public string? ChatTemplate { get; set; }

    /// <summary>The clock that templates read, which write the date of today.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;
}
