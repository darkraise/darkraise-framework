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

    /// <summary>Whether this document's <c>CT()</c> references are kept as references rather than
    /// inlined into text. Set when derivation could not inline safely — the table did not resolve, or a
    /// referenced row's text is duplicated by an earlier row. False for every authored source.
    /// <para/>
    /// It lives HERE, not on the Modder's document wrapper, because it must survive a reopen: a mode
    /// lost on reopen would let the next save extract the verbatim identifier strings as text.</summary>
    public bool PreserveTextReferences { get; set; }

    /// <summary>Why this document cannot reproduce the binary it was derived from, or empty when it
    /// can. Persisted for the same reason as the mode: the Modder's own LossyReason is set only at
    /// derive time, so a document saved and reopened would otherwise compile over the shipped script
    /// with no gate at all.</summary>
    public string LossyReason { get; set; } = "";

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

    /// <summary>Non-array keys found inside the "Visual.Objects" group object beside the category
    /// arrays. RScript 4.15f's decompiler writes <c>"ConstellationCount": 0</c> there; nothing in
    /// this build reads it, but a write must put it back.</summary>
    public Dictionary<string, JsonElement> UnknownObjectGroupFields { get; } = [];

    /// <summary>Every BlockPar this document was read from, in the order the reader walked them
    /// (a block before its own children), carrying only what the value tree itself cannot express:
    /// whether the writer emitted its sort index and, when it did, the raw index bytes. Empty for a
    /// document that did not come from a `.svr`.</summary>
    public List<BlockParSorting> BlockParSorting { get; } = [];

    public ScriptObject? FindById(int id) => Objects.FirstOrDefault(o => o.Id == id);
}

/// <summary>One BlockPar's sort metadata, as stored in the binary. <see cref="EntrySortIndices"/>
/// holds one 8-byte index per entry when <see cref="Sorted"/> is true and is empty otherwise; the
/// bytes are kept verbatim because nothing in this build interprets them, only reproduces them.</summary>
public sealed class BlockParSorting
{
    public bool Sorted { get; set; }

    public List<byte[]> EntrySortIndices { get; } = [];
}
