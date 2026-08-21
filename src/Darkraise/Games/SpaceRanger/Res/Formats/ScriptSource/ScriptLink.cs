namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System.Collections.Generic;
using System.Text.Json;

/// <summary>One link between two objects, addressed by <see cref="ScriptObject.Id"/>.</summary>
public sealed class ScriptLink
{
    public string Type { get; set; } = "TGraphLink";

    public int Begin { get; set; }

    public int End { get; set; }

    /// <summary>Parallel-edge offset. Purely visual, but it must round-trip.</summary>
    public int Nom { get; set; }

    public bool Arrow { get; set; }

    /// <summary>Type-specific fields carried by link kinds other than the modelled TGraphLink shape,
    /// kept verbatim so they still round-trip: TStateLink's "Expr" and "Priority" (a transition's
    /// condition and its ordering key), TStarLink's "DistMin"/"DistMax"/"Hole", and TGroupLink's
    /// "Rel1"/"Rel2"/"WarWeightMin"/"WarWeightMax" — the corpus's only link types with fields beyond
    /// Type/Begin/End/Nom/Arrow.</summary>
    public Dictionary<string, JsonElement> Payload { get; } = [];
}
