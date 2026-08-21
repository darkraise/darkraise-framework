namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System.Collections.Generic;
using System.Text.Json;

/// <summary>
/// One object in an authored script graph. <see cref="Id"/> (the file's "#") is the only identity:
/// duplicate <see cref="Name"/> values are legal and common, and name resolution in the game is
/// first-match, so keying anything by name silently redirects references.
/// </summary>
public sealed class ScriptObject
{
    public int Id { get; set; }

    public string Type { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>The "Visual.Objects" group this object was read from (e.g. "Stars", "Variables").
    /// Needed to regroup objects into the right arrays and recompute the per-category counts on
    /// write; the flat <c>Objects</c> list alone cannot recover it.</summary>
    public string Category { get; set; } = "";

    /// <summary>Parent-relative offset, not a world coordinate. World position is the sum up the
    /// <see cref="Parent"/> chain; storing a resolved value would corrupt the file on write.</summary>
    public int PosX { get; set; }

    public int PosY { get; set; }

    /// <summary>Id of the visual attachment parent, or -1. Attachment, not containment — the corpus
    /// attaches stars to ships and conditions to dialog messages.</summary>
    public int Parent { get; set; } = -1;

    /// <summary>Every type-specific field, kept verbatim so fields this build does not interpret
    /// still round-trip.</summary>
    public Dictionary<string, JsonElement> Payload { get; } = [];
}
