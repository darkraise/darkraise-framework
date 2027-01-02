namespace Darkraise.Inference.Tokenization;

/// <summary>A piece of a text.</summary>
/// <param name="Token">Its number.</param>
/// <param name="Length">The bytes of the text that it stands for.</param>
internal readonly record struct TokenPiece(int Token, int Length);

/// <summary>Cuts a word into the tokens of a vocabulary. Thread-safe.</summary>
internal abstract class TokenModel
{
    /// <summary>
    /// Adds the pieces of a word in UTF-8, which cover it from its first byte to its last. A piece with the token -1 is one
    /// that the vocabulary has no token for, not even for what is unknown.
    /// </summary>
    internal abstract void Encode(ReadOnlySpan<byte> word, List<TokenPiece> pieces, CancellationToken cancellationToken);
}

/// <summary>
/// The pieces of the words that were cut last. A word has one place, which the next one with the same hash takes over, so the
/// memory is bounded and no lock is needed.
/// </summary>
internal sealed class WordCache
{
    /// <summary>A longer word is rare, and not worth its memory.</summary>
    internal const int LongestWord = 64;

    private const int Places = 65_536;

    private readonly Entry?[] _entries = new Entry?[Places];

    internal TokenPiece[]? Find(ReadOnlySpan<byte> word) =>
        Volatile.Read(ref _entries[PlaceOf(word)]) is { } entry && word.SequenceEqual(entry.Word) ? entry.Pieces : null;

    internal void Add(ReadOnlySpan<byte> word, ReadOnlySpan<TokenPiece> pieces) =>
        Volatile.Write(ref _entries[PlaceOf(word)], new Entry(word.ToArray(), pieces.ToArray()));

    private static int PlaceOf(ReadOnlySpan<byte> word)
    {
        uint hash = 2_166_136_261;
        foreach (byte value in word)
            hash = (hash ^ value) * 16_777_619;
        return (int)((hash ^ (hash >> 16)) % Places);
    }

    private sealed record Entry(byte[] Word, TokenPiece[] Pieces);
}
