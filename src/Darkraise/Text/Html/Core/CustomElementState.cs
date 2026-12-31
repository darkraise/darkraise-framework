namespace Darkraise.Text.Html.Core;

/// <summary>What became of an element that a script may define (DOM §4.9).</summary>
internal enum CustomElementState : byte
{
    /// <summary>No class was tried on it.</summary>
    Undefined,

    /// <summary>Its class's constructor runs or is about to.</summary>
    Upgrading,

    /// <summary>It is an object of its class.</summary>
    Custom,

    /// <summary>The constructor threw: it stays an element without a class.</summary>
    Failed,
}
