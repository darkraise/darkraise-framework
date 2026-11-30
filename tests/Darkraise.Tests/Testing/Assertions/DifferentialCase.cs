namespace Darkraise.Tests.Testing.Assertions;

internal sealed record DifferentialCase(string Overload, string Name, bool ExpectPass, Action Xunit, Action Framework);

internal enum DifferentialOutcome
{
    Pass,
    Fail,
    Skip,

    // A usage guard (ArgumentException and its subclasses, InvalidOperationException): a failing row may refuse its
    // argument, and then both sides must refuse it.
    Refused,

    // Anything else thrown that is not an assertion failure: it never agrees with an expected outcome.
    Crash,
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
        catch (Exception exception)
            when (exception is Xunit.Sdk.IAssertionException or Darkraise.Testing.AssertionFailedException)
        {
            return DifferentialOutcome.Fail;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return DifferentialOutcome.Refused;
        }
        catch (Exception)
        {
            return DifferentialOutcome.Crash;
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
