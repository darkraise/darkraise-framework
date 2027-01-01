namespace Darkraise.Inference.NGrams;

/// <summary>
/// Goes through a sentence word by word. It remembers the last words that a longer sequence of the model can begin with, and the
/// backoff of each sequence that ends with them.
/// </summary>
internal ref struct NgramScorer
{
    private readonly NgramStore _store;

    // The last word first.
    private readonly Span<uint> _context;

    // Of the last word, the last two and so on.
    private readonly Span<float> _backoffs;
    private readonly Span<float> _next;
    private int _length;

    /// <param name="store">The tables, which the caller keeps.</param>
    /// <param name="words">Room for one number for each word of the longest sequence.</param>
    /// <param name="backoffs">Room for two.</param>
    internal NgramScorer(NgramStore store, Span<uint> words, Span<float> backoffs)
    {
        _store = store;
        _context = words;
        _backoffs = backoffs[..(backoffs.Length / 2)];
        _next = backoffs[(backoffs.Length / 2)..];
        Next(store.FindWord(NgramWords.StartHash), out _);
    }

    /// <summary>The logarithm of the probability of a word after those before it.</summary>
    /// <param name="word">The word.</param>
    /// <param name="matched">The length of the longest sequence of the model that ends with the word.</param>
    internal unsafe float Next(uint word, out int matched)
    {
        int order = _store.Order;
        float* values = _store.Find(1, word);
        float probability = values[0];
        _next[0] = values[1];
        matched = 1;
        ulong key = word;
        // A negative number says that no word can stand before the sequence.
        while (matched <= _length && !float.IsNegative(probability))
        {
            key = KenLmFormat.Combine(key, _context[matched - 1]);
            values = _store.Find(matched + 1, key);
            if (values is null)
                break;
            probability = values[0];
            matched++;
            if (matched < order)
                _next[matched - 1] = values[1];
        }

        float sum = -MathF.Abs(probability);
        for (int i = matched - 1; i < _length; i++)
            sum += _backoffs[i];

        int length = Math.Min(matched, order - 1);
        while (length > 0 && _next[length - 1] == 0 && float.IsNegative(_next[length - 1]))
            length--;
        for (int i = length - 1; i > 0; i--)
            _context[i] = _context[i - 1];
        _context[0] = word;
        _next[..length].CopyTo(_backoffs);
        _length = length;
        return sum;
    }
}
