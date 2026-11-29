namespace Darkraise.Tests.Data.Guards.Acceptance.Positions.Metadata;

// The target of the pair under test: a namespace the layer table does not let Sql reference.
internal class Marker
{
    internal static void Touch() { }
}

internal interface IMarker;

internal sealed class MarkerException : Exception;

internal sealed class MarkerArgs : EventArgs;

[AttributeUsage(AttributeTargets.All)]
internal sealed class TagAttribute : Attribute;
