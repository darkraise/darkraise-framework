namespace Darkraise.Tests.Remote.Guards.Fixtures.Positions.Sftp;

// The targets: the Telnet row may not reference the Sftp row, so every reference to one of these is a violation.
internal class Thing
{
    internal static void Touch() { }
}

internal interface IThing;

[AttributeUsage(AttributeTargets.All)]
internal sealed class ThingAttribute : Attribute;

internal sealed class ThingException : Exception;

internal delegate void ThingHandler();
