using System.Runtime.CompilerServices;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>A custom property's computed value: its tokens with every <c>var()</c> substituted.</summary>
internal sealed class CustomValue(
    IReadOnlyList<CssComponentValue> values,
    int length,
    int depth,
    int nesting,
    CustomValue? shared = null
)
{
    // The longest chain of var() references the value was built through: 0 for a value without var().
    internal int Depth { get; } = depth;

    // The most blocks and functions inside each other.
    internal int Nesting { get; } = nesting;

    internal IReadOnlyList<CssComponentValue> Values { get; } = values;

    // The value whose tokens these are, when a property is just another one's.
    internal CustomValue? Shared => shared;

    // The length of its text, which the substitution caps count.
    internal int Length { get; } = length;

    // The estimated memory of its tokens, measured once for the values that share them.
    internal long Bytes => _bytes ??= shared?.Bytes ?? CssMemory.Of(Values);

    private long? _bytes;
}

/// <summary>What the style engine keeps, estimated in a 64-bit process, for the page's scripts to be held to.</summary>
internal static class CssMemory
{
    internal const int Entry = 48;
    internal const int Object = 64;

    // Past it, a value several elements may share is counted once for all of them, by reference.
    internal const int Shared = 1024;

    // Component values nest no deeper than CssLimits.MaxNesting, which bounds the recursion.
    internal static long Of(IReadOnlyList<CssComponentValue> values)
    {
        long bytes = Object + (8L * values.Count);
        foreach (CssComponentValue value in values)
            bytes += value switch
            {
                CssToken token => Object + Of(token.Value),
                CssFunction function => Object + Of(function.Name) + Of(function.Arguments),
                CssSimpleBlock block => Object + Of(block.Contents),
                _ => Object,
            };
        return bytes;
    }

    // A value as parsed. Keywords are shared; whatever a value holds is counted with it.
    internal static long Of(CssValue? value) =>
        value switch
        {
            null or CssKeyword => 0,
            CssNumeric numeric => Object + Of(numeric.Written ?? "") + Parts(numeric),
            CssAbsoluteColor or CssCurrentColor or CssSystemColor => Object,
            CssColorMix mix => (2 * Object) + Of(mix.First) + Of(mix.Second),
            CssLightDark scheme => Object + Of(scheme.Light) + Of(scheme.Dark),
            CssValueList list => Object + Of(list.Items),
            CssFunctionValue function => Object + Of(function.Name) + Of(function.Arguments),
            CssString text => Object + Of(text.Text),
            CssUrl url => Object + Of(url.Address) + Of(url.Set),
            CssImageSet set => Object
                + set.Options.Sum(option => Object + Of(option.Image) + Of(option.Written) + Of(option.Type ?? "")),
            CssCustomIdent ident => Object + Of(ident.Name),
            CssLineNames names => Object + names.Names.Sum(name => 8 + Of(name)),
            CssGridAreas areas => Object + areas.Rows.Sum(row => Object + row.Sum(name => 8 + Of(name ?? ""))),
            CssPosition position => Object + Of(position.X) + Of(position.Y),
            CssShadow shadow => Object
                + Of(shadow.OffsetX)
                + Of(shadow.OffsetY)
                + Of(shadow.Blur)
                + Of(shadow.Spread)
                + Of(shadow.Color),
            CssGradient gradient => (2 * Object)
                + gradient.Stops.Sum(stop => Object + Of(stop.Color) + Of(stop.Position))
                + Of(gradient.Angle)
                + Of(gradient.RadiusX)
                + Of(gradient.RadiusY)
                + Of(gradient.Position)
                + Of(gradient.Set),
            _ => throw new InvalidOperationException($"No size for a {value.GetType().Name}."),
        };

    private static long Parts(CssNumeric value) =>
        value switch
        {
            CssNumericSum sum => Of(sum.Terms),
            CssNumericMinMax choice => Of(choice.Arguments),
            CssNumericProduct product => Of(product.Term),
            CssNumericClamp clamp => Of(clamp.Minimum) + Of(clamp.Value) + Of(clamp.Maximum),
            CssNumericFunction function => Of(function.Arguments),
            CssNumericLiteral => 0,
            _ => throw new InvalidOperationException($"No size for a {value.GetType().Name}."),
        };

    private static long Of(IReadOnlyList<CssValue> values)
    {
        long bytes = Object + (8L * values.Count);
        foreach (CssValue value in values)
            bytes += Of(value);
        return bytes;
    }

