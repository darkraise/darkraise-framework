namespace Darkraise.Llm;

/// <summary>How much a model thinks before it answers. A provider without a level gets the next lower one it has, with a warning.</summary>
public enum ReasoningEffort
{
    /// <summary>Not at all. Some models cannot, and answer with an error.</summary>
    None,

    /// <summary>As little as possible.</summary>
    Minimal,

    /// <summary>A little.</summary>
    Low,

    /// <summary>A moderate amount.</summary>
    Medium,

    /// <summary>A lot.</summary>
    High,

    /// <summary>More than <see cref="High"/>.</summary>
    ExtraHigh,

    /// <summary>As much as the model can.</summary>
    Maximum,
}
