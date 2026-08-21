namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System.Collections.Generic;
using System.Text.Json;

/// <summary>An annotation rectangle. Held as raw fields because nothing in this plan interprets
/// them, and 33 of 117 corpus files would fail fidelity if they were dropped.</summary>
public sealed class ScriptRect
{
    public Dictionary<string, JsonElement> Fields { get; } = [];
}
