using System.Runtime.InteropServices;
using Darkraise.Inference.Constraints;

namespace Darkraise.Inference.Running;

/// <summary>A prompt with the answer that the model has written so far.</summary>
internal sealed class GeneratedText
{
    private readonly GenerationVocabulary _vocabulary;
    private readonly GenerationRequest _request;
    private readonly TokenSampler _sampler;
    private readonly AnswerWriter _writer;
    private readonly List<int> _tokens;
    private readonly int _cachedTokens;
    private GrammarMatcher? _matcher;
    private int _next;
    private bool _isDone;
    private string? _failure;

    /// <param name="item">The request.</param>
    /// <param name="slot">Its part of the cache, with the beginning of the prompt in it.</param>
    /// <param name="vocabulary">The tokens of the model.</param>
    internal GeneratedText(WorkItem<GenerationRequest, GenerationResult> item, CacheSlot slot, GenerationVocabulary vocabulary)
    {
        Item = item;
        Slot = slot;
        _vocabulary = vocabulary;
        _request = item.Request;
        _tokens = [.. _request.Prompt.Tokens];
        _cachedTokens = slot.Tokens.Count;
        _sampler = new TokenSampler(_request.Sampling, _request.Options.Seed);
        _writer = new AnswerWriter(vocabulary, _request.Options.StopTexts, (text, isReasoning) =>
            _request.Updates.Writer.TryWrite(new GenerationUpdate(text, isReasoning, null))
        );
        if (_request.Prompt.IsText)
            _writer.GoOnFrom(_tokens[^1]);
        if (_request.Prompt.StartsInReasoning)
            _writer.BeginReasoning();
        BeginConstraint();
    }

    internal WorkItem<GenerationRequest, GenerationResult> Item { get; }

    internal CacheSlot Slot { get; }

    /// <summary>Whether the caller gave up while the next token was chosen, so that there is none.</summary>
    internal bool IsDropped { get; private set; }

    /// <summary>The tokens that the model has not read yet.</summary>
    internal ReadOnlySpan<int> Unread => CollectionsMarshal.AsSpan(_tokens)[Slot.Tokens.Count..];

    private int AnswerTokens => _tokens.Count - _request.Prompt.Tokens.Length;

    /// <summary>Notes that the model has read the next tokens, whose keys and values are in the cache now.</summary>
    internal void MarkRead(int count) => Slot.Tokens.AddRange(Unread[..count]);

    /// <summary>Chooses the next token. Other texts can do so at the same time.</summary>
    /// <param name="logits">The logits of the last token, which are changed.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal void Choose(Span<float> logits, CancellationToken cancellationToken)
    {
        logits = logits[.._vocabulary.Tokenizer.VocabularySize];
        foreach (int token in _vocabulary.Unwritten)
            logits[token] = float.NegativeInfinity;
        // The constraint is for the answer, so the model may not end before it.
        if (_matcher is not null && _writer.IsReasoning)
        {
            foreach (int token in _vocabulary.Ends)
                logits[token] = float.NegativeInfinity;
        }

        _sampler.Penalize(logits, CollectionsMarshal.AsSpan(_tokens));
        _next = _sampler.Draw(logits);
        if (_next < 0)
            _failure = "The model failed: what it gives for the next token are no numbers.";
        else if (_matcher is not null && !_writer.IsReasoning && !BeginsReasoning(_next) && !_matcher.TryAccept(_next))
            ChooseAllowed(logits, _matcher, cancellationToken);
    }

    /// <summary>Adds the chosen token.</summary>
    /// <param name="contextLength">The most tokens that the text may have.</param>
    /// <returns>The answer when it is done; else null.</returns>
    internal GenerationResult? Advance(int contextLength)
    {
        if (_failure is not null)
            return Finish(GenerationEnd.Failed) with { Error = _failure, Failure = GenerationFailure.Model };
        if (_isDone || _vocabulary.Ends.Contains(_next))
            return Finish(GenerationEnd.Complete);

        _tokens.Add(_next);
        bool wasReasoning = _writer.IsReasoning;
        if (_writer.Write(_next))
            return ToResult(GenerationEnd.StopText);
        if (wasReasoning && !_writer.IsReasoning)
            BeginConstraint();
        GenerationEnd? limit =
            AnswerTokens == _request.Options.MaxTokens ? GenerationEnd.TokenLimit
            : _tokens.Count == contextLength ? GenerationEnd.ContextFull
            : null;
        if (limit is not { } end)
            return null;
        // Nothing is cut off when nothing could follow.
        return Finish(_matcher is { IsFinished: true } ? GenerationEnd.Complete : end);
    }

    /// <summary>The answer up to here, with the reason why it ends here.</summary>
    internal GenerationResult Fail(Exception failure) => GenerationQueue.ToResult(failure, Finish(GenerationEnd.Failed));

    private bool BeginsReasoning(int token) => token == _vocabulary.ReasoningStart && _writer.CanReason;

    private void BeginConstraint() => _matcher = _request.Options.Constraint?.Match(_vocabulary.TrieFor(CancellationToken.None));

    private void ChooseAllowed(Span<float> logits, GrammarMatcher matcher, CancellationToken cancellationToken)
    {
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _request.CancellationToken
        );
        bool canGoOn;
        try
        {
            canGoOn = matcher.Apply(logits, either.Token);
        }
        catch (OperationCanceledException) when (_request.CancellationToken.IsCancellationRequested)
        {
            IsDropped = true;
            return;
        }

        _next = canGoOn ? _sampler.Draw(logits) : -1;
        // A model without an end cannot say that it is done.
        if (!canGoOn && matcher.IsComplete)
            _isDone = true;
        else if (_next < 0 || !matcher.TryAccept(_next))
            _failure = "The model failed: its vocabulary cannot write what the constraint asks for next.";
    }

    private GenerationResult Finish(GenerationEnd end)
    {
        _writer.End();
        return ToResult(end);
    }

    private GenerationResult ToResult(GenerationEnd end) =>
        new()
        {
            Text = _writer.Answer,
            Reasoning = _writer.Reasoning,
            End = end,
            PromptTokens = _request.Prompt.Tokens.Length,
            CachedTokens = _cachedTokens,
            AnswerTokens = AnswerTokens,
        };
}
