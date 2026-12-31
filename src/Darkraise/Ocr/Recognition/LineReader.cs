using Darkraise.Imaging;
using Darkraise.Ocr.Models;
using Darkraise.Ocr.Network;

namespace Darkraise.Ocr.Recognition;

/// <summary>A character of a line.</summary>
/// <param name="Id">Which one it is, in the character set of the model.</param>
/// <param name="Certainty">How sure it is: 0 is quite sure, and less is less.</param>
/// <param name="Left">Where it starts, in pixels of the line.</param>
/// <param name="Right">Where the next one starts.</param>
internal readonly record struct ReadCharacter(int Id, float Certainty, float Left, float Right);

/// <summary>A word of a line.</summary>
/// <param name="Characters">Its characters, from left to right.</param>
/// <param name="Certainty">That of its least sure character, or of the space beside it when that is less sure.</param>
/// <param name="IsAfterSpace">Whether a space stands before it.</param>
/// <param name="Origin">Where it is from.</param>
internal sealed record ReadWord(ReadCharacter[] Characters, float Certainty, bool IsAfterSpace, WordOrigin Origin);

/// <summary>Reads pictures of single lines with a model.</summary>
internal sealed class LineReader
{
    private readonly LineNetwork _network;
    private readonly CharacterCodes _codes;
    private readonly WordLists? _words;

    internal LineReader(ReadOnlyMemory<byte> model)
    {
        var file = new ModelFile(model);
        if (file[ModelPart.Network].IsEmpty || file[ModelPart.Characters].IsEmpty || file[ModelPart.Codes].IsEmpty)
            throw new UnsupportedFormatException("The file has no model of the kind that came with Tesseract 4.");
        Characters = new CharacterSet(file[ModelPart.Characters]);
        _codes = new CharacterCodes(file[ModelPart.Codes], Characters.Count);
        _words = WordLists.Read(file, Characters);
        _network = new LineNetwork(file[ModelPart.Network]);
        // Tells whether the parts fit.
        _ = CreateSearch();
    }

    internal CharacterSet Characters { get; }

    internal IReadOnlyList<ReadWord> Read(LineImage line, CancellationToken cancellationToken)
    {
        if (_network.Run(line, LineNetwork.DefaultInvertThreshold, cancellationToken) is not { } labels)
            return [];
        return ToWords(CreateSearch().Find(labels.Labels, cancellationToken), labels.Scale);
    }

    private BeamSearch CreateSearch() => new(Characters, _codes, _words, _network.LabelCount, _network.NullLabel);

    private List<ReadWord> ToWords(PathNode[] path, float scale)
    {
        (List<ReadCharacter> characters, List<int> places) = ToCharacters(path, scale);
        var words = new List<ReadWord>();
        float before = 0;
        for (int start = 0; start < characters.Count; )
        {
            int end = start + 1;
            while (end < characters.Count && !IsBreak(end))
                end++;
            bool isSpaceNext = end < characters.Count && characters[end].Id == CharacterSet.Space;
            float after = isSpaceNext ? characters[end].Certainty : 0;
            ReadCharacter[] own = [.. characters[start..end]];
            words.Add(
                new ReadWord(
                    own,
                    Math.Min(Math.Min(before, after), own.Min(character => character.Certainty)),
                    start > 0 && characters[start - 1].Id == CharacterSet.Space,
                    path[places[end - 1]].Origin
                )
            );
            before = after;
            start = isSpaceNext ? end + 1 : end;
        }

        return words;

        bool IsBreak(int at) =>
            characters[at].Id == CharacterSet.Space
            || path[places[at]].StartsWord
            || path[places[at]].Origin == WordOrigin.Network
                && !(Characters[characters[at].Id].IsSpaceDelimited && Characters[characters[at - 1].Id].IsSpaceDelimited);
    }

    private static (List<ReadCharacter> Characters, List<int> Places) ToCharacters(PathNode[] path, float scale)
    {
        var ids = new List<int>();
        var certainties = new List<float>();
        // Where each one is seen first, where it is seen no more, and where the next is seen.
        List<int> places = [],
            ends = [];
        for (int at = 0; at < path.Length; )
        {
            float certainty = 0;
            while (at < path.Length && path[at].Character == PathNode.NoCharacter)
                certainty = Math.Min(certainty, path[at++].Certainty);
            if (at == path.Length)
            {
                if (certainties.Count > 0)
                    certainties[^1] = Math.Min(certainties[^1], certainty);
                break;
            }

            PathNode first = path[at];
            bool isSpace = first.Character == CharacterSet.Space;
            if (isSpace && certainties.Count > 0 && first.Origin != WordOrigin.None)
            {
                // What is before the space belongs to the word.
                certainties[^1] = Math.Min(certainties[^1], certainty);
                certainty = 0;
            }

            ids.Add(first.Character);
            places.Add(at);
            do
            {
                float own = path[at].Certainty;
                certainty = isSpace && path[at].Origin == WordOrigin.None ? own : Math.Min(certainty, own);
                at++;
            } while (at < path.Length && path[at].IsRepeated);
            ends.Add(at);
            certainties.Add(certainty);
        }

        var characters = new List<ReadCharacter>(ids.Count);
        float left = 0;
        for (int i = 0; i < ids.Count; i++)
        {
            int right = i == ids.Count - 1 ? path.Length : ends[i] + (places[i + 1] - ends[i]) / 2;
            characters.Add(new ReadCharacter(ids[i], certainties[i], left * scale, right * scale));
            left = right;
        }

        return (characters, places);
    }
}
