using System.Buffers;
using System.Runtime.InteropServices;
using Darkraise.Inference.Constraints;

namespace Darkraise.Inference.Running;

/// <summary>Whether an answer calls tools.</summary>
internal enum ToolUse
{
    /// <summary>The model decides.</summary>
    Free,

    /// <summary>It begins with a call.</summary>
    Required,

    /// <summary>The model reads of the tools and can call none.</summary>
    Banned,
}

/// <summary>The tools of a request.</summary>
/// <param name="Use">Whether they are called.</param>
/// <param name="Grammar">What a call looks like; null when there can be none.</param>
/// <param name="IsSingle">Whether an answer has one call at most.</param>
internal sealed record ToolRules(ToolUse Use, ToolGrammar? Grammar, bool IsSingle);

/// <summary>
/// Follows the calls of tools in one answer: finds where a call begins, holds it to its grammar and reads it. Only tokens that the
/// model wrote in this answer begin one. Not thread-safe.
/// </summary>
/// <param name="rules">The tools.</param>
/// <param name="vocabulary">The tokens of the model, which has those that the form of the calls needs.</param>
/// <param name="tokens">The prompt with the answer so far.</param>
internal sealed class GeneratedCalls(ToolRules rules, GenerationVocabulary vocabulary, List<int> tokens)
{
    private enum Place
    {
        Text,

        /// <summary>In what can still become a call without marks.</summary>
        Opening,

        /// <summary>Before the mark of a call that has to come.</summary>
        Due,

        Call,
        Behind,
    }

    private GrammarMatcher? _matcher;
    private Place _place;

    // Where the opening or the call begins among the tokens.
    private int _start;
    private bool _hasLineBreak;

    /// <summary>Whether the model may not end the answer before it has called a tool.</summary>
    internal bool IsRequired => rules.Use == ToolUse.Required;

    /// <summary>Whether a call has begun and is not complete.</summary>
    internal bool IsOpen => _place == Place.Call;

    /// <summary>Whether a grammar holds the answer here, or what it has so far can still become a call.</summary>
    internal bool IsHolding =>
        _place is Place.Due or Place.Call or Place.Behind || (_place == Place.Opening && tokens.Count > _start);

    /// <summary>Whether the model can still think first.</summary>
    internal bool CanReason =>
        _place switch
        {
            Place.Call => !rules.Grammar!.HasMarks && tokens.Count == _start,
            Place.Behind => false,
            _ => true,
        };

    /// <summary>Whether the answer has all the calls that it can have.</summary>
    internal bool IsFinished => _place == Place.Behind && (rules.IsSingle || !rules.Grammar!.HasMarks);

    /// <summary>What of the text has to wait, because a call may follow it.</summary>
    internal HeldText Held =>
        _place == Place.Opening ? HeldText.All
        : rules.Grammar is { HasMarks: true } ? HeldText.WhiteSpace
        : HeldText.None;

    /// <summary>Tells that the answer itself comes later.</summary>
    internal void BeginReasoning() => _place = Place.Text;

    /// <summary>Tells that the next token is the first one of the answer itself.</summary>
    internal void BeginAnswer()
    {
        if (rules.Grammar is not { } grammar)
            return;
        _start = tokens.Count;
        if (grammar.HasMarks)
            _place = IsRequired ? Place.Due : Place.Text;
        else if (IsRequired)
            BeginCall();
        else
            (_place, _matcher) = (Place.Opening, Match(grammar.Opening!));
    }

    /// <summary>Takes the chance from the tokens that the rules ban everywhere.</summary>
    internal void Ban(Span<float> logits)
    {
        if (rules.Use == ToolUse.Banned && vocabulary.CallStart >= 0)
            logits[vocabulary.CallStart] = float.NegativeInfinity;
    }

    /// <summary>Looks at the token that was drawn for the answer.</summary>
    /// <param name="token">The token. Where only one can come, it becomes that one.</param>
    /// <param name="logits">The logits that it was drawn from.</param>
    /// <param name="matcher">What holds the answer here; null behind a call, where the logits of all that can come are kept.</param>
    /// <returns>Whether the token can come; else another one has to be drawn.</returns>
    internal bool TryAccept(ref int token, Span<float> logits, out GrammarMatcher? matcher)
    {
        matcher = null;
        switch (_place)
        {
            case Place.Opening:
                // A control token writes nothing, and is before the text that it announces.
                if (token == vocabulary.CallHint && tokens.Count == _start)
                    return true;
                if (!_matcher!.TryAccept(token))
                    _place = Place.Text;
                if (_place == Place.Text || !_matcher.IsComplete)
                    return true;
                BeginCall();
                break;
            case Place.Due:
                token = vocabulary.CallStart;
                return true;
            case Place.Call when _matcher!.IsFinished:
                token = vocabulary.CallEnd;
                return true;
            case Place.Call:
                break;
            case Place.Behind:
                if (MayFollow(token))
                    return true;
                for (int other = 0; other < logits.Length; other++)
                {
                    if (!MayFollow(other))
                        logits[other] = float.NegativeInfinity;
                }

                return false;
            default:
                return true;
        }

        matcher = _matcher;
        return _matcher!.TryAccept(token);
    }

    /// <summary>Takes the token that was added to the answer.</summary>
    /// <param name="token">The token.</param>
    /// <param name="call">The call that is complete with it, or null.</param>
    /// <returns>Whether the token belongs to calls, and so is no text.</returns>
    internal bool Take(int token, out ToolCall? call)
    {
        call = null;
        switch (_place)
        {
            case Place.Call
                when rules.Grammar!.HasMarks ? token == vocabulary.CallEnd && _matcher!.IsFinished : _matcher!.IsFinished:
                call = Read();
                (_place, _hasLineBreak) = (Place.Behind, false);
                return true;
            case Place.Call:
                return true;
            case Place.Behind when token != vocabulary.CallStart:
                _hasLineBreak = true;
                return true;
        }

        if (rules.Grammar is not { HasMarks: true } || token != vocabulary.CallStart)
            return false;
        _start = tokens.Count;
        BeginCall();
        return true;
    }

    /// <summary>Begins to hold the answer to a call, of which the tokens from the start on are there.</summary>
    private void BeginCall()
    {
        _place = Place.Call;
        _matcher = Match(rules.Grammar!.Call);
        foreach (int token in CollectionsMarshal.AsSpan(tokens)[_start..])
        {
            // All but the sign before a call is taken, because the opening has the same rules.
            _matcher.TryAccept(token);
        }
    }

    private GrammarMatcher Match(OutputConstraint constraint) => constraint.Match(vocabulary.TrieFor(CancellationToken.None));

    /// <summary>Whether a token can stand behind a complete call: a line break and the mark of the next one, or the end.</summary>
    private bool MayFollow(int token) =>
        vocabulary.Ends.Contains(token) || token == (_hasLineBreak ? vocabulary.CallStart : vocabulary.LineBreak);

    private ToolCall Read()
    {
        ArrayBufferWriter<byte> call = new();
        Range written = _start..(rules.Grammar!.HasMarks ? tokens.Count - 1 : tokens.Count);
        foreach (int token in CollectionsMarshal.AsSpan(tokens)[written])
        {
            if (!vocabulary.Tokenizer.IsControl(token) && vocabulary.Tokenizer.BytesOf(token) is { } bytes)
                call.Write(bytes);
        }

        return rules.Grammar.Read(call.WrittenSpan);
    }
}
