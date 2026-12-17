namespace Darkraise.Css.Cascade;

/// <summary>A custom property's computed value: its tokens with every <c>var()</c> substituted.</summary>
internal sealed class CustomValue(IReadOnlyList<CssComponentValue> values, int length, int depth = 0)
{
    // The longest chain of var() references the value was built through: 0 for a value without var().
    internal int Depth { get; } = depth;

    internal IReadOnlyList<CssComponentValue> Values { get; } = values;

    // The length of its text, which the substitution cap counts.
    internal int Length { get; } = length;
}

/// <summary>
/// Resolves one element's custom properties and substitutes <c>var()</c> (CSS Variables 1 §3): properties in a cycle
/// are invalid, and a substitution past <see cref="MaxLength"/> characters or <see cref="MaxDepth"/> nested references
/// is invalid, which bounds the exponential growth of variables that repeat each other.
/// </summary>
internal sealed class VarResolver
{
    internal const int MaxLength = 64 * 1024;
    internal const int MaxDepth = 32;

    private enum State : byte
    {
        Resolving,
        Done,
    }

    private readonly IReadOnlyDictionary<string, CascadeDeclaration> _declared;
    private readonly IReadOnlyDictionary<string, CustomValue> _inherited;
    private readonly Dictionary<string, CustomValue> _result;
    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);
    private readonly List<string> _stack = [];
    private readonly HashSet<string> _cyclic = new(StringComparer.Ordinal);

    internal VarResolver(
        IReadOnlyDictionary<string, CascadeDeclaration> declared,
        IReadOnlyDictionary<string, CustomValue> inherited
    )
    {
        _declared = declared;
        _inherited = inherited;
        _result = new Dictionary<string, CustomValue>(inherited, StringComparer.Ordinal);
    }

    // Why the last substitution failed, for the report; null when none did.
    internal CssIssueKind? LastFailure { get; private set; }

    internal string? FailureSubject { get; private set; }

    internal IReadOnlyDictionary<string, CustomValue> ResolveAll()
    {
        foreach (string name in _declared.Keys)
            Get(name, 0);
        return _result;
    }

    /// <summary>The value with every <c>var()</c> substituted, or null when the value is invalid at computed-value time.</summary>
    internal List<CssComponentValue>? Substitute(IReadOnlyList<CssComponentValue> values)
    {
        int length = 0;
        int valueDepth = 0;
        return Substitute(values, 0, ref length, ref valueDepth);
    }

    private CustomValue? Get(string name, int depth)
    {
        if (!_declared.TryGetValue(name, out CascadeDeclaration? declaration))
            return _inherited.GetValueOrDefault(name);
        if (_states.TryGetValue(name, out State state))
        {
            if (state == State.Done)
                return _result.GetValueOrDefault(name);
            for (int i = _stack.LastIndexOf(name); i < _stack.Count; i++)
                _cyclic.Add(_stack[i]);
            Fail(CssIssueKind.InvalidVariable, name + " (cycle)");
            return null;
        }

        _states[name] = State.Resolving;
        _stack.Add(name);
        CustomValue? value = Keyword(declaration.Raw) switch
        {
            "initial" => null,
            "inherit" or "unset" or "revert" or "revert-layer" => _inherited.GetValueOrDefault(name),
            _ => Compute(declaration.Raw, depth),
        };
        _stack.RemoveAt(_stack.Count - 1);
        _states[name] = State.Done;
        if (_cyclic.Contains(name))
            value = null;
        if (value is null)
            _result.Remove(name);
        else
            _result[name] = value;
        return value;
    }

    private CustomValue? Compute(IReadOnlyList<CssComponentValue> raw, int depth)
    {
        int length = 0;
        int valueDepth = 0;
        List<CssComponentValue>? values = Substitute(raw, depth, ref length, ref valueDepth);
        return values is null ? null : new CustomValue(values, length, valueDepth);
    }

    private static string? Keyword(IReadOnlyList<CssComponentValue> raw) =>
        raw is [CssToken { Kind: CssTokenKind.Ident } ident] ? ident.Value.ToLowerInvariant() : null;

    // depth counts the resolutions in progress, which bounds the recursion; valueDepth the reference chain the result
    // is built through, which the cap judges whatever order the properties resolve in.
    private List<CssComponentValue>? Substitute(
        IReadOnlyList<CssComponentValue> values,
        int depth,
        ref int length,
        ref int valueDepth
    )
    {
        if (depth > MaxDepth)
        {
            Fail(CssIssueKind.InvalidVariable, "var() nested over 32 levels");
            return null;
        }
        var result = new List<CssComponentValue>(values.Count);
        foreach (CssComponentValue value in values)
        {
            switch (value)
            {
                case CssFunction function when function.Name.Equals("var", StringComparison.OrdinalIgnoreCase):
                    if (!Var(function, depth, result, ref length, ref valueDepth))
                        return null;
                    break;
                case CssFunction function:
                    length += function.Name.Length + 2;
                    if (Substitute(function.Arguments, depth, ref length, ref valueDepth) is not { } arguments)
                        return null;
                    result.Add(new CssFunction(function.Name, arguments));
                    break;
                case CssSimpleBlock block:
                    length += 2;
                    if (Substitute(block.Contents, depth, ref length, ref valueDepth) is not { } contents)
                        return null;
                    result.Add(new CssSimpleBlock(block.Opening, contents));
                    break;
                default:
                    length += CssComponentWriter.Length(value);
                    result.Add(value);
                    break;
            }
            if (length > MaxLength)
            {
                Fail(CssIssueKind.InvalidVariable, "var() substitution over 64 KiB");
                return null;
            }
        }
        return result;
    }

    // var( <custom-property-name> [, <fallback>]? )
    private bool Var(CssFunction function, int depth, List<CssComponentValue> into, ref int length, ref int valueDepth)
    {
        IReadOnlyList<CssComponentValue> arguments = function.Arguments;
        int i = 0;
        while (i < arguments.Count && arguments[i] is CssToken { Kind: CssTokenKind.Whitespace })
            i++;
        if (
            i >= arguments.Count
            || arguments[i] is not CssToken { Kind: CssTokenKind.Ident } nameToken
            || !nameToken.Value.StartsWith("--", StringComparison.Ordinal)
        )
            return false;
        i++;
        while (i < arguments.Count && arguments[i] is CssToken { Kind: CssTokenKind.Whitespace })
            i++;
        bool hasFallback = i < arguments.Count && arguments[i] is CssToken { Kind: CssTokenKind.Comma };
        if (!hasFallback && i < arguments.Count)
            return false;

        if (Get(nameToken.Value, depth + 1) is { } value)
        {
            if (value.Depth + 1 > MaxDepth)
            {
                Fail(CssIssueKind.InvalidVariable, "var() nested over 32 levels");
                return false;
            }
            valueDepth = Math.Max(valueDepth, value.Depth + 1);
            length += value.Length;
            if (length > MaxLength)
            {
                Fail(CssIssueKind.InvalidVariable, "var() substitution over 64 KiB");
                return false;
            }
            into.AddRange(value.Values);
            return true;
        }
        if (!hasFallback)
        {
            Fail(CssIssueKind.InvalidVariable, nameToken.Value);
            return false;
        }
        var fallback = new List<CssComponentValue>(arguments.Count - i - 1);
        for (int j = i + 1; j < arguments.Count; j++)
            fallback.Add(arguments[j]);
        while (fallback.Count > 0 && fallback[0] is CssToken { Kind: CssTokenKind.Whitespace })
            fallback.RemoveAt(0);
        while (fallback.Count > 0 && fallback[^1] is CssToken { Kind: CssTokenKind.Whitespace })
            fallback.RemoveAt(fallback.Count - 1);
        if (Substitute(fallback, depth + 1, ref length, ref valueDepth) is not { } substituted)
            return false;
        into.AddRange(substituted);
        return true;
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
