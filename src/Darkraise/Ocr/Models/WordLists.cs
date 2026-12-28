namespace Darkraise.Ocr.Models;

/// <summary>How a word was put together; a higher one is better known.</summary>
internal enum WordOrigin : byte
{
    None,
    Punctuation,
    Network,
    Number = 6,
    Dictionary = 8,
}

/// <summary>How far a word has come in a graph, and in that of the punctuation around it.</summary>
internal readonly record struct WordPosition(int Graph, long Edge, int Punctuation, long PunctuationEdge, bool IsBehind);

/// <summary>The words that a model knows, after <c>Dict</c> of Tesseract 5.5.0.</summary>
internal sealed class WordLists
{
    private const int None = -1;

    // Many more than any language has at once.
    private const int MostPositions = 256;

    private readonly WordGraph[] _graphs;
    private readonly CharacterSet _characters;

    private WordLists(WordGraph[] graphs, CharacterSet characters)
    {
        _graphs = graphs;
        _characters = characters;
        int punctuation = Array.FindIndex(graphs, graph => graph.Kind == WordGraphKind.Punctuation);
        // The graph of punctuation has the words in it, when it has a place where they stand.
        bool leadsToWords =
            punctuation != None
            && graphs[punctuation].Find(0, WordGraph.Pattern) is var edge and not WordGraph.None
            && graphs[punctuation].IsEndOfWord(edge);
        var start = new List<WordPosition>();
        for (int i = 0; i < graphs.Length; i++)
        {
            if (i == punctuation)
                start.Add(new WordPosition(None, WordGraph.None, i, WordGraph.None, false));
            else if (!leadsToWords)
                start.Add(new WordPosition(i, WordGraph.None, None, WordGraph.None, false));
        }

        Start = [.. start];
    }

    /// <summary>Where every word starts.</summary>
    internal WordPosition[] Start { get; }

    /// <summary>Reads the lists of a model; null when it has none.</summary>
    internal static WordLists? Read(ModelFile model, CharacterSet characters)
    {
        var graphs = new List<WordGraph>();
        Add(ModelPart.PunctuationWords, WordGraphKind.Punctuation);
        Add(ModelPart.Words, WordGraphKind.Words);
        Add(ModelPart.NumberWords, WordGraphKind.Numbers);
        return graphs.Count == 0 ? null : new WordLists([.. graphs], characters);

        void Add(ModelPart part, WordGraphKind kind)
        {
            if (!model[part].IsEmpty)
                graphs.Add(new WordGraph(model[part], kind));
        }
    }

    /// <summary>Goes on with a character from all places at once.</summary>
    /// <param name="from">The places.</param>
    /// <param name="character">The character.</param>
    /// <param name="to">Gets the places behind the character.</param>
    /// <param name="isEnd">Whether a word can end there.</param>
    /// <returns>Where the word comes from; <see cref="WordOrigin.None"/> when no word goes on so.</returns>
    internal WordOrigin Follow(WordPosition[] from, int character, List<WordPosition> to, out bool isEnd)
    {
        var origin = WordOrigin.None;
        isEnd = false;
        foreach (WordPosition at in from)
        {
            WordGraph? punctuation = at.Punctuation == None ? null : _graphs[at.Punctuation];
            if (at.Graph == None)
            {
                long node = punctuation!.After(at.PunctuationEdge);
                long word = punctuation.Find(node, WordGraph.Pattern);
                for (int i = 0; word != WordGraph.None && i < _graphs.Length; i++)
                {
                    if (i == at.Punctuation)
                        continue;
                    long first = _graphs[i].Find(0, LetterFor(_graphs[i], character));
                    if (first == WordGraph.None)
                        continue;
                    Add(new WordPosition(i, first, at.Punctuation, word, false), OriginOf(_graphs[i]));
                    isEnd |= _graphs[i].IsEndOfWord(first) && punctuation.IsEndOfWord(word);
                }

                long mark = punctuation.Find(node, character);
                if (mark != WordGraph.None)
                {
                    Add(new WordPosition(None, WordGraph.None, at.Punctuation, mark, false), WordOrigin.Punctuation);
                    isEnd |= punctuation.IsEndOfWord(mark);
                }

                continue;
            }

            WordGraph graph = _graphs[at.Graph];
            if (punctuation is not null && graph.IsEndOfWord(at.Edge))
            {
                long mark = punctuation.Find(punctuation.After(at.PunctuationEdge), character);
                if (mark != WordGraph.None)
                {
                    Add(at with { PunctuationEdge = mark, IsBehind = true }, OriginOf(graph));
                    isEnd |= punctuation.IsEndOfWord(mark);
                }
            }

            if (at.IsBehind)
                continue;
            long edge = graph.Find(graph.After(at.Edge), LetterFor(graph, character));
            if (edge == WordGraph.None)
                continue;
            Add(at with { Edge = edge }, OriginOf(graph));
            isEnd |= graph.IsEndOfWord(edge) && punctuation?.IsEndOfWord(at.PunctuationEdge) is not false;
        }

        return origin;

        void Add(WordPosition position, WordOrigin found)
        {
            if (to.Count < MostPositions && !to.Contains(position))
                to.Add(position);
            if (found > origin)
                origin = found;
        }
    }

    private static WordOrigin OriginOf(WordGraph graph) =>
        graph.Kind == WordGraphKind.Words ? WordOrigin.Dictionary : WordOrigin.Number;

    private int LetterFor(WordGraph graph, int character) =>
        graph.Kind == WordGraphKind.Numbers && _characters[character].IsDigit ? WordGraph.Pattern : character;
}
