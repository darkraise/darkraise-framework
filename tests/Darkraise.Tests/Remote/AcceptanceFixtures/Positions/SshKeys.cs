namespace Darkraise.Tests.Remote.Acceptance.Positions.Ssh.Keys;

internal class KeyBase;

internal interface IKeyContract;

internal sealed class KeyArgs : EventArgs;

internal sealed class KeyException : Exception;

[AttributeUsage(AttributeTargets.All)]
internal sealed class TagAttribute : Attribute;

internal sealed class Marker
{
    internal static void Touch() { }
}
