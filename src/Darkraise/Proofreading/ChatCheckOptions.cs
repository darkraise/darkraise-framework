using Darkraise.Llm;

namespace Darkraise.Proofreading;

/// <summary>Settings of a <see cref="ChatCheck"/>, which reads them once, when it is made.</summary>
public sealed class ChatCheckOptions
{
    /// <summary>What the model should know of the text, such as "A novel of 1890; old spellings are meant".</summary>
    public string Instructions { get; set; } = "";

    /// <summary>
    /// The share of the words that an answer may change. One that changes more is a text of the model's own, and is thrown away.
    /// Unless the share is 0, one word may always change.
    /// </summary>
    public double MaxChangedShare { get; set; } = 0.3;

    /// <summary>The <see cref="TextIssue.Confidence"/> of every issue, because a model that writes says no probability.</summary>
    public float Confidence { get; set; } = 0.5f;

    /// <summary>The requests that run at the same time.</summary>
    public int MaxParallel { get; set; } = 4;

    /// <summary>
    /// How the model answers: its reasoning, its sampling and the rest. The instructions belong into <see cref="Instructions"/>, and
    /// tools and an output format have no place here, so those three stay unset.
    /// </summary>
    public ChatOptions Chat { get; set; } = new();
}
