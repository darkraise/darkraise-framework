namespace Darkraise.Inference.Running;

/// <summary>
/// Answers requests, several at the same time. Each step reads the last token of every text that is being written and then
/// pieces of the prompts that are still to be read, the oldest first. What shares a step changes no answer. One thread uses it.
/// </summary>
/// <param name="model">The model.</param>
/// <param name="vocabulary">Its tokens.</param>
internal sealed class GenerationScheduler(GenerationModel model, GenerationVocabulary vocabulary)
{
    private readonly KeyValueCache _cache = new(
        model.Sizes.Sequences,
        model.CopyRows,
        model.KeepsTexts ? new TextCells(model.Sizes.Cells) : null
    );

    // In the order in which they came.
    private readonly List<GeneratedText> _texts = [];

    // The texts of a step with the tokens that are read of each, and those whose next token is chosen.
    private readonly List<(GeneratedText Text, int Count)> _parts = [];
    private readonly List<GeneratedText> _chosen = [];

    /// <summary>Answers what waits, and takes more whenever a slot is free, until nothing is left.</summary>
    /// <param name="work">The requests, each checked.</param>
    /// <param name="cancellationToken">Ends everything at the next step.</param>
    internal void Run(IWork<GenerationRequest, GenerationResult> work, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                foreach (GeneratedText text in _texts.FindAll(text => text.Item.Task.IsCompleted))
                    Remove(text);
                TakeMore(work);
                if (_texts.Count == 0)
                    return;
                Step(cancellationToken);
            }
        }
        catch (Exception e) when (GenerationQueue.IsFailure(e))
        {
            foreach (GeneratedText text in _texts)
            {
                text.Item.Finish(text.Fail(e));
                _cache.Forget(text.Slot);
            }

            throw;
        }
        finally
        {
            foreach (GeneratedText text in _texts)
                _cache.Free(text.Slot);
            _texts.Clear();
        }
    }

    private void TakeMore(IWork<GenerationRequest, GenerationResult> work)
    {
        int free = _cache.FreeSlots;
        if (free == 0)
            return;
        foreach (WorkItem<GenerationRequest, GenerationResult> item in work.Take(_ => free-- > 0))
        {
            GenerationPrompt prompt = item.Request.Prompt;
            CacheSlot slot = _cache.Take(prompt.Tokens);
            try
            {
                _texts.Add(
                    new GeneratedText(item, slot, vocabulary)
                    {
                        Saves = model.KeepsTexts ? prompt.FindSaves(slot.Tokens.Count, slot.Known) : [],
                    }
                );
            }
            catch
            {
                _cache.Free(slot);
                throw;
            }
        }
    }

    private void Step(CancellationToken cancellationToken)
    {
        PlanStep();
        // When a part is read again, the rows of the cache are written again, and the cells that it reads are as before.
        SharedStep.Run(
            _parts,
            parts => Read(parts, cancellationToken),
            (part, failure) => End(part.Text, part.Text.Fail(failure))
        );
    }

    private void Read(List<(GeneratedText Text, int Count)> parts, CancellationToken cancellationToken)
    {
        int rows = parts.Sum(part => part.Count);
        bool hasWorked = false;
        try
        {
            FillInputs(parts, rows);
            model.Run(rows, _chosen.Count, parts.Count, cancellationToken);
            hasWorked = true;
        }
        finally
        {
            foreach ((GeneratedText text, _) in parts)
                _cache.EndStep(text.Slot, hasWorked);
        }

        foreach ((GeneratedText text, int count) in parts)
        {
            text.MarkRead(count);
            if (text.Saves.Contains(text.Slot.Tokens.Count))
                _cache.Save(text.Slot, text.Item.Request.Prompt.EndsWithToolResult);
        }

        if (_chosen.Count == 0)
            return;

        model.RunOnHost(_chosen.Count, i => _chosen[i].Choose(model.LogitsOf(i), cancellationToken));
        foreach (GeneratedText text in _chosen)
        {
            if (text.IsDropped)
                End(text, null);
            else if (text.Advance(model.Sizes.ContextLength) is { } result)
                End(text, result);
        }
    }

    private void End(GeneratedText text, GenerationResult? result)
    {
        // What made the model fail may lie in the cache.
        if (result is { IsSuccess: false })
            _cache.Forget(text.Slot);
        Remove(text);
        text.Item.Finish(result);
    }

    /// <summary>Divides the rows of a step among the texts.</summary>
    private void PlanStep()
    {
        _parts.Clear();
        int left = model.Sizes.StepRows;
        foreach (GeneratedText text in _texts)
        {
            if (text.Unread.Length == 1 && left > 0)
                Add(text, 1);
        }

        if (_parts.Count > 0)
            left = Math.Min(left, model.Sizes.PromptRows);
        foreach (GeneratedText text in _texts)
        {
            if (text.Unread.Length > 1 && left > 0)
                Add(text, Math.Min(left, text.Readable));
        }

        void Add(GeneratedText text, int count)
        {
            _parts.Add((text, count));
            left -= count;
        }
    }

    private void FillInputs(List<(GeneratedText Text, int Count)> parts, int rows)
    {
        _chosen.Clear();
        GenerationInputs inputs = model.InputsFor(rows);
        int row = 0,
            run = 0;
        foreach ((GeneratedText text, int count) in parts)
        {
            if (model.KeepsTexts)
            {
                _cache.BeginStep(text.Slot);
                ReadOnlySpan<int> places = [row, count, text.Slot.Cell, text.Slot.NextCell];
                places.CopyTo(inputs.Runs[(4 * run++)..]);
            }

            ReadOnlySpan<int> tokens = text.Unread;
            int first = text.Slot.Index * model.Sizes.ContextLength;
            for (int i = 0; i < count; i++, row++)
            {
                int position = text.Slot.Tokens.Count + i;
                inputs.Ids[row] = tokens[i];
                inputs.Positions[row] = position;
                inputs.CacheRows[row] = first + position;
                inputs.Ranges[2 * row] = first;
                inputs.Ranges[2 * row + 1] = position + 1;
            }

            if (count == tokens.Length)
            {
                inputs.Chosen[_chosen.Count] = row - 1;
                _chosen.Add(text);
            }
        }
    }

    private void Remove(GeneratedText text)
    {
        _texts.Remove(text);
        _cache.Free(text.Slot);
    }
}
