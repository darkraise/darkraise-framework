namespace Darkraise.Tests.Data.Guards.Fixtures.Positions.Sql;

// The targets: the Drivers row may reference no other row, so every reference to one of these is a violation.
internal class Thing
{
    internal static void Touch() { }
}

internal interface IThing;

[AttributeUsage(AttributeTargets.All)]
internal sealed class ThingAttribute : Attribute;

internal sealed class ThingException : Exception;

internal delegate void ThingHandler();
