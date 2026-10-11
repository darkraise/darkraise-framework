using Xunit.v3;

namespace Darkraise.Imaging.Tests;

// Marks a test class that reads a fixture Git LFS stores (the DCP, PSD and pre-move .dfp corpus under
// assets/verification/corpus). A checkout without LFS sees pointer files there, so the portable CI jobs exclude
// Category=Corpus; the Windows jobs check LFS out and run it.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class CorpusAttribute : Attribute, ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Category", "Corpus")];
}
