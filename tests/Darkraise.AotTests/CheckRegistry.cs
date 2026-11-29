namespace Darkraise.AotTests;

internal static class CheckRegistry
{
    public static IReadOnlyList<Check> All { get; } = Build();

    private static List<Check> Build()
    {
        List<Check> checks = [];
        return checks;
    }
}
