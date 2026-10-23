using System.Text;
using Darkraise.Git.Conflicts;

namespace Darkraise.Win32UI.Controls;

// How one conflict region is resolved: one side, both sides in either order, the common ancestor's text, or text the
// host supplied (MergeView.SetCustom).
public enum ConflictChoice
{
    Ours,
    Theirs,
    OursThenTheirs,
    TheirsThenOurs,
    Base,
    Custom,
}

// The choice made for each region of a ConflictDocument and the text they produce. Common regions are fixed; a
// conflict region stays unresolved until a choice is made. Choices is indexed like Document.Regions and holds null
// for common regions and for unresolved conflicts.
internal sealed class MergeResolution
{
    private readonly ConflictChoice?[] _choices;
    private readonly IReadOnlyList<string>?[] _custom;

    public MergeResolution(ConflictDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Document = document;
        _choices = new ConflictChoice?[document.Regions.Count];
        _custom = new IReadOnlyList<string>?[document.Regions.Count];
        var conflicts = new List<int>();
        for (var i = 0; i < document.Regions.Count; i++)
        {
            if (document.Regions[i].Kind == ConflictRegionKind.Conflict)
                conflicts.Add(i);
        }
        ConflictRegions = conflicts.AsReadOnly();
    }

    public ConflictDocument Document { get; }

    public IReadOnlyList<ConflictChoice?> Choices => _choices;

    // The region index of each conflict, in document order: the conflict's ordinal indexes this list.
    public IReadOnlyList<int> ConflictRegions { get; }

    public int UnresolvedCount => ConflictRegions.Count(region => _choices[region] is null);

    // Custom text comes only through SetCustom. Returns whether the choice changed.
    public bool Choose(int region, ConflictChoice choice)
    {
        CheckConflict(region);
        if (choice == ConflictChoice.Custom)
            throw new ArgumentException("Custom text is set with SetCustom.", nameof(choice));
        if (_choices[region] == choice)
            return false;
        _choices[region] = choice;
        _custom[region] = null;
        return true;
    }

    public bool SetCustom(int region, IReadOnlyList<string> lines)
    {
        CheckConflict(region);
        ArgumentNullException.ThrowIfNull(lines);
        if (_choices[region] == ConflictChoice.Custom && _custom[region]!.SequenceEqual(lines))
            return false;
        _choices[region] = ConflictChoice.Custom;
        _custom[region] = [.. lines];
        return true;
    }

    // Makes the conflict unresolved again.
    public bool Clear(int region)
    {
        CheckConflict(region);
        if (_choices[region] is null)
            return false;
        _choices[region] = null;
        _custom[region] = null;
        return true;
    }

    // The lines the region contributes to the result: a common region's merged text, a resolved conflict's chosen
    // text, or null for an unresolved conflict.
    public IReadOnlyList<string>? ResolutionAt(int region)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(region);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(region, _choices.Length);
        var current = Document.Regions[region];
        if (current.Kind == ConflictRegionKind.Common)
            return current.Ours;
        return _choices[region] switch
        {
            null => null,
            ConflictChoice.Ours => current.Ours,
            ConflictChoice.Theirs => current.Theirs,
            ConflictChoice.OursThenTheirs => [.. current.Ours, .. current.Theirs],
            ConflictChoice.TheirsThenOurs => [.. current.Theirs, .. current.Ours],
            ConflictChoice.Base => current.Base,
            _ => _custom[region]!,
        };
    }

    // Every line followed by the document's line ending, so a non-empty result always ends with a line break
    // (ConflictDocument does not record whether the file had a final one).
    public string BuildResult()
    {
        if (UnresolvedCount > 0)
            throw new InvalidOperationException($"{UnresolvedCount} conflict(s) are not resolved yet.");
        var text = new StringBuilder();
        for (var region = 0; region < _choices.Length; region++)
        {
            foreach (var line in ResolutionAt(region)!)
                text.Append(line).Append(Document.LineEnding);
        }
        return text.ToString();
    }

    private void CheckConflict(int region)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(region);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(region, _choices.Length);
        if (Document.Regions[region].Kind != ConflictRegionKind.Conflict)
            throw new ArgumentException($"Region {region} is not a conflict.", nameof(region));
    }
}
