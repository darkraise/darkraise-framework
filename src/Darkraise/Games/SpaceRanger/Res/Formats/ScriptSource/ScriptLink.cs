namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

/// <summary>One link between two objects, addressed by <see cref="ScriptObject.Id"/>.</summary>
public sealed class ScriptLink
{
    public string Type { get; set; } = "TGraphLink";

    public int Begin { get; set; }

    public int End { get; set; }

    /// <summary>Parallel-edge offset. Purely visual, but it must round-trip.</summary>
    public int Nom { get; set; }

    public bool Arrow { get; set; }
}
