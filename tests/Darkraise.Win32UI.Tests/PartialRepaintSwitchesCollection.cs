namespace Darkraise.Win32UI.Tests;

/// <summary>Tests that write a <c>PartialRepaint</c> switch run here, one at a time, and restore it in <c>finally</c>.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Naming",
    "CA1711",
    Justification = "An xUnit collection definition, not a collection type."
)]
public sealed class PartialRepaintSwitchesCollection
{
    public const string Name = "PartialRepaintSwitches";
}
