namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

/// <summary>One row of the build's string-extraction cache. Identifiers are reused by content on
/// rebuild, so they are stable and must never be renumbered.</summary>
public sealed class ScriptTextEntry
{
    public int Id { get; set; }

    public string Text { get; set; } = "";
}