    internal static long Of(string text) => text.Length == 0 ? 0 : 24 + (2L * text.Length);

    // A declaration read from a sheet, without the components it shares with it.
    internal static long Of(CssParsedDeclaration parsed)
    {
        long bytes = (3 * Object) + (16L * parsed.Values.Count);
        foreach (CssPropertyValue value in parsed.Values)
            if (!ReferenceEquals(value.Value, value.Property.Initial))
                bytes += Of(value.Value);
        return bytes;
    }

    // A declaration keeps what it was written as and what that was parsed into.
    internal static long Of(DeclarationBlock block)
    {
        long bytes = Object;
        foreach (CascadeDeclaration declaration in block.Items)
            bytes += (3 * Object) + Of(declaration.Name) + (2 * Of(declaration.Raw));
        return bytes;
    }
}

/// <summary>
/// What one restyle may spend on custom properties over all its elements. Without it many elements, each within its
/// own cap, could still fill the memory.
/// </summary>
internal sealed class VarBudget
{
    internal const long MaxLength = 64 * 1024 * 1024;

    private long _spent;

    internal bool IsSpent => _spent >= MaxLength;

    // Counts what a caller is about to read or copy: a step for every few characters.
    internal ISelectorMeter? Meter { get; set; }

    internal void Spend(long length)
    {
        _spent += length;
        Meter?.Step((int)Math.Min(length / 8, int.MaxValue));
    }

    internal void Reset() => _spent = 0;
}

