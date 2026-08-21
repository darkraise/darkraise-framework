namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>
/// An authored RScript project, independent of whether it came from JSON (.rson) or binary (.svr).
/// </summary>
public sealed class ScriptSourceDocument
{
    /// <summary>0x22334455 in every real file, shared with the binary format's magic.</summary>
    public int FileId { get; set; }

    public int FileVersion { get; set; }

    public int ViewPosX { get; set; }

    public int ViewPosY { get; set; }

    public string ScriptName { get; set; } = "";

    public string ScriptFileOut { get; set; } = "";

    public string ScriptTextOut { get; set; } = "";

    public List<ScriptObject> Objects { get; } = [];

    public List<ScriptLink> Links { get; } = [];

    public List<ScriptRect> Rects { get; } = [];

    public List<ScriptTextEntry> Text { get; } = [];

    /// <summary>Header keys this build does not model, kept so a write reproduces them.</summary>
    public Dictionary<string, JsonElement> UnknownHeaderFields { get; } = [];

    public ScriptObject? FindById(int id) => Objects.FirstOrDefault(o => o.Id == id);
}
