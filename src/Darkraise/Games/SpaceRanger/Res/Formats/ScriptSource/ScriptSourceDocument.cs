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

    /// <summary>The script name every <c>CT("Script.&lt;name&gt;.N")</c> reference in this document
    /// points at. Empty means it matches <see cref="ScriptName"/>, which is the case for every
    /// authored source; it differs only on a script cloned from another, whose binary still names the
    /// table it was copied from. Renaming a script without carrying this orphans its translations.</summary>
    public string TextTableName { get; set; } = "";

    /// <summary>Which writer generation this document's scalar-value padding should match on write.
    /// <see cref="RsonReader"/> infers this from the source file; a document not read from a file
    /// defaults to <see cref="RsonNumberPadding.FlatTwo"/>, the majority convention across the mod
    /// corpus (89 of 117 files) — see <see cref="RsonNumberPadding"/> for the full breakdown.</summary>
    public RsonNumberPadding Padding { get; set; } = RsonNumberPadding.FlatTwo;

    /// <summary>Whether the header carries the ".Count" block (GraphPoint/GraphLink/GraphRectText
    /// plus one line per object category). A third writer generation omits it outright: 12 of the
    /// 213 corpus files have no such key, and that absence is their only deviation from the block's
    /// recomputed values. The counts are still derived on write, so this only decides whether they
    /// are emitted.</summary>
    public bool EmitHeaderCounts { get; set; } = true;

    public List<ScriptObject> Objects { get; } = [];

    public List<ScriptLink> Links { get; } = [];

    public List<ScriptRect> Rects { get; } = [];

    public List<ScriptTextEntry> Text { get; } = [];

    /// <summary>Header keys this build does not model, kept so a write reproduces them.</summary>
    public Dictionary<string, JsonElement> UnknownHeaderFields { get; } = [];

    public ScriptObject? FindById(int id) => Objects.FirstOrDefault(o => o.Id == id);
}
