using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Testing;

/// <summary>An attribute that gives a test or a test class traits.</summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "xUnit's name.")]
public interface ITraitAttribute
{
    /// <summary>The traits, as name and value pairs.</summary>
    /// <returns>The traits.</returns>
    IReadOnlyCollection<KeyValuePair<string, string>> GetTraits();
}