/// <summary>
/// Resolves one element's custom properties and substitutes <c>var()</c> and <c>env()</c> (CSS Variables 1 §3): properties in a cycle
/// are invalid, and so is a substitution past <see cref="MaxLength"/> characters, <see cref="MaxDepth"/> nested
/// references or <see cref="MaxNesting"/> nested blocks, or one past the element's <see cref="MaxElementLength"/> or
/// the document's <see cref="VarBudget"/>.
/// </summary>
internal sealed class VarResolver(
    IReadOnlyDictionary<string, CascadeDeclaration> declared,
    ComputedStyle? parent,
    RegisteredProperties registered,
    VarBudget budget
)
{
    // What the element has without a declaration of its own.
    private readonly IReadOnlyDictionary<string, CustomValue> _inherited = parent?.PassedCustomProperties ?? registered.Initial;

    internal const int MaxLength = 64 * 1024;
    internal const int MaxDepth = 32;

    // Values are read by recursive code, so a substituted one nests no deeper than one the parser lets through.
    internal static readonly int MaxNesting = CssLimits.Default.MaxNesting;

    // The characters an element's substitutions may build in all. A property that is one var() shares the value it
    // names and is not counted.
    internal const int MaxElementLength = 1024 * 1024;

    // Blocks open over every resolution in progress, which bounds the recursion before any result's nesting is known.
    private const int MaxOpen = 256;

    // A dictionary entry and a value object, counted as the characters whose tokens would take their memory.
    private const int EntryLength = 4;
    private const int ValueLength = 6;
    private const int BlockLength = 4;
    private const int ListLength = 8;

    // The environment variables (CSS Environment Variables 1 §2.1) a view without cut-outs has: every inset is 0.
    private static readonly string[] SafeAreaInsets =
    [
        "safe-area-inset-top",
        "safe-area-inset-right",
        "safe-area-inset-bottom",
        "safe-area-inset-left",
        "safe-area-max-inset-top",
        "safe-area-max-inset-right",
        "safe-area-max-inset-bottom",
        "safe-area-max-inset-left",
    ];

    private static readonly List<CssComponentValue> NoInset = CssDeclarationParser.Components("0px");

    private enum State : byte
    {
        Resolving,
        Done,
    }

    // How large the value being built has become.
    private struct Extent
    {
        internal int Length;
        internal int Depth;
        internal int Nesting;

        // What its new blocks and lists weigh beside its text.
        internal int Objects;

        // The last property a var() named, whose tokens the value may be.
        internal CustomValue? Shared;

        // It has tokens of its own: they are not just a declaration's or another property's.
        internal bool Built;
    }

    // Of the declared properties that were asked for; most elements declare none.
    private sealed class Resolution
    {
        internal readonly Dictionary<string, CustomValue> Resolved = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, State> States = new(StringComparer.Ordinal);
        internal readonly List<string> Stack = [];
        internal readonly HashSet<string> Cyclic = new(StringComparer.Ordinal);
    }

    private Resolution? _resolution;
    private long _spent;
    private int _open;

    // Why the last substitution failed, for the report; null when none did.
    internal CssIssueKind? LastFailure { get; private set; }

    internal string? FailureSubject { get; private set; }

    // A value of its own, or null when it holds a var().
    internal static CustomValue? ValueOf(IReadOnlyList<CssComponentValue> values) =>
        new VarResolver(new Dictionary<string, CascadeDeclaration>(), null, RegisteredProperties.None, new VarBudget()).Compute(
            values,
            0
        );

    internal IReadOnlyDictionary<string, CustomValue> ResolveAll()
    {
        if (declared.Count == 0)
            return Passed = _inherited;
        if (budget.IsSpent)
        {
            Fail(CssIssueKind.InvalidVariable, "custom properties over the document's total");
            return Passed = _inherited;
        }
        budget.Spend(declared.Count);
        // Sheets that set the same properties on every element give most elements what they inherit anyway.
        if (InheritsDeclared())
            return Passed = _inherited;
        var changes = new List<KeyValuePair<string, CustomValue?>>();
        foreach (string name in declared.Keys)
        {
            CustomValue? value = Get(name, 0);
            if (value?.Values != _inherited.GetValueOrDefault(name)?.Values)
                changes.Add(new(name, value));
        }
        if (changes.Count == 0)
            return Passed = _inherited;
        IReadOnlyDictionary<string, CustomValue> result = CustomTable.Change(_inherited, changes, out int written);
        Dictionary<string, CustomValue> resolved = _resolution!.Resolved;
        budget.Spend(((long)written * EntryLength) + ((long)resolved.Count * ValueLength));
        TableBytes = (long)written * CssMemory.Entry;
        foreach (CustomValue value in resolved.Values)
            if (value.Bytes > CssMemory.Shared)
                LargeBytes += value.Shared is null ? value.Bytes : 0;
            else
                TableBytes += CssMemory.Object + value.Bytes;
        Passed = PassOn(result);
        return result;
    }

    private bool InheritsDeclared()
    {
        foreach ((string name, CascadeDeclaration declaration) in declared)
            if (_inherited.GetValueOrDefault(name)?.Values != declaration.Raw)
                return false;
        return true;
    }

    // What ResolveAll leaves for the children: each property that does not inherit is back at its initial value.
    internal IReadOnlyDictionary<string, CustomValue> Passed { get; private set; } = Nothing;

    private static readonly Dictionary<string, CustomValue> Nothing = [];

    private IReadOnlyDictionary<string, CustomValue> PassOn(IReadOnlyDictionary<string, CustomValue> own)
    {
        List<KeyValuePair<string, CustomValue?>>? changes = null;
        budget.Meter?.Step(registered.NotInherited.Count / 8);
        foreach (RegisteredProperty property in registered.NotInherited)
            if (!ReferenceEquals(own.GetValueOrDefault(property.Name), property.Initial))
                (changes ??= []).Add(new(property.Name, property.Initial));
        if (changes is null)
            return own;
        IReadOnlyDictionary<string, CustomValue> passed = CustomTable.Change(own, changes, out int written);
        budget.Spend((long)written * EntryLength);
        TableBytes += (long)written * CssMemory.Entry;
        return passed;
    }

    // What the table ResolveAll made takes, apart from its large values: many elements may share one of those, which a
    // sum over the elements would count once for each.
    internal long TableBytes { get; private set; }

    internal long LargeBytes { get; private set; }

    /// <summary>The value with every <c>var()</c> substituted, or null when the value is invalid at computed-value time.</summary>
    internal IReadOnlyList<CssComponentValue>? Substitute(IReadOnlyList<CssComponentValue> values)
    {
        // The caller parses the result, so it counts whether or not its tokens are shared.
        var extent = new Extent();
        if (!Build(ref extent))
            return null;
        IReadOnlyList<CssComponentValue>? result = Substitute(values, 0, 0, ref extent);
        Spend(extent.Length + extent.Objects);
        return result;
    }

    private CustomValue? Get(string name, int depth)
    {
        if (!declared.TryGetValue(name, out CascadeDeclaration? declaration))
            return _inherited.GetValueOrDefault(name);
        Resolution of = _resolution ??= new Resolution();
        if (of.States.TryGetValue(name, out State state))
        {
            if (state == State.Done)
                return of.Resolved.GetValueOrDefault(name);
            for (int i = of.Stack.LastIndexOf(name); i < of.Stack.Count; i++)
                of.Cyclic.Add(of.Stack[i]);
            Fail(CssIssueKind.InvalidVariable, name + " (cycle)");
            return null;
        }

        of.States[name] = State.Resolving;
        of.Stack.Add(name);
        RegisteredProperty? registration = registered.Find(name);
        CustomValue? value = Keyword(declaration.Raw) switch
        {
            "initial" => registration?.Initial,
            "inherit" when parent is not null => parent.CustomProperties.GetValueOrDefault(name),
            "inherit" or "unset" or "revert" or "revert-layer" => _inherited.GetValueOrDefault(name),
            _ => Compute(declaration.Raw, depth),
        };
        of.Stack.RemoveAt(of.Stack.Count - 1);
        of.States[name] = State.Done;
        if (of.Cyclic.Contains(name))
            value = null;
        if (registration is not null)
        {
            CustomValue? read = value is null ? null : registration.Read(value, budget.Meter);
            if (read is not null && !ReferenceEquals(read, value))
                Spend(read.Length + read.Values.Count);
            value = read ?? _inherited.GetValueOrDefault(name);
        }
        if (value is not null)
            of.Resolved[name] = value;
        return value;
    }

    private CustomValue? Compute(IReadOnlyList<CssComponentValue> raw, int depth)
    {
        var extent = new Extent();
        IReadOnlyList<CssComponentValue>? values = Substitute(raw, depth, 0, ref extent);
        if (extent.Built)
            Spend(extent.Length + extent.Objects);
        if (values is null)
            return null;
        CustomValue? shared = ReferenceEquals(extent.Shared?.Values, values) ? extent.Shared : null;
        // The first of the values that share, so that no chain of them forms.
        return new CustomValue(values, extent.Length, extent.Depth, extent.Nesting, shared?.Shared ?? shared);
    }

    private static string? Keyword(IReadOnlyList<CssComponentValue> raw) =>
        raw is [CssToken { Kind: CssTokenKind.Ident } ident] ? ident.Value.ToLowerInvariant() : null;

    // depth counts the resolutions in progress, which bounds the recursion; extent.Depth the reference chain the result
    // is built through, which the cap judges whatever order the properties resolve in. level is how many blocks of the
    // value being built these values are inside. The values themselves come back when nothing in them changes.
    private IReadOnlyList<CssComponentValue>? Substitute(
        IReadOnlyList<CssComponentValue> values,
        int depth,
        int level,
        ref Extent extent
    )
    {
        if (depth > MaxDepth)
        {
            Fail(CssIssueKind.InvalidVariable, "var() nested over 32 levels");
            return null;
        }
        List<CssComponentValue>? result = null;
        for (int i = 0; i < values.Count; i++)
        {
            CssComponentValue value = values[i];
            IReadOnlyList<CssComponentValue>? inner;
            switch (value)
            {
                case CssFunction function
                    when function.Name.Equals("var", StringComparison.OrdinalIgnoreCase)
                        || function.Name.Equals("env", StringComparison.OrdinalIgnoreCase):
                    if (Reference(function, depth, level, ref extent) is not { } spliced)
                        return null;
                    if (values.Count == 1)
                        return spliced;
                    result ??= Copy(values, i, ref extent);
                    if (result is null)
                        return null;
                    result.AddRange(spliced);
                    continue;
                case CssFunction function:
                    extent.Length += function.Name.Length + 2;
                    if ((inner = Inside(function.Arguments, depth, level, ref extent)) is null)
                        return null;
                    if (!ReferenceEquals(inner, function.Arguments))
                    {
                        value = new CssFunction(function.Name, inner);
                        extent.Objects += BlockLength;
                    }
                    break;
                case CssSimpleBlock block:
                    extent.Length += 2;
                    if ((inner = Inside(block.Contents, depth, level, ref extent)) is null)
                        return null;
                    if (!ReferenceEquals(inner, block.Contents))
                    {
                        value = new CssSimpleBlock(block.Opening, inner);
                        extent.Objects += BlockLength;
                    }
                    break;
                default:
                    extent.Length += CssComponentWriter.Length(value);
                    break;
            }
            if (!Fits(extent))
                return null;
            if (!ReferenceEquals(value, values[i]))
            {
                result ??= Copy(values, i, ref extent);
                if (result is null)
                    return null;
            }
            result?.Add(value);
        }
        // Computed styles keep the list, and appending to it may have doubled its memory.
        result?.TrimExcess();
        return result ?? values;
    }

    private IReadOnlyList<CssComponentValue>? Inside(
        IReadOnlyList<CssComponentValue> values,
        int depth,
        int level,
        ref Extent extent
    )
    {
        extent.Nesting = Math.Max(extent.Nesting, level + 1);
        if (!Fits(extent))
            return null;
        if (_open >= MaxOpen || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            Fail(CssIssueKind.InvalidVariable, "var() substitution nested too deep");
            return null;
        }
        _open++;
        IReadOnlyList<CssComponentValue>? result = Substitute(values, depth, level + 1, ref extent);
        _open--;
        return result;
    }

    // The start of a list that will differ from the declared one.
    private List<CssComponentValue>? Copy(IReadOnlyList<CssComponentValue> values, int count, ref Extent extent)
    {
        if (!Build(ref extent))
            return null;
        extent.Objects += ListLength;
        var copy = new List<CssComponentValue>(values.Count);
        for (int i = 0; i < count; i++)
            copy.Add(values[i]);
        return copy;
    }

    // var( <custom-property-name> [, <fallback>]? ) and env( <custom-ident> <integer>* [, <fallback>]? )
    private IReadOnlyList<CssComponentValue>? Reference(CssFunction function, int depth, int level, ref Extent extent)
    {
        bool isEnvironment = function.Name.Equals("env", StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<CssComponentValue> arguments = function.Arguments;
        int i = 0;
        while (i < arguments.Count && arguments[i] is CssToken { Kind: CssTokenKind.Whitespace })
            i++;
        if (
            i >= arguments.Count
            || arguments[i] is not CssToken { Kind: CssTokenKind.Ident } nameToken
            || (!isEnvironment && !nameToken.Value.StartsWith("--", StringComparison.Ordinal))
        )
            return null;
        i++;
        while (
            i < arguments.Count
            && (
                arguments[i] is CssToken { Kind: CssTokenKind.Whitespace }
                || (isEnvironment && arguments[i] is CssToken { Kind: CssTokenKind.Number })
            )
        )
            i++;
        bool hasFallback = i < arguments.Count && arguments[i] is CssToken { Kind: CssTokenKind.Comma };
        if (!hasFallback && i < arguments.Count)
            return null;

        if (isEnvironment && Array.IndexOf(SafeAreaInsets, nameToken.Value) >= 0)
        {
            extent.Length += CssComponentWriter.Length(NoInset[0]);
            return Fits(extent) ? NoInset : null;
        }
        if (!isEnvironment && Get(nameToken.Value, depth + 1) is { } value)
        {
            if (value.Depth + 1 > MaxDepth)
            {
                Fail(CssIssueKind.InvalidVariable, "var() nested over 32 levels");
                return null;
            }
            extent.Depth = Math.Max(extent.Depth, value.Depth + 1);
            extent.Nesting = Math.Max(extent.Nesting, level + value.Nesting);
            extent.Length += value.Length;
            extent.Shared = value;
            return Fits(extent) ? value.Values : null;
        }
        if (!hasFallback)
        {
            Fail(CssIssueKind.InvalidVariable, nameToken.Value);
            return null;
        }
        int start = i + 1;
        int end = arguments.Count;
        while (start < end && arguments[start] is CssToken { Kind: CssTokenKind.Whitespace })
            start++;
        while (end > start && arguments[end - 1] is CssToken { Kind: CssTokenKind.Whitespace })
            end--;
        if (!Build(ref extent))
            return null;
        extent.Objects += ListLength;
        var fallback = new List<CssComponentValue>(end - start);
        for (int j = start; j < end; j++)
            fallback.Add(arguments[j]);
        return Substitute(fallback, depth + 1, level, ref extent);
    }

    private bool Fits(in Extent extent)
    {
        if (extent.Length > MaxLength)
            Fail(CssIssueKind.InvalidVariable, "var() substitution over 64 KiB");
        else if (extent.Nesting > MaxNesting)
            Fail(CssIssueKind.InvalidVariable, $"var() substitution nested over {MaxNesting} blocks");
        else
            return true;
        return false;
    }

    // Whether the element and the document may still build values; what this one takes is spent once it is built.
    private bool Build(ref Extent extent)
    {
        extent.Built = true;
        if (_spent < MaxElementLength && !budget.IsSpent)
            return true;
        Fail(CssIssueKind.InvalidVariable, "var() substitutions over the element's or the document's total");
        return false;
    }

    private void Spend(int length)
    {
        _spent += length;
        budget.Spend(length);
    }

    private void Fail(CssIssueKind kind, string subject)
    {
        LastFailure ??= kind;
        FailureSubject ??= subject;
    }

    internal void ClearFailure()
    {
        LastFailure = null;
        FailureSubject = null;
    }
}
