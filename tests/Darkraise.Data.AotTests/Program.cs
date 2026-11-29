using Darkraise.Data.Testing;

namespace Darkraise.Data.AotTests;

internal static class Program
{
    static Task<int> Main(string[] args)
    {
        foreach (BehaviourTest test in BehaviourSuite.All)
            Console.WriteLine(test.Name);
        return Task.FromResult(0);
    }
}
