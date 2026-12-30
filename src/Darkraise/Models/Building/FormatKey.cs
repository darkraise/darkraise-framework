using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>One page of the format: a shape or a modifier with every key it knows. The reader allows exactly these keys.</summary>
/// <param name="Name">The shape's or modifier's name.</param>
/// <param name="Summary">What it is, in a sentence or a few.</param>
/// <param name="Keys">Its own keys; those of every part stand in the overview.</param>
/// <param name="Example">A whole part that uses it, behind the parts it needs, which a test builds.</param>
[Experimental("DRMODEL001")]
internal sealed record FormatPage(string Name, string Summary, IReadOnlyList<FormatKey> Keys, string Example)
{
    /// <summary>The keys of an object that stands behind one of <see cref="Keys"/>, under <see cref="InnerTitle"/>.</summary>
    public IReadOnlyList<FormatKey> Inner { get; init; } = [];

    public string InnerTitle { get; init; } = "";

    /// <summary>What figures made with it have taught, each a sentence or a few; only the page itself says it.</summary>
    public IReadOnlyList<string> Advice { get; init; } = [];
}

/// <summary>One key of the format, with the text that explains it.</summary>
/// <param name="name">The key.</param>
/// <param name="value">What stands behind it, in a few words.</param>
/// <param name="text">What it does.</param>
[Experimental("DRMODEL001")]
internal class FormatKey(string name, string value, string text)
{
    public string Name => name;

    public string Value => value;

    public string Text => text;

    public FileNode? Find(FileNode owner) => owner.Find(name);

    public FileNode Need(FileNode owner) => owner.Need(name);

    private protected static string Range(double least, double most) =>
        string.Create(CultureInfo.InvariantCulture, $"{least} to {most}");

    private protected static string Usually(string? usual) => usual is null ? "" : $"; {usual} when missing";
}

/// <summary>A number within a range, which is the range the page prints.</summary>
[Experimental("DRMODEL001")]
internal sealed class NumberKey(string name, double least, double most, double? usual, string text)
    : FormatKey(name, "a number, " + Range(least, most) + Usually(usual?.ToString(CultureInfo.InvariantCulture)), text)
{
    public double Read(FileNode owner) => Find(owner)?.Number(least, most) ?? usual ?? Need(owner).Number(least, most);
}

/// <summary>A whole number within a range.</summary>
[Experimental("DRMODEL001")]
internal sealed class CountKey(string name, int least, int most, string? usual, string text)
    : FormatKey(name, "a whole number, " + Range(least, most) + Usually(usual), text)
{
    /// <summary>The number, or null when the key is missing.</summary>
    public int? Read(FileNode owner)
    {
        if (Find(owner) is not FileNode node)
            return null;
        double value = node.Number(least, most);
        return value == Math.Floor(value) ? (int)value : throw node.Refuse("a whole number is expected here");
    }
}

/// <summary>True or false.</summary>
[Experimental("DRMODEL001")]
internal sealed class FlagKey(string name, bool usual, string text)
    : FormatKey(name, "true or false" + Usually(usual ? "true" : "false"), text)
{
    public bool Read(FileNode owner) => Find(owner)?.Flag() ?? usual;
}
