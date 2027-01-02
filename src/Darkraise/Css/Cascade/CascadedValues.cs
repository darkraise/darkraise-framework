using Darkraise.Css.Motion;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>A longhand's cascaded value: a specified value, or a declaration whose <c>var()</c> is still to substitute.</summary>
internal struct CascadeSlot
{
    internal CssValue? Value;
    internal CascadeDeclaration? Pending;

    // The value comes from the element's own style or presentational attributes, not from a sheet.
    internal bool IsAttribute;

    // The value comes from the page rather than from the user agent's sheet.
    internal bool IsAuthor;

    // The layer it comes from, which revert-layer goes below: one of the levels of CascadedValues.
    internal int Level;

    internal readonly bool IsSet => Value is not null || Pending is not null;
}

/// <summary>
/// The rules an element matches, lowest first. Those of several trees (its own, the one it is the host of, those whose slots show
/// it and those outside that it is a part for) are in contexts, which stand over the layers: the outer trees win (CSS Cascade 5
/// §6.1), but for important declarations.
/// </summary>
/// <param name="Rules">The rules, by origin, context, layer, specificity and order.</param>
/// <param name="Contexts">The context of each rule, or null when all are of the element's own tree.</param>
/// <param name="Own">The context of the element's own tree, where its attributes stand.</param>
internal sealed record MatchedRules(CascadeRule[] Rules, int[]? Contexts = null, int Own = 0)
{
    internal static readonly MatchedRules None = new([]);
}

