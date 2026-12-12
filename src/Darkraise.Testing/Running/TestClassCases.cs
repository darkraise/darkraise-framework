using System.ComponentModel;
using System.Globalization;

namespace Darkraise.Testing.Running;

/// <summary>
/// Builds the cases of one test class. The generated registry is its only caller: a hand-built list of cases
/// creates each <see cref="TestCase"/> itself.
/// </summary>
/// <param name="group">The class's full name, which is the group of its cases.</param>
/// <param name="namespace">The class's namespace; empty for the global namespace.</param>
/// <param name="typeName">The class's metadata name below its namespace.</param>
/// <param name="resources">The resources every case of the class holds.</param>
/// <param name="runsAlone">Whether the class's cases run with nothing beside them.</param>
/// <param name="classTraits">The class's trait attributes.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TestClassCases(
    string group,
    string @namespace,
    string typeName,
    string[] resources,
    bool runsAlone,
    ITraitAttribute[] classTraits
)
{
    private FixtureRegistration[]? fixtures;
    private string[]? activeResources;

    /// <summary>Register the shared scopes used by this class.</summary>
    public void SetFixtures(params FixtureRegistration[] registrations) => fixtures = registrations;

    /// <summary>Append the current method's resource keys to those of the class.</summary>
    public void SetMethodResources(params string[] names) =>
        activeResources = names.Length == 0 ? resources : [.. resources, .. names];

    /// <summary>Resolve a statically bound skip condition before expanding the method's data.</summary>
    public static FactAttribute Conditional(FactAttribute attribute, bool skip)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        attribute.Skip = skip ? attribute.Skip ?? "condition was met" : null;
        return attribute;
    }

    /// <summary>Register adjacent synchronous facts with a shared generated dispatcher.</summary>
    public void AddPlainFacts(
        List<TestCase> cases,
        DiscoveryFilter? filter,
        string methods,
        string path,
        ReadOnlySpan<int> lines,
        Action<int, TestContext> dispatch
    )
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(methods);
        ArgumentNullException.ThrowIfNull(dispatch);
        int index = 0;
        foreach (var range in methods.AsSpan().Split('\n'))
        {
            string method = methods[range];
            string id = group + "." + method;
            int slot = index++;
            if (filter is null || filter.Matches(id))
                AddPlainFact(cases, id, method, "System.Void", path, lines[slot], Bind(dispatch, slot));
        }

        static Func<TestContext, ValueTask> Bind(Action<int, TestContext> invoke, int slot) =>
            context =>
            {
                invoke(slot, context);
                return default;
            };
    }

    // Keep source construction and List.Add in one shared method even under NativeAOT.
    /// <summary>Register a plain fact without allocating an attribute.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public void AddPlainFact(
        List<TestCase> cases,
        string id,
        string method,
        string returnType,
        string path,
        int line,
        Func<TestContext, ValueTask> body
    )
    {
        ArgumentNullException.ThrowIfNull(cases);
        cases.Add(Case(id, id, null, 0, Traits(null), Source(method, [], returnType, path, line), body));
    }

    /// <summary>Builds a fact's case.</summary>
    /// <param name="id">The case's identifier.</param>
    /// <param name="attribute">The method's test attribute.</param>
    /// <param name="methodTraits">The method's trait attributes, or <see langword="null"/> for none.</param>
    /// <param name="source">Where the method is declared.</param>
    /// <param name="body">The case's body.</param>
    /// <returns>The case.</returns>
    public TestCase Fact(
        string id,
        FactAttribute attribute,
        ITraitAttribute[]? methodTraits,
        TestSource source,
        Func<TestContext, ValueTask> body
    )
    {
        ArgumentNullException.ThrowIfNull(attribute);
        return Case(
            id,
            attribute.DisplayName ?? id,
            attribute.Skip,
            attribute.Timeout,
            Traits(methodTraits),
            source,
            body,
            attribute
        );
    }

    /// <summary>Builds one case of the class.</summary>
    /// <param name="id">The case's identifier.</param>
    /// <param name="displayName">The name printed for the case.</param>
    /// <param name="skip">Why the case is skipped, or <see langword="null"/>.</param>
    /// <param name="timeout">The case's time limit in milliseconds; zero or less means the run's default.</param>
    /// <param name="traits">The case's traits, from <see cref="Traits"/>.</param>
    /// <param name="source">Where the method is declared.</param>
    /// <param name="body">The case's body.</param>
    /// <param name="attribute">Optional execution policy for a generated case.</param>
    /// <returns>The case.</returns>
    public TestCase Case(
        string id,
        string displayName,
        string? skip,
        int timeout,
        KeyValuePair<string, string>[] traits,
        TestSource source,
        Func<TestContext, ValueTask> body,
        FactAttribute? attribute = null
    ) =>
        new()
        {
            Id = id,
            DisplayName = displayName,
            Group = group,
            MethodResourcesOnly = resources.Length == 0 && activeResources is { Length: > 0 },
            Resources = activeResources ?? resources,
            Fixtures = fixtures,
            Explicit = attribute?.Explicit ?? false,
            RunsAlone = runsAlone,
            Traits = traits,
            Timeout = timeout > 0 ? TimeSpan.FromMilliseconds(timeout) : null,
            Skip = skip,
            Source = source,
            Body =
                attribute is not null && (attribute.Repeat != 1 || attribute.Retry != 0)
                    ? WithAttempts(body, attribute.Repeat, attribute.Retry)
                    : body,
        };

    private static Func<TestContext, ValueTask> WithAttempts(Func<TestContext, ValueTask> body, int repeat, int retry) =>
        async context =>
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(repeat, 1);
            ArgumentOutOfRangeException.ThrowIfNegative(retry);
            for (int iteration = 0; iteration < repeat; iteration++)
            {
                for (int attempt = 0; ; attempt++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        await body(context).ConfigureAwait(false);
                        break;
                    }
                    catch (Exception ex)
                        when (attempt < retry
                            && ex is not (SkipException or OperationCanceledException or AggregateException)
                            && !context.CancellationToken.IsCancellationRequested
                        )
                    {
                        context.TestOutputHelper.WriteLine($"Iteration {iteration + 1}, attempt {attempt + 1} failed. {ex}");
                    }
                }
            }
        };

    /// <summary>Describes where a method of the class is declared.</summary>
    /// <param name="method">The method's name.</param>
    /// <param name="parameters">The full names of the method's parameter types.</param>
    /// <param name="returnType">The full name of the method's return type.</param>
    /// <param name="path">The path of the file that declares the method.</param>
    /// <param name="line">The 1-based line of the method's name.</param>
    /// <returns>The source.</returns>
    public TestSource Source(string method, string[] parameters, string returnType, string path, int line) =>
        new(@namespace, typeName, method, parameters, returnType, path, line);

    /// <summary>Joins the class's traits with a method's.</summary>
    /// <param name="methodTraits">The method's trait attributes, or <see langword="null"/> for none.</param>
    /// <returns>The traits of the method's cases.</returns>
    public KeyValuePair<string, string>[] Traits(ITraitAttribute[]? methodTraits)
    {
        if (classTraits.Length == 0 && (methodTraits is null || methodTraits.Length == 0))
            return [];
        List<KeyValuePair<string, string>> traits = [];
        foreach (ITraitAttribute attribute in classTraits)
            traits.AddRange(attribute.GetTraits());
        foreach (ITraitAttribute attribute in methodTraits ?? [])
            traits.AddRange(attribute.GetTraits());
        return [.. traits];
    }

    /// <summary>Append row-specific traits without changing the method's traits.</summary>
    public static KeyValuePair<string, string>[] RowTraits(KeyValuePair<string, string>[] traits, TheoryDataRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Traits.Count == 0 ? traits : [.. traits, .. row.Traits];
    }

    /// <summary>Use stable keys where supplied. Reserve numeric suffixes for ordinary rows.</summary>
    public static string Row(string id, int row, string? key, ref HashSet<string>? keys)
    {
        if (key is null)
            return Row(id, row);
        if (key.Length == 0 || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException(
                "Expected a nonempty alphanumeric row key with optional hyphens or underscores.",
                nameof(key)
            );
        if (!(keys ??= new(StringComparer.Ordinal)).Add(key))
            throw new ArgumentException("Duplicate row key " + key + " in " + id, nameof(key));
        return id + "[#" + key + "]";
    }

    /// <summary>Names one row of a theory.</summary>
    /// <param name="id">The theory's identifier.</param>
    /// <param name="row">The row's 0-based index.</param>
    /// <returns>The row's identifier, <c>id[row]</c>.</returns>
    public static string Row(string id, int row) => id + "[" + row.ToString(CultureInfo.InvariantCulture) + "]";
}
