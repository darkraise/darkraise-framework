using System.Runtime.CompilerServices;

namespace Darkraise.Inference.Templates;

/// <summary>Ends the rendering of a template; <see cref="ChatTemplate.Render"/> makes it the prompt's error.</summary>
/// <param name="message">What went wrong, as the end of a sentence on the template, or the template's own words.</param>
/// <param name="isRefusal">Whether the template itself refuses the messages.</param>
internal sealed class TemplateFailure(string message, bool isRefusal = false) : Exception(message)
{
    internal bool IsRefusal => isRefusal;
}

/// <summary>What one rendering may still use, because a template comes from a download and can be endless.</summary>
internal sealed class TemplateBudget(CancellationToken cancellationToken)
{
    internal const int MaxSteps = 1_000_000;

    /// <summary>What a run of a <see cref="MarkedText"/> costs, in characters.</summary>
    internal const int CharactersOfARun = 16;

    // So a million steps allocate half a gigabyte at most.
    private const int CharactersPerStep = 256;

    // Holds back a macro that calls itself, and an expression with hundreds of operators in a row.
    private const int MaxDepth = 256;

    private long _characters;
    private int _steps;
    private int _depth;

    internal void Spend(long steps = 1)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (steps > MaxSteps - _steps)
            throw new TemplateFailure($"it takes more than {MaxSteps} steps");
        _steps += (int)steps;
    }

    /// <summary>Pays for characters that are copied or compared. Few of them add up until they make a step.</summary>
    internal void SpendText(long characters)
    {
        _characters += characters;
        if (_characters < CharactersPerStep)
            return;
        Spend(_characters / CharactersPerStep);
        _characters %= CharactersPerStep;
    }

    /// <summary>Pays for a search, whose worst case compares the whole <paramref name="wanted"/> text at every place.</summary>
    internal void SpendSearch(string text, string wanted) => SpendText((long)text.Length * Math.Max(1, wanted.Length));

    internal void Enter()
    {
        // A caller can have used most of a small stack before, and running out of it would end the process.
        if (++_depth > MaxDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new TemplateFailure("it nests too deep");
    }

    internal void Leave() => _depth--;
}
