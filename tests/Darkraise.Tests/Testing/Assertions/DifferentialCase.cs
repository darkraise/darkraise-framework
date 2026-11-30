namespace Darkraise.Tests.Testing.Assertions;

internal sealed record DifferentialCase(string Overload, string Name, bool ExpectPass, Action Xunit, Action Framework);

internal enum DifferentialOutcome
{
    Pass,
    Fail,
    Skip,
}

internal static class Differential
{
    public static DifferentialOutcome Outcome(Action action)
    {
        try
        {
            action();
            return DifferentialOutcome.Pass;
        }
        catch (Exception exception) when (exception.GetType().Name == "SkipException")
        {
            return DifferentialOutcome.Skip;
        }
        catch (Exception)
        {
            return DifferentialOutcome.Fail;
        }
    }
}

internal static partial class DifferentialCases
{
    public static IReadOnlyList<DifferentialCase> All =>
        field ??= [.. Basic, .. Equality, .. Collections, .. Strings, .. Ranges, .. Types, .. Exceptions];

    private static DifferentialCase Case(string overload, string name, bool expectPass, Action xunit, Action framework) =>
        new(overload, name, expectPass, xunit, framework);
}
