namespace Darkraise.Inference.Tokenization;

/// <summary>Takes the longest token that a word begins with, and then the longest that continues it, as BERT does.</summary>
/// <param name="beginnings">The tokens that begin a word.</param>
/// <param name="continuations">The tokens that continue one, without the sign for it.</param>
/// <param name="unknown">The token of a word that cannot be cut to its end.</param>
/// <param name="longestWord">A word of more characters is unknown.</param>
internal sealed class WordPieceModel(ByteTrie beginnings, ByteTrie continuations, int unknown, int longestWord) : TokenModel
{
    internal override void Encode(ReadOnlySpan<byte> word, List<TokenPiece> pieces, CancellationToken cancellationToken)
    {
        int before = pieces.Count;
        int characters = 0;
        // The bytes that continue a character do not count.
        foreach (byte value in word)
            characters += (value & 0xC0) != 0x80 ? 1 : 0;
        bool isKnown = characters <= longestWord;
        for (int start = 0; isKnown && start < word.Length; )
        {
            int length = (start == 0 ? beginnings : continuations).LongestPrefix(word[start..], out int token);
            pieces.Add(new TokenPiece(token, length));
            start += length;
            isKnown = length > 0;
        }

        if (isKnown)
            return;
        pieces.RemoveRange(before, pieces.Count - before);
        pieces.Add(new TokenPiece(unknown, word.Length));
    }
}
