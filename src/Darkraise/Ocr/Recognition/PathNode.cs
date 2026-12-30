using Darkraise.Ocr.Models;

namespace Darkraise.Ocr.Recognition;

/// <summary>A label at a place along a line, and the way to it.</summary>
internal sealed class PathNode
{
    internal const int NoCharacter = -1;

    internal required int Label { get; init; }

    /// <summary>The character that is whole with the label; <see cref="NoCharacter"/> when none is.</summary>
    internal required int Character { get; init; }

    internal required WordOrigin Origin { get; init; }

    /// <summary>Whether the words of the dictionary start anew behind it.</summary>
    internal bool StartsDictionary { get; init; }

    internal bool StartsWord { get; init; }

    internal bool EndsWord { get; init; }

    /// <summary>Whether the label is that of the place before, seen again.</summary>
    internal bool IsRepeated { get; init; }

    /// <summary>How sure the label is: the logarithm of its likelihood, weighed.</summary>
    internal required float Certainty { get; init; }

    /// <summary>The certainties of the whole way.</summary>
    internal required float Score { get; init; }

    internal required PathNode? Previous { get; init; }

    /// <summary>Where the word is in the dictionary; null for one that is not from there.</summary>
    internal WordPosition[]? Words { get; init; }

    /// <summary>Tells the labels of ways apart.</summary>
    internal required ulong Hash { get; init; }
}
