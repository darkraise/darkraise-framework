using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Llm;

/// <summary>A value, or why there is none.</summary>
public sealed record LlmResult<T>
{
    /// <summary>Whether there is a value.</summary>
    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccessful => Error is null;

    /// <summary>The value.</summary>
    public T? Value { get; init; }

    /// <summary>What went wrong, or null.</summary>
    public LlmError? Error { get; init; }
}
