namespace Darkraise.Css.Cascade;

/// <summary>
/// A cascade layer (CSS Cascade 5 §6.4): the root holds the unlayered rules, and every layer may hold others. Layers of one
/// name inside one layer are the same layer; an anonymous one is no other's.
/// </summary>
internal sealed class CascadeLayer
{
    private readonly List<CascadeLayer> _children = [];
    private readonly Dictionary<string, CascadeLayer> _named = new(StringComparer.Ordinal);

    // Its place among the layers of all sheets, known once they are read: a layer's own rules win over those of the layers
    // inside it.
    internal int Rank { get; private set; }

    internal bool HasLayers => _children.Count > 0;

    internal CascadeLayer? Find(string name) => _named.GetValueOrDefault(name);

    // A layer inside this one, after the ones it already has; null names an anonymous one.
    internal CascadeLayer Add(string? name)
    {
        var layer = new CascadeLayer();
        _children.Add(layer);
        if (name is not null)
            _named[name] = layer;
        return layer;
    }

    // Ranks the root and all below it. A name may be as deep as its sheet is long, so this does not recurse.
    internal void RankAll()
    {
        int rank = 0;
        var open = new Stack<(CascadeLayer Layer, int Next)>();
        open.Push((this, 0));
        while (open.TryPop(out (CascadeLayer Layer, int Next) at))
        {
            if (at.Next < at.Layer._children.Count)
            {
                open.Push((at.Layer, at.Next + 1));
                open.Push((at.Layer._children[at.Next], 0));
            }
            else
            {
                at.Layer.Rank = rank++;
            }
        }
    }

    // The names of an @layer prelude or a layer() function, each as its parts; null when one is not a layer name.
    internal static List<string[]>? ReadNames(IReadOnlyList<CssComponentValue> prelude)
    {
        var names = new List<string[]>();
        foreach (List<CssComponentValue> item in ConditionReader.SplitCommas(prelude))
        {
            IReadOnlyList<CssComponentValue> parts = new ConditionReader(item).Rest();
            if (parts.Count % 2 == 0)
                return null;
            var name = new string[(parts.Count + 1) / 2];
            for (int i = 0; i < parts.Count; i++)
            {
                if (i % 2 == 1)
                {
                    if (parts[i] is not CssToken { Kind: CssTokenKind.Delim, Value: "." })
                        return null;
                }
                else if (parts[i] is CssToken { Kind: CssTokenKind.Ident } part)
                {
                    name[i / 2] = part.Value;
                }
                else
                {
                    return null;
                }
            }
            names.Add(name);
        }
        return names;
    }
}
