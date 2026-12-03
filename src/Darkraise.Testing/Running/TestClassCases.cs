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
        return Case(id, attribute.DisplayName ?? id, attribute.Skip, attribute.Timeout, Traits(methodTraits), source, body);
    }

    /// <summary>Builds one case of the class.</summary>
    /// <param name="id">The case's identifier.</param>
    /// <param name="displayName">The name printed for the case.</param>
    /// <param name="skip">Why the case is skipped, or <see langword="null"/>.</param>
    /// <param name="timeout">The case's time limit in milliseconds; zero or less means the run's default.</param>
    /// <param name="traits">The case's traits, from <see cref="Traits"/>.</param>
    /// <param name="source">Where the method is declared.</param>
    /// <param name="body">The case's body.</param>
    /// <returns>The case.</returns>
    public TestCase Case(
        string id,
        string displayName,
        string? skip,
        int timeout,
        KeyValuePair<string, string>[] traits,
        TestSource source,
        Func<TestContext, ValueTask> body
    ) =>
        new()
        {
            Id = id,
            DisplayName = displayName,
            Group = group,
            Resources = resources,
            RunsAlone = runsAlone,
            Traits = traits,
            Timeout = timeout > 0 ? TimeSpan.FromMilliseconds(timeout) : null,
            Skip = skip,
            Source = source,
            Body = body,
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

    /// <summary>Names one row of a theory.</summary>
    /// <param name="id">The theory's identifier.</param>
    /// <param name="row">The row's 0-based index.</param>
    /// <returns>The row's identifier, <c>id[row]</c>.</returns>
    public static string Row(string id, int row) => id + "[" + row.ToString(CultureInfo.InvariantCulture) + "]";
}
