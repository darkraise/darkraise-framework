using Xunit.v3;

namespace Darkraise.Imaging.Tests;

// Marks a test that also runs on Linux and macOS: it creates its engine with EngineRuntime.Create and no
// Windows backend, and names no WIC or DirectWrite type. The portable CI job runs exactly the tests that
// carry this trait.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class PortableAttribute : Attribute, ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Category", "Portable")];
}
