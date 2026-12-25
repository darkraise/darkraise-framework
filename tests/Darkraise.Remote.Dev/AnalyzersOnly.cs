using System.Diagnostics.CodeAnalysis;
using Darkraise.Testing.Running;

// In place of what the test registry's generator writes, in the pass that only runs the analyzers: they would spend a third of their
// time on that generated code. The generator's assembly also holds the suppressor of CA1822 for test methods, so this line stands in.
[assembly: SuppressMessage(
    "Performance",
    "CA1822:Mark members as static",
    Justification = "A test method is an instance method.",
    Scope = "namespaceanddescendants",
    Target = "~N:Darkraise.Tests.Remote"
)]

internal static class DarkraiseTestRegistry
{
    public static List<TestCase> Build() => [];

    private static void Main() { }
}
