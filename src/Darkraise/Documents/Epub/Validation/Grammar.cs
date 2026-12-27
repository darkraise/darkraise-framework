using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>
/// Which elements and attributes a kind of file may have, written as a table: a line has an element, what it may hold and its
/// attributes, with a semicolon between them.
/// </summary>
/// <remarks>
/// What an element holds is a list of names and groups (<c>@flow</c>). A name with <c>!</c> comes exactly once, with <c>+</c> at
/// least once, with <c>?</c> at most once, and otherwise as often as one likes. <c>#text</c> allows text, <c>#order</c> asks for
/// the order of the list, <c>#any</c> allows everything, <c>#as-parent</c> what the element around it allows, <c>#foreign</c>
/// elements of any other namespace, and <c>#through</c> makes the element nothing of its own for those in it. An attribute
/// with <c>!</c> has to be there, and a name after <c>=</c> says how its value is checked.
/// </remarks>
internal sealed class Grammar
{
    private readonly Dictionary<string, Rule> _rules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _prefixes;
    private readonly Dictionary<string, string> _common;
    private readonly Func<string, string, bool> _isValue;

    /// <param name="prefixes">The namespaces and how the table writes them; the empty prefix is the namespace of the file.</param>
    /// <param name="table">The table.</param>
    /// <param name="common">The attributes that every element may have.</param>
    /// <param name="isValue">Says whether a value is one of a kind.</param>
    internal Grammar(Dictionary<string, string> prefixes, string table, string common, Func<string, string, bool>? isValue = null)
    {
        _prefixes = prefixes;
        _isValue = isValue ?? ((_, _) => true);
        _common = Attributes(common, out _);
        foreach (string line in table.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = line.Split(';', StringSplitOptions.TrimEntries);
            if (parts[0].StartsWith('@'))
            {
                _groups[parts[0]] = Expand(parts[1]);
                continue;
            }

            Dictionary<string, string> attributes = Attributes(parts.Length > 2 ? parts[2] : "", out string[] required);
            var rule = new Rule(Children(Expand(parts[1])), [.. Vocabularies.Split(parts[1]).Where(word => word[0] == '#')])
            {
                Attributes = attributes,
                Required = required,
            };
            foreach (string name in Vocabularies.Split(parts[0]))
                _rules[name] = rule;
        }
    }

    /// <summary>Whether attributes of namespaces that the table does not know are allowed.</summary>
    internal bool AllowsForeignAttributes { get; init; }

    /// <summary>Whether elements with a hyphen in their name are allowed everywhere, as in HTML.</summary>
    internal bool HasCustomElements { get; init; }

    /// <summary>How the table writes attributes that are in the namespace of the file.</summary>
    internal string OwnPrefix { get; init; } = "";

    /// <summary>The namespaces whose elements are looked at by others.</summary>
    internal HashSet<string> ForeignElements { get; init; } = [];

    internal bool Knows(string name) => _rules.ContainsKey(name);

    internal bool IsIn(string group, string name) => _groups[group].Contains(name);

    /// <summary>An element as the table writes it.</summary>
    internal string NameOf(XName name)
    {
        if (!_prefixes.TryGetValue(name.NamespaceName, out string? prefix))
            return $"{{{name.NamespaceName}}}{name.LocalName}";
        return prefix.Length == 0 ? name.LocalName : $"{prefix}:{name.LocalName}";
    }

    /// <summary>Checks an element and all that is in it.</summary>
    internal void Check(ValidationContext context, string path, XElement root)
    {
        if (!_rules.TryGetValue(NameOf(root.Name), out Rule? rule))
        {
            context.Schema(path, root, $"element \"{NameOf(root.Name)}\" not allowed anywhere");
            return;
        }

        Check(context, path, root, rule, rule);
    }

    /// <summary>Checks the parts of an element of another namespace as if they were in an element of the table.</summary>
    internal void CheckContent(ValidationContext context, string path, XElement holder, string like) =>
        CheckChildren(context, path, holder, _rules[like], _rules[like]);

    private void Check(ValidationContext context, string path, XElement element, Rule rule, Rule around)
    {
        CheckAttributes(context, path, element, rule);
        CheckChildren(context, path, element, rule, around);
    }

