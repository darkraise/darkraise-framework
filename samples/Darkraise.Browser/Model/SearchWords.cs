namespace Darkraise.Browser.Model;

/// <summary>The words of a text that is looked for among pages.</summary>
internal readonly struct SearchWords
{
    // What a person types; the rest of a pasted text finds nothing more.
    private const int MaxText = 200;

    private readonly string[] _words;
    private readonly bool _isAscii;

    public SearchWords(string text)
    {
        text = text.Trim();
        _words = text[..Math.Min(text.Length, MaxText)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        _isAscii = Array.TrueForAll(_words, word => System.Text.Ascii.IsValid(word));
    }

    /// <summary>Gets the words.</summary>
    public IReadOnlyList<string> All => _words;

    /// <summary>Gets whether every word is in the title or the address of a page, whatever its case.</summary>
    public bool AreIn(string title, string address)
    {
        string? readable = null;
        foreach (string word in _words)
        {
            if (Has(title, word) || Has(address, word))
                continue;
            // The letters of other languages stand encoded in an address.
            if (_isAscii || !Has(readable ??= Readable(address), word))
                return false;
        }
        return true;
    }

    private static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);

    private static string Readable(string address) => Uri.UnescapeDataString(DisplayText.Address(address));
}
