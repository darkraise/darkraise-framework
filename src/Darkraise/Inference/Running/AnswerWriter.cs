using System.Text;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference.Running;

/// <summary>
/// Turns the tokens of an answer into its text as they come, apart from the reasoning before it, and finds the texts that end
/// it. Not thread-safe.
/// </summary>
/// <param name="vocabulary">The tokens.</param>
/// <param name="stopTexts">Texts that end the answer, none of them empty.</param>
/// <param name="push">Gets each part of the text when it is sure, and whether it is reasoning.</param>
internal sealed class AnswerWriter(GenerationVocabulary vocabulary, IReadOnlyList<string> stopTexts, Action<string, bool> push)
{
    private readonly TokenTextWriter _tokens = new(vocabulary.Tokenizer, skipsControl: true);
    private readonly StringBuilder _answer = new();
    private StringBuilder? _reasoning;

    // Of the answer what may begin a stop text or come before the reasoning, and of the reasoning the white space that may be
    // its end.
    private string _held = "";

    /// <summary>Whether the next token belongs to the reasoning.</summary>
    internal bool IsReasoning { get; private set; }

    /// <summary>Whether the model can begin to think, which it only does once and first.</summary>
    internal bool CanReason => _reasoning is null && _answer.Length == 0 && string.IsNullOrWhiteSpace(_held);

    internal string Answer => _answer.ToString();

    /// <summary>Null when there was none.</summary>
    internal string? Reasoning => _reasoning?.ToString();

    /// <summary>Tells that a text comes before the first token, so that the space between them stays.</summary>
    /// <param name="token">The last token of that text.</param>
    internal void GoOnFrom(int token) => _tokens.Write(token);

    internal void BeginReasoning()
    {
        IsReasoning = true;
        _reasoning = new StringBuilder();
        _held = "";
    }

    /// <summary>Takes the next token.</summary>
    /// <returns>Whether a stop text ends the answer with it.</returns>
    internal bool Write(int token)
    {
        if (!IsReasoning && token == vocabulary.ReasoningStart && CanReason)
        {
            BeginReasoning();
            return false;
        }

        if (!IsReasoning)
            return WriteAnswer(_tokens.Write(token));
        if (token != vocabulary.ReasoningEnd)
        {
            WriteReasoning(_tokens.Write(token));
            return false;
        }

        WriteReasoning(_tokens.End());
        _held = "";
        IsReasoning = false;
        return false;
    }

    /// <summary>Writes what was held back, because no other token comes.</summary>
    internal void End()
    {
        string last = _tokens.End();
        if (IsReasoning)
            WriteReasoning(last);
        else if (!WriteAnswer(last))
            Push(_answer, _held);
        _held = "";
    }

    private void WriteReasoning(string text)
    {
        text = _held + text;
        if (_reasoning!.Length == 0)
            text = text.TrimStart();
        string written = text.TrimEnd();
        _held = text[written.Length..];
        Push(_reasoning, written);
    }

    private bool WriteAnswer(string text)
    {
        // The line breaks between the reasoning and the answer belong to neither.
        if (_reasoning is not null && _answer.Length == 0 && _held.Length == 0)
            text = text.TrimStart('\r', '\n');
        if (text.Length == 0)
            return false;
        _held += text;
        int end = -1;
        foreach (string stop in stopTexts)
        {
            int found = _held.IndexOf(stop, StringComparison.Ordinal);
            if (found >= 0 && (end < 0 || found < end))
                end = found;
        }

        // White space before the mark of the reasoning is no part of the answer.
        int sure =
            end >= 0 ? end
            : vocabulary.ReasoningStart >= 0 && CanReason ? 0
            : _held.Length - CountBeginning();
        Push(_answer, _held[..sure]);
        _held = end >= 0 ? "" : _held[sure..];
        return end >= 0;
    }

    /// <summary>The length of the longest end of what is held that a stop text begins with.</summary>
    private int CountBeginning()
    {
        int longest = 0;
        foreach (string stop in stopTexts)
        {
            for (int length = Math.Min(stop.Length - 1, _held.Length); length > longest; length--)
            {
                if (_held.AsSpan(_held.Length - length).SequenceEqual(stop.AsSpan(0, length)))
                    longest = length;
            }
        }

        return longest;
    }

    private void Push(StringBuilder part, string text)
    {
        if (text.Length == 0)
            return;
        part.Append(text);
        push(text, IsReasoning);
    }
}