/// <summary>
/// What the cascade chose for one element out of the rules it matches, lowest first: a slot per longhand and
/// the custom properties.
/// </summary>
/// <remarks>The flow is the element's: it says which slots the logical properties set.</remarks>
internal sealed class CascadedValues(
    StyleFlow flow,
    MatchedRules rules,
    DeclarationBlock? hints = null,
    DeclarationBlock? inline = null,
    ISelectorMeter? meter = null
)
{
    // Where a declaration comes from, lowest first: presentational hints and the style attribute are layers of their own, and
    // the page's layers are between them by their rank.
    private const int UserAgentLevel = 0;
    private const int HintLevel = 1;
    private const int FirstLayerLevel = 2;
    private const int AnimationLevel = int.MaxValue;

    // Between the lowest layers of two contexts: a sheet within its limits has no more layers, the style attribute being the
    // highest of them.
    private const int ContextLevels = 1 << 20;

    private readonly CascadeRule[] matched = rules.Rules;

    private int InlineLevel => FirstLayerLevel + (rules.Own + 1) * ContextLevels - 1;

    private int ContextOf(int rule) => rules.Contexts is { } contexts ? contexts[rule] : 0;

    // The cascades below a level that are kept at once: a sheet can have as many layers as it has rules.
    private const int MaxKeptLevels = 64;

    private static readonly CssProperty Appearance = CssProperties.Find("appearance")!;

    private long _limit = long.MaxValue;
    private Dictionary<int, CascadedValues>? _below;

    // The level of each custom property that says revert-layer.
    private Dictionary<string, int>? _customToRevert;

    internal StyleFlow Flow => flow;

    // Some kilobytes, which the next element's cascade uses again.
    [ThreadStatic]
    private static CascadeSlot[]? t_slots;

    [ThreadStatic]
    private static CssValue?[]? t_specified;

    internal CascadeSlot[] Slots { get; private set; } = Take(ref t_slots);

    // Where the specified values stand while the computed ones are made.
    internal CssValue?[] Specified { get; private set; } = Take(ref t_specified);

    private static T[] Take<T>(ref T[]? spare)
    {
        T[] taken = spare ?? new T[CssProperties.Longhands.Length];
        spare = null;
        return taken;
    }

    // Nothing asks for the values any more.
    internal void Release()
    {
        Slots.AsSpan().Clear();
        Specified.AsSpan().Clear();
        (t_slots, t_specified) = (Slots, Specified);
        (Slots, Specified) = ([], []);
        _below = null;
    }

    // What the user agent's rules say of `appearance`.
    internal CssValue? UserAgentAppearance { get; private set; }

    internal Dictionary<string, CascadeDeclaration>? Custom { get; private set; }

    // CSS Cascade 5 §6.1: user agent normal, author normal (presentational hints first, then the layers in their order, the
    // style attribute last), animations, author important with the layers the other way round, user agent important.
    internal void ApplyNormal()
    {
        foreach (CascadeRule rule in matched)
            if (rule.Origin == CssOrigin.UserAgent)
                Apply(rule.Block, important: false, UserAgentLevel);
        UserAgentAppearance = Slots[Appearance.Id].Value;
        if (hints is not null)
            Apply(hints, important: false, HintLevel, isAttribute: true);
        bool isInlineDone = inline is null;
        for (int i = 0; i < matched.Length; i++)
        {
            if (matched[i].Origin != CssOrigin.Author)
                continue;
            if (!isInlineDone && ContextOf(i) > rules.Own)
            {
                Apply(inline!, important: false, InlineLevel, isAttribute: true);
                isInlineDone = true;
            }
            Apply(matched[i].Block, important: false, LevelOf(i));
        }
        if (!isInlineDone)
            Apply(inline!, important: false, InlineLevel, isAttribute: true);
        RevertCustom();
    }

    internal void ApplyAnimation(DeclarationBlock frame) => Apply(frame, important: false, AnimationLevel);

    // Computed values, over what was applied before them: those of transitions stand over important declarations too.
    internal void ApplyValues(Dictionary<CssProperty, MotionValue> values)
    {
        foreach ((CssProperty property, MotionValue value) in values)
            Slots[property.Id] = new CascadeSlot
            {
                Value = value.Value,
                IsAuthor = true,
                Level = AnimationLevel,
            };
    }

    internal void ApplyImportant()
    {
        int end = matched.Length;
        bool isInlineDone = inline is null;
        while (end > 0 && matched[end - 1].Origin == CssOrigin.Author)
        {
            int start = end - 1;
            if (!isInlineDone && ContextOf(start) < rules.Own)
            {
                Apply(inline!, important: true, InlineLevel, isAttribute: true);
                isInlineDone = true;
            }
            while (
                start > 0
                && matched[start - 1].Origin == CssOrigin.Author
                && matched[start - 1].Layer == matched[start].Layer
                && ContextOf(start - 1) == ContextOf(start)
            )
                start--;
            for (int i = start; i < end; i++)
                Apply(matched[i].Block, important: true, LevelOf(i));
            end = start;
        }
        if (!isInlineDone)
            Apply(inline!, important: true, InlineLevel, isAttribute: true);
        for (int i = 0; i < end; i++)
            Apply(matched[i].Block, important: true, UserAgentLevel);
        RevertCustom();
    }

    // A longhand's value with its var() substituted: what revert and revert-layer uncover in place of them, and null for one
    // that no declaration sets.
    internal CssValue? Resolve(
        int id,
        VarResolver variables,
        ref Dictionary<CascadeDeclaration, CssParsedDeclaration?>? substituted,
        CssIssueLog issues
    )
    {
        CascadeSlot slot = Slots[id];
        CssValue? value = StyleComputer.Resolve(slot, id, flow, variables, ref substituted, issues);
        while (value is CssKeyword { Name: "revert-layer" })
        {
            slot = Below(slot.Level).Slots[id];
            value = StyleComputer.Resolve(slot, id, flow, variables, ref substituted, issues);
        }
        if (value is CssKeyword { Name: "revert" })
            value = StyleComputer.Resolve(Below(HintLevel).Slots[id], id, flow, variables, ref substituted, issues);
        return value is CssKeyword { Name: "revert" } ? null : value;
    }

    // Whether the page sets the longhand, other than to give it back to the user agent.
    internal bool IsAuthorSet(int id)
    {
        CascadeSlot slot = Slots[id];
        while (slot.Value is CssKeyword { Name: "revert-layer" })
            slot = Below(slot.Level).Slots[id];
        return slot.IsAuthor && slot.Value is not CssKeyword { Name: "revert" };
    }

    private int LevelOf(int rule) => FirstLayerLevel + ContextOf(rule) * ContextLevels + matched[rule].Layer.Rank;

    // The cascade of the levels below one, normal and important declarations alike.
    private CascadedValues Below(int level)
    {
        _below ??= [];
        if (!_below.TryGetValue(level, out CascadedValues? values))
        {
            if (_below.Count == MaxKeptLevels)
                _below.Clear();
            _below[level] = values = new CascadedValues(flow, rules, hints, inline, meter) { _limit = level };
            foreach (CascadeRule rule in matched)
                meter?.Step(1 + rule.Block.ValueCount);
            values.ApplyNormal();
            values.ApplyImportant();
        }
        return values;
    }

    // Those of Below keep their revert-layer, which this follows down from level to level.
    private void RevertCustom()
    {
        if (Custom is null || _customToRevert is null || _limit != long.MaxValue)
            return;
        foreach ((string name, int from) in _customToRevert)
        {
            CascadeDeclaration? declaration = Custom.GetValueOrDefault(name);
            int level = from;
            while (declaration is not null && SaysRevertLayer(declaration))
            {
                CascadedValues below = Below(level);
                declaration = below.Custom?.GetValueOrDefault(name);
                level = below._customToRevert?.GetValueOrDefault(name) ?? 0;
            }
            if (declaration is not null)
                Custom[name] = declaration;
            else
                Custom.Remove(name);
        }
        _customToRevert = null;
    }

    private static bool SaysRevertLayer(CascadeDeclaration custom) =>
        custom.Raw is [CssToken { Kind: CssTokenKind.Ident } word]
        && word.Value.Equals("revert-layer", StringComparison.OrdinalIgnoreCase);

    private void Apply(DeclarationBlock block, bool important, int level, bool isAttribute = false)
    {
        if (level >= _limit || (important ? !block.HasImportant : !block.HasNormal))
            return;
        bool isAuthor = level != UserAgentLevel;
        foreach (CascadeDeclaration declaration in block.Items)
        {
            if (declaration.Important != important)
                continue;
            CssParsedDeclaration parsed = declaration.Parsed;
            switch (parsed.Status)
            {
                case CssDeclarationStatus.Custom:
                    (Custom ??= new(StringComparer.Ordinal))[declaration.Name] = declaration;
                    if (SaysRevertLayer(declaration))
                        (_customToRevert ??= new(StringComparer.Ordinal))[declaration.Name] = level;
                    break;
                case CssDeclarationStatus.Valid:
                    foreach (CssPropertyValue value in parsed.Values)
                    {
                        if (level == AnimationLevel && FlowProperties.Contains(value.Property))
                            continue;
                        Slots[value.Property.In(flow).Id] = new CascadeSlot
                        {
                            Value = value.Value,
                            IsAttribute = isAttribute,
                            IsAuthor = isAuthor,
                            Level = level,
                        };
                    }
                    break;
                case CssDeclarationStatus.NeedsSubstitution:
                    foreach (CssProperty longhand in parsed.Property!.Longhands)
                    {
                        if (level == AnimationLevel && FlowProperties.Contains(longhand))
                            continue;
                        Slots[longhand.In(flow).Id] = new CascadeSlot
                        {
                            Pending = declaration,
                            IsAuthor = isAuthor,
                            Level = level,
                        };
                    }
                    break;
            }
        }
    }
}