    private void CheckChildren(ValidationContext context, string path, XElement element, Rule rule, Rule around)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (rule.Has("#any"))
            return;
        Rule content = rule.Has("#as-parent") ? around : rule;
        string own = NameOf(element.Name);
        if (!content.Has("#text") && !rule.Has("#text"))
        {
            foreach (XText text in element.Nodes().OfType<XText>())
            {
                if (!string.IsNullOrWhiteSpace(text.Value))
                {
                    context.Schema(path, text, $"text not allowed here; element \"{own}\" holds elements only");
                    break;
                }
            }
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        int place = 0;
        string? told = null;
        foreach (XElement child in element.Elements())
        {
            string name = NameOf(child.Name);
            if (!rule.Children.TryGetValue(name, out Child known) && !content.Children.TryGetValue(name, out known))
            {
                if (ForeignElements.Contains(child.Name.NamespaceName) || (rule.Has("#foreign") && name[0] == '{'))
                    continue;
                if (
                    HasCustomElements
                    && name.Contains('-', StringComparison.Ordinal)
                    && !name.Contains(':', StringComparison.Ordinal)
                )
                {
                    CheckChildren(context, path, child, content, content);
                    continue;
                }

                context.Schema(
                    path,
                    child,
                    _prefixes.ContainsKey(child.Name.NamespaceName)
                        ? $"element \"{name}\" not allowed {(_rules.ContainsKey(name) ? "here" : "anywhere")}"
                        : $"elements from namespace \"{child.Name.NamespaceName}\" are not allowed"
                );
                if (!_rules.ContainsKey(name))
                    continue;
            }
            else
            {
                counts[name] = counts.GetValueOrDefault(name) + 1;
                if (known.IsSingle && counts[name] == 2)
                    context.Schema(path, child, $"element \"{name}\" not allowed here; there is one already");
                if (rule.Has("#order"))
                {
                    if (known.Place < place)
                    {
                        context.Schema(path, child, $"element \"{name}\" not allowed here; it belongs further up");
                    }
                    else
                    {
                        string? missing = rule
                            .Children.Where(one =>
                                one.Value.IsRequired
                                && one.Value.Place >= place
                                && one.Value.Place < known.Place
                                && !counts.ContainsKey(one.Key)
                            )
                            .Select(one => one.Key)
                            .FirstOrDefault();
                        if (missing is not null)
                        {
                            told = missing;
                            context.Schema(path, child, $"element \"{name}\" not allowed yet; expected element \"{missing}\"");
                        }

                        place = known.Place;
                    }
                }
            }

            if (_rules.TryGetValue(name, out Rule? next))
                Check(context, path, child, next, rule.Has("#through") ? around : content);
        }

        foreach ((string name, Child child) in rule.Children)
        {
            if (child.IsRequired && name != told && !counts.ContainsKey(name))
                context.Schema(path, element, $"element \"{own}\" incomplete; missing required element \"{name}\"");
        }
    }

    private void CheckAttributes(ValidationContext context, string path, XElement element, Rule rule)
    {
        foreach (XAttribute attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
                continue;
            string space = attribute.Name.NamespaceName;
            string name =
                space.Length == 0 ? attribute.Name.LocalName
                : _prefixes.TryGetValue(space, out string? prefix)
                    ? $"{(prefix.Length == 0 ? OwnPrefix : prefix)}:{attribute.Name.LocalName}"
                : $"{{{space}}}";
            if (
                !rule.Attributes.TryGetValue(name, out string? kind)
                && !_common.TryGetValue(name, out kind)
                && !_common.TryGetValue(name[..(name.IndexOf('-', StringComparison.Ordinal) + 1)] + "*", out kind)
                && !(name.StartsWith("on", StringComparison.Ordinal) && _common.TryGetValue("on*", out kind))
            )
            {
                if (name[0] != '{' || !AllowsForeignAttributes)
                    context.Schema(
                        path,
                        attribute,
                        $"attribute \"{(name[0] == '{' ? attribute.Name.ToString() : name)}\" not allowed here"
                    );
            }
            else if (kind.Length > 0 && !_isValue(kind, attribute.Value))
            {
                context.Schema(path, attribute, $"value of attribute \"{name}\" is invalid: \"{attribute.Value}\"");
            }
        }

        foreach (string name in rule.Required)
        {
            if (element.Attribute(Resolve(name)) is null)
            {
                context.Schema(path, element, $"element \"{NameOf(element.Name)}\" missing required attribute \"{name}\"");
            }
        }
    }

    private XName Resolve(string name)
    {
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? name : (XNamespace)_prefixes.First(one => one.Value == name[..colon]).Key + name[(colon + 1)..];
    }

    private string[] Expand(string text) =>
        [.. Vocabularies.Split(text).Where(word => word[0] != '#').SelectMany(word => word[0] == '@' ? _groups[word] : [word])];

    private static Dictionary<string, Child> Children(string[] words)
    {
        var children = new Dictionary<string, Child>(StringComparer.Ordinal);
        foreach (string word in words)
        {
            char mark = word[^1];
            children[word.TrimEnd('!', '+', '?')] = new Child(children.Count, mark is '!' or '+', mark is '!' or '?');
        }

        return children;
    }

    private static Dictionary<string, string> Attributes(string text, out string[] required)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        var needed = new List<string>();
        foreach (string word in Vocabularies.Split(text))
        {
            string[] parts = word.Split('=');
            string name = parts[0].TrimEnd('!');
            attributes[name] = parts.Length > 1 ? parts[1] : "";
            if (parts[0].EndsWith('!'))
                needed.Add(name);
        }

        required = [.. needed];
        return attributes;
    }

    private readonly record struct Child(int Place, bool IsRequired, bool IsSingle);

    private sealed record Rule(Dictionary<string, Child> Children, string[] Marks)
    {
        internal required Dictionary<string, string> Attributes { get; init; }

        internal required string[] Required { get; init; }

        internal bool Has(string mark) => Marks.Contains(mark);
    }
}
