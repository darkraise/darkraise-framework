using System.Diagnostics.CodeAnalysis;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Document;

/// <summary>
/// An element with the attributes its style sheets and its own <c>style</c> give it, or a piece of text. A <c>use</c> holds a
/// copy of what it names.
/// </summary>
internal sealed class SvgNode(SvgNode? parent, string name)
{
    private readonly List<Attribute> _attributes = [];

    /// <summary>The element's name; empty for text.</summary>
    internal string Name { get; } = name;

    internal SvgNode? Parent { get; } = parent;

    internal List<SvgNode> Children { get; } = [];

    /// <summary>The words of a piece of text.</summary>
    internal string Text { get; set; } = "";

    internal bool IsText => Name.Length == 0;

    internal string Id => Get("id") ?? "";

    /// <summary>This node and the ones it lies in, from the inside out.</summary>
    internal IEnumerable<SvgNode> Ancestors
    {
        get
        {
            for (SvgNode? node = this; node is not null; node = node.Parent)
                yield return node;
        }
    }

    internal bool Has(string attribute) => Get(attribute) is not null;

    internal string? Get(string attribute)
    {
        foreach (Attribute own in _attributes)
        {
            if (own.Name == attribute)
                return own.Value;
        }

        return null;
    }

    internal void Add(string attribute, string value) => _attributes.Add(new Attribute(attribute, value, false));

    /// <summary>Gives an attribute the value of a style sheet, unless an important value is there.</summary>
    internal void Style(string attribute, string value, bool isImportant)
    {
        int index = _attributes.FindIndex(own => own.Name == attribute);
        if (index < 0)
            _attributes.Add(new Attribute(attribute, value, isImportant));
        else if (!_attributes[index].IsImportant)
            _attributes[index] = new Attribute(attribute, value, isImportant);
    }

    /// <summary>
    /// The nearest node that has an attribute: any ancestor for one that is inherited, else this node or its parent.
    /// </summary>
    internal SvgNode? Find(string attribute)
    {
        if (!SvgNames.IsInherited(attribute))
        {
            return Has(attribute) ? this
                : Parent?.Has(attribute) == true ? Parent
                : null;
        }

        for (SvgNode? node = this; node is not null; node = node.Parent)
        {
            if (node.Has(attribute))
                return node;
        }

        return null;
    }

    internal string? FindValue(string attribute) => Find(attribute)?.Get(attribute);

    internal double? GetNumber(string attribute) => Get(attribute) is { } text ? ParseNumber(text) : null;

    internal static double? ParseNumber(string text)
    {
        var reader = new SvgReader(text);
        return reader.TryReadNumber(out double value) && reader.IsDone() ? value : null;
    }

    internal SvgLength? GetLength(string attribute) => Get(attribute) is { } text ? SvgLength.Parse(text) : null;

    /// <summary>An opacity from 0 to 1, or null.</summary>
    internal double? GetOpacity(string attribute) =>
        GetLength(attribute) switch
        {
            { Unit: SvgUnit.Percent } share => Math.Clamp(share.Number / 100, 0, 1),
            { Unit: SvgUnit.None } number => Math.Clamp(number.Number, 0, 1),
            _ => null,
        };

    internal ColorRgba? GetColor(string attribute) => Get(attribute) is { } text ? SvgColors.Parse(text) : null;

    /// <summary>A transform; one that cannot be used counts as none.</summary>
    internal Matrix3x2D? GetTransform(string attribute) =>
        Get(attribute) is { } text && SvgTransforms.Parse(text) is { } matrix
            ? SvgTransforms.IsValid(matrix)
                ? matrix
                : Matrix3x2D.Identity
            : null;

    internal List<double>? GetNumbers(string attribute)
    {
        if (Get(attribute) is not { } text)
            return null;
        var reader = new SvgReader(text);
        var numbers = new List<double>();
        while (!reader.IsDone())
        {
            if (!reader.TryReadListNumber(out double number))
                return null;
            numbers.Add(number);
        }

        return numbers;
    }

    internal List<SvgLength>? GetLengths(string attribute)
    {
        if (Get(attribute) is not { } text)
            return null;
        var reader = new SvgReader(text);
        var lengths = new List<SvgLength>();
        while (!reader.IsDone())
        {
            if (!reader.TryReadListLength(out SvgLength length))
                return null;
            lengths.Add(length);
        }

        return lengths;
    }

    internal SvgViewBox? ViewBox =>
        Get("viewBox") is { } text && SvgViewBox.ParseArea(text) is { } area ? new SvgViewBox(area, Aspect) : null;

    internal SvgAspect Aspect =>
        Get("preserveAspectRatio") is { } text && SvgAspect.Parse(text) is { } aspect ? aspect : SvgAspect.Default;

    /// <summary>The id in a <c>url(#id)</c>, or null.</summary>
    internal string? GetUrl(string attribute)
    {
        if (Get(attribute) is not { } text)
            return null;
        var reader = new SvgReader(text);
        return reader.TryReadUrl(out ReadOnlySpan<char> id) && reader.IsDone() ? id.ToString() : null;
    }

    /// <summary>The id the element's <c>href</c> names, or null.</summary>
    internal string? Link => SvgXmlElement.ParseLink(Get("href"));

    internal IEnumerable<SvgNode> Elements
    {
        get
        {
            foreach (SvgNode child in Children)
            {
                if (!child.IsText)
                    yield return child;
            }
        }
    }

    private readonly record struct Attribute(string Name, string Value, bool IsImportant);
}

/// <summary>A document's elements with their styles, and the elements by their ids.</summary>
internal sealed class SvgTree
{
    private readonly Dictionary<string, SvgNode> _ids;

    internal SvgTree(SvgNode root, Dictionary<string, SvgNode> ids)
    {
        Root = root;
        _ids = ids;
    }

    internal SvgNode Root { get; }

    internal bool TryFind(string? id, [NotNullWhen(true)] out SvgNode? node)
    {
        node = null;
        return id is not null && _ids.TryGetValue(id, out node);
    }

    /// <summary>The element another names with <c>href</c>, or null.</summary>
    internal SvgNode? Linked(SvgNode node) => TryFind(node.Link, out SvgNode? linked) ? linked : null;

    /// <summary>A node, the one its <c>href</c> names, the one that one names, and so on.</summary>
    internal IEnumerable<SvgNode> Links(SvgNode node)
    {
        var seen = new HashSet<SvgNode>();
        for (SvgNode? next = node; next is not null && seen.Add(next); next = Linked(next))
            yield return next;
    }
}
