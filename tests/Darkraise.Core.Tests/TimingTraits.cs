using Darkraise.Testing.Running;

namespace Darkraise.Tests;

// The rule behind the tests that hold Category=Timing to the tests that need it.
internal static class TimingTraits
{
    // What is wrong with each of the tests, by its id without the arguments: it is not there, or has not the trait.
    public static IReadOnlyList<string> Unmarked(IEnumerable<TestCase> cases, IEnumerable<string> ids)
    {
        TestCase[] all = [.. cases];
        List<string> unmarked = [];
        foreach (string id in ids)
        {
            TestCase[] matching = [.. all.Where(c => c.Id == id || c.Id.StartsWith(id + "[", StringComparison.Ordinal))];
            if (matching.Length == 0)
                unmarked.Add($"{id}: no such test");
            else if (matching.Any(c => !c.Traits.Any(t => t.Key == "Category" && t.Value == "Timing")))
                unmarked.Add($"{id}: missing Category=Timing");
        }
        return unmarked;
    }
}
