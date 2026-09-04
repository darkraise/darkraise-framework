namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

/// <summary>
/// Writes the JSON form of an authored RScript project, byte-for-byte compatible with RScript's own
/// hand-rolled, column-aligned writer. A standard JSON writer cannot reproduce this: structurally,
/// indentation grows by 2 spaces per nesting level, an array-valued key pads its own line by exactly
/// its indent before the newline that opens "[", and whatever is the last property of an object or
/// the last element of an array ends its line with that same indent minus 2 instead of a trailing
/// comma. Those rules are identical across the whole corpus. Where a scalar value's own padding after
/// its key's colon lands, though, depends on which of two RScript writer generations produced the
/// file — see <see cref="RsonNumberPadding"/> for the two conventions, the corpus counts behind them,
/// and how <see cref="ScriptSourceDocument.Padding"/> selects between them here. All of the above was
/// derived by measuring every key-value line and every closing brace/bracket in two fixtures —
/// <c>Mod_EvoAmmoBox.rson</c> (929 same-line values, 348 structural lines) and
/// <c>Mod_ExpPhysGun_AfterQuestDone.rson</c> (one of each convention) — with zero exceptions to the
/// structural rules and zero cross-contamination between the two padding conventions.
/// </summary>
public static class RsonWriter
{
    /// <summary>Fixed schema order of the 15 object categories, matching the ".Count" header block in
    /// every corpus file. This is NOT alphabetical (that order is used instead for the categories that
    /// actually appear under "Visual.Objects" — see <see cref="Write"/>), and it is not derivable from
    /// the collections themselves, so it is hardcoded here the same way RsonReader hardcodes its known
    /// header keys.</summary>
    private static readonly string[] CategoryOrder =
    [
        "Variables",
        "Stars",
        "Planets",
        "Ships",
        "States",
        "Groups",
        "Places",
        "Items",
        "Ethers",
        "Dialogs",
        "DialogMessages",
        "DialogAnswers",
        "Operations",
        "Statements",
        "Loops",
    ];

    private static readonly HashSet<string> KnownCategories = new(CategoryOrder, StringComparer.Ordinal);

    public static void WriteFile(ScriptSourceDocument doc, string path) =>
        File.WriteAllText(path, Write(doc), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    public static string Write(ScriptSourceDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        EnsureCategoriesAreKnown(doc);
        var padding = doc.Padding;

        var sb = new StringBuilder();
        sb.Append("{\r\n");

        WriteNumber(sb, padding, 2, "FileID", doc.FileId, last: false);
        WriteNumber(sb, padding, 2, "FileVersion", doc.FileVersion, last: false);
        WriteNumber(sb, padding, 2, "ViewPos.x", doc.ViewPosX, last: false);
        WriteNumber(sb, padding, 2, "ViewPos.y", doc.ViewPosY, last: false);
        WriteString(sb, padding, 2, "ScriptName", doc.ScriptName, last: false);
        WriteString(sb, padding, 2, "ScriptFileOut", doc.ScriptFileOut, last: false);
        WriteString(sb, padding, 2, "ScriptTextOut", doc.ScriptTextOut, last: false);

        // Omitted when it matches ScriptName: no authored source carries this key, and emitting it
        // unconditionally would break the byte-identical round trip over all 213 of them.
        if (doc.TextTableName.Length > 0 && !string.Equals(doc.TextTableName, doc.ScriptName, StringComparison.Ordinal))
            WriteString(sb, padding, 2, "ScriptTextName", doc.TextTableName, last: false);

        // Omitted at their defaults, which is every authored source: emitting either unconditionally
        // would break the byte-identical round trip over all 213 of them. last: false is safe because
        // the BlockPar.EC block always follows.
        if (doc.PreserveTextReferences)
            WriteBool(sb, padding, 2, "ScriptTextPreserve", true, last: false);
        if (doc.LossyReason.Length > 0)
            WriteString(sb, padding, 2, "ScriptLossyReason", doc.LossyReason, last: false);

        // A writer generation represented by 12 of the 213 corpus files omits this whole block; for
        // those files its absence is the only deviation from the values recomputed here, so the
        // block is reproduced or dropped wholesale rather than per-line.
        if (doc.EmitHeaderCounts)
        {
            WriteNumber(sb, padding, 2, "GraphPoint.Count", doc.Objects.Count, last: false);
            WriteNumber(sb, padding, 2, "GraphLink.Count", doc.Links.Count, last: false);
            WriteNumber(sb, padding, 2, "GraphRectText.Count", doc.Rects.Count, last: false);

            var countByCategory = new Dictionary<string, int>();
            foreach (var obj in doc.Objects)
                countByCategory[obj.Category] = countByCategory.GetValueOrDefault(obj.Category) + 1;
            foreach (var category in CategoryOrder)
                WriteNumber(sb, padding, 2, category + ".Count", countByCategory.GetValueOrDefault(category), last: false);
        }

        // Visual.Objects/Visual.Links/Rect.Text are omitted entirely when their collection is empty,
        // exactly like the zero-count object categories that never appear under Visual.Objects.
        // RsonReader reads every one of these with TryGetProperty, tolerating absence, which is the
        // evidence this omission is real rather than an artifact of one fixture. Directly verified for
        // Rect.Text (Rects.Count == 0 in Mod_EvoAmmoBox.rson, key absent); Visual.Objects/Visual.Links
        // are never empty in either committed fixture, so their omission is still inferred by symmetry
        // rather than observed. "BlockPar.EC" does NOT follow this rule — see the note near the bottom
        // of this method, where it is handled on its own.
        if (doc.Objects.Count > 0)
            WriteVisualObjects(sb, padding, doc, doc.Objects);

        if (doc.Links.Count > 0)
        {
            WriteArrayHeader(sb, 2, "Visual.Links");
            for (int i = 0; i < doc.Links.Count; i++)
                WriteLink(sb, padding, 4, doc.Links[i], last: i == doc.Links.Count - 1);
            WriteArrayClose(sb, 2, last: false);
        }

        if (doc.Rects.Count > 0)
        {
            WriteArrayHeader(sb, 2, "Rect.Text");
            for (int i = 0; i < doc.Rects.Count; i++)
                WriteRect(sb, padding, 4, doc.Rects[i], last: i == doc.Rects.Count - 1);
            WriteArrayClose(sb, 2, last: false);
        }

        // RsonReader's KnownHeaderKeys lists "BlockPar.EC" but not "BlockPar.EC.Total.Strings", and
        // the latter fails the ".Count" suffix check too (it ends in ".Strings"), so the reader files
        // it under UnknownHeaderFields rather than dropping it like every other count field. It is
        // still exactly that: doc.Text.Count, written explicitly below in its correct position. Left
        // in the generic pass at the bottom, it would be written a second time at the tail of the
        // document.
        int unknownCount = doc.UnknownHeaderFields.Count(f => f.Key != "BlockPar.EC.Total.Strings");
        bool hasUnknown = unknownCount > 0;
        bool hasText = doc.Text.Count > 0;

        // "BlockPar.EC" always follows unconditionally (see the note below), so this field is never
        // the document's last property.
        WriteNumber(sb, padding, 2, "BlockPar.EC.Total.Strings", doc.Text.Count, last: false);

        // Unlike Visual.Objects/Visual.Links/Rect.Text above, "BlockPar.EC" is written even when
        // Text.Count is 0: Mod_ExpPhysGun_AfterQuestDone.rson has an empty text table and still
        // writes "BlockPar.EC":  \r\n  [\r\n  \r\n  ] -- a bracket pair with one line holding only
        // the padding a (never-written) last element's trailer would have produced, i.e. exactly
        // WriteTrailer's output for a phantom sole element at this array's element indent. Only
        // observed empty at top-level indent (2); there is no second "always present" array in the
        // format to check whether the same rendering holds at other depths.
        WriteArrayHeader(sb, 2, "BlockPar.EC");
        if (hasText)
        {
            for (int i = 0; i < doc.Text.Count; i++)
                WriteTextEntry(sb, padding, 4, doc.Text[i], last: i == doc.Text.Count - 1);
        }
        else
        {
            WriteTrailer(sb, 4, last: true);
        }
        WriteArrayClose(sb, 2, last: !hasUnknown);

        if (hasUnknown)
        {
            // Same Dictionary-insertion-order reliance as ScriptObject.Payload and ScriptRect.Fields
            // below.
            int i = 0;
            foreach (var field in doc.UnknownHeaderFields)
            {
                if (field.Key == "BlockPar.EC.Total.Strings")
                    continue;
                WriteJsonProperty(sb, padding, 2, field.Key, field.Value, last: ++i == unknownCount);
            }
        }

        sb.Append('}');
        return sb.ToString();
    }

    /// <summary>
    /// Rejects any object whose <see cref="ScriptObject.Category"/> is not one of the 15 in
    /// <see cref="CategoryOrder"/>, before a single byte is written.
    ///
    /// <para>Written out, such an object would still get its own group under "Visual.Objects" while
    /// the ".Count" header block — which iterates CategoryOrder — had no line for it, so the counts
    /// and the content would disagree and nothing would say so. A default-constructed
    /// <see cref="ScriptObject"/> has <c>Category = ""</c>, which makes an editor building a
    /// document by hand the likeliest way to reach this, so it fails loudly rather than emitting a
    /// file RScript would read wrong.</para>
    /// </summary>
    private static void EnsureCategoriesAreKnown(ScriptSourceDocument doc)
    {
        foreach (var obj in doc.Objects)
        {
            if (!KnownCategories.Contains(obj.Category))
            {
                throw new ArgumentException(
                    $"Object #{obj.Id} ({obj.Type}) has category \"{obj.Category}\", which is not one of the {CategoryOrder.Length} "
                        + $"the format defines: {string.Join(", ", CategoryOrder)}.",
                    nameof(doc)
                );
            }
        }
    }

    /// <summary>"Visual.Objects" is a single-element array wrapping one object whose own properties
    /// are the category arrays, sorted ordinally by category name — unlike the value-padding
    /// convention (see the class remarks), this ordering held on all 15 real-world .rson files
    /// checked (both fixtures plus 14 sampled from outside this repo), so it is treated as a stable
    /// rule rather than one more fixture-specific quirk. That single wrapping object is why it is
    /// never simply "the object graph".</summary>
    private static void WriteVisualObjects(
        StringBuilder sb,
        RsonNumberPadding padding,
        ScriptSourceDocument doc,
        List<ScriptObject> objects
    )
    {
        WriteArrayHeader(sb, 2, "Visual.Objects");
        WriteIndent(sb, 4);
        sb.Append("{\r\n");

        // Preserved scalars take part in the same ordinal key order as the categories: the
        // reference writes "ConstellationCount" before "DialogAnswers", which is where that order
        // puts it.
        var groups = objects.GroupBy(o => o.Category).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var keys = groups
            .Keys.Concat(doc.UnknownObjectGroupFields.Keys)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();
        for (int g = 0; g < keys.Count; g++)
        {
            bool last = g == keys.Count - 1;
            if (!groups.TryGetValue(keys[g], out var items))
            {
                WriteJsonProperty(sb, padding, 6, keys[g], doc.UnknownObjectGroupFields[keys[g]], last);
                continue;
            }

            WriteArrayHeader(sb, 6, keys[g]);
            for (int i = 0; i < items.Count; i++)
                WriteObject(sb, padding, 8, items[i], last: i == items.Count - 1);
            WriteArrayClose(sb, 6, last);
        }

        WriteIndent(sb, 4);
        sb.Append('}');
        WriteTrailer(sb, 4, last: true);
        WriteArrayClose(sb, 2, last: false);
    }

    private static void WriteObject(StringBuilder sb, RsonNumberPadding padding, int indent, ScriptObject obj, bool last)
    {
        WriteIndent(sb, indent);
        sb.Append("{\r\n");
        int f = indent + 2;
        WriteString(sb, padding, f, "Type", obj.Type, last: false);
        WriteString(sb, padding, f, "Name", obj.Name, last: false);
        WriteNumber(sb, padding, f, "Pos.x", obj.PosX, last: false);
        WriteNumber(sb, padding, f, "Pos.y", obj.PosY, last: false);
        WriteNumber(sb, padding, f, "Parent", obj.Parent, last: false);
        WriteNumber(sb, padding, f, "#", obj.Id, last: obj.Payload.Count == 0);

        // Byte-identity relies on Dictionary<string, JsonElement> enumerating in insertion order.
        // That is real, observed .NET behaviour as long as nothing is ever removed (true here — only
        // RsonReader populates Payload, and it never removes), but it is not a documented contract of
        // Dictionary<TKey,TValue>. If a future change ever removes entries from Payload, this ordering
        // guarantee would need re-checking.
        int i = 0;
        foreach (var field in obj.Payload)
            WriteJsonProperty(sb, padding, f, field.Key, field.Value, last: ++i == obj.Payload.Count);

        WriteIndent(sb, indent);
        sb.Append('}');
        WriteTrailer(sb, indent, last);
    }

    private static void WriteLink(StringBuilder sb, RsonNumberPadding padding, int indent, ScriptLink link, bool last)
    {
        WriteIndent(sb, indent);
        sb.Append("{\r\n");
        int f = indent + 2;
        WriteString(sb, padding, f, "Type", link.Type, last: false);
        WriteNumber(sb, padding, f, "Begin", link.Begin, last: false);
        WriteNumber(sb, padding, f, "End", link.End, last: false);
        WriteNumber(sb, padding, f, "Nom", link.Nom, last: false);
        WriteBool(sb, padding, f, "Arrow", link.Arrow, last: link.Payload.Count == 0);

        // Same Dictionary-insertion-order reliance as ScriptObject.Payload above.
        int li = 0;
        foreach (var field in link.Payload)
            WriteJsonProperty(sb, padding, f, field.Key, field.Value, last: ++li == link.Payload.Count);

        WriteIndent(sb, indent);
        sb.Append('}');
        WriteTrailer(sb, indent, last);
    }

    /// <summary>The text table's "#" is a decimal string, unlike every other "#" in the format, which
    /// is a bare number (see <see cref="RsonReader"/>'s remarks on why AsInt must handle both).</summary>
    private static void WriteTextEntry(StringBuilder sb, RsonNumberPadding padding, int indent, ScriptTextEntry entry, bool last)
    {
        WriteIndent(sb, indent);
        sb.Append("{\r\n");
        int f = indent + 2;
        WriteString(sb, padding, f, "#", entry.Id.ToString(CultureInfo.InvariantCulture), last: false);
        WriteString(sb, padding, f, "String", entry.Text, last: true);
        WriteIndent(sb, indent);
        sb.Append('}');
        WriteTrailer(sb, indent, last);
    }

    private static void WriteRect(StringBuilder sb, RsonNumberPadding padding, int indent, ScriptRect rect, bool last)
    {
        WriteIndent(sb, indent);
        sb.Append("{\r\n");
        int f = indent + 2;
        // Same Dictionary-insertion-order reliance as ScriptObject.Payload above.
        int i = 0;
        foreach (var field in rect.Fields)
            WriteJsonProperty(sb, padding, f, field.Key, field.Value, last: ++i == rect.Fields.Count);
        WriteIndent(sb, indent);
        sb.Append('}');
        WriteTrailer(sb, indent, last);
    }

    /// <summary>Generic fallback for <see cref="ScriptObject.Payload"/>, <see cref="ScriptRect.Fields"/>
    /// and <see cref="ScriptSourceDocument.UnknownHeaderFields"/> (same Dictionary-insertion-order
    /// reliance as those call sites): fields this build does not model as typed properties, kept
    /// verbatim by replaying whatever JSON kind they were read as. Numbers use the source's own raw
    /// text rather than re-formatting through GetInt32/GetDouble, so a value this build cannot
    /// interpret still round-trips exactly regardless of its magnitude or shape.</summary>
    private static void WriteJsonProperty(
        StringBuilder sb,
        RsonNumberPadding padding,
        int indent,
        string key,
        JsonElement value,
        bool last
    )
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                WriteString(sb, padding, indent, key, value.GetString() ?? "", last);
                break;
            case JsonValueKind.True:
                WriteBool(sb, padding, indent, key, true, last);
                break;
            case JsonValueKind.False:
                WriteBool(sb, padding, indent, key, false, last);
                break;
            case JsonValueKind.Number:
                WriteIndent(sb, indent);
                AppendKey(sb, key);
                sb.Append(' ', ValuePad(padding, indent, isNumber: true));
                sb.Append(value.GetRawText());
                WriteTrailer(sb, indent, last);
                break;
            case JsonValueKind.Null:
                // Never observed in the corpus; treated like a string/bool (unpadded under
                // IndentEqual, 2 spaces under FlatTwo) for consistency with every other scalar kind
                // rather than left as a third, arbitrary special case.
                WriteIndent(sb, indent);
                AppendKey(sb, key);
                sb.Append(' ', ValuePad(padding, indent, isNumber: false));
                sb.Append("null");
                WriteTrailer(sb, indent, last);
                break;
            case JsonValueKind.Array:
                WriteArrayHeader(sb, indent, key);
                WriteJsonArrayElements(sb, padding, indent + 2, value);
                WriteArrayClose(sb, indent, last);
                break;
            case JsonValueKind.Object:
                WriteIndent(sb, indent);
                AppendKey(sb, key);
                sb.Append(' ', indent);
                sb.Append("\r\n");
                WriteIndent(sb, indent);
                sb.Append("{\r\n");
                WriteJsonObjectProperties(sb, padding, indent + 2, value);
                WriteIndent(sb, indent);
                sb.Append('}');
                WriteTrailer(sb, indent, last);
                break;
            default:
                throw new NotSupportedException($"Cannot write \"{key}\": unexpected JSON value kind {value.ValueKind}.");
        }
    }

    private static void WriteJsonObjectProperties(StringBuilder sb, RsonNumberPadding padding, int indent, JsonElement obj)
    {
        var properties = obj.EnumerateObject().ToList();
        for (int i = 0; i < properties.Count; i++)
            WriteJsonProperty(sb, padding, indent, properties[i].Name, properties[i].Value, last: i == properties.Count - 1);
    }

    /// <summary>A "Code" array (a script object's line-by-line source) is the only place bare,
    /// non-object array elements appear in the corpus, and how it is indented is convention-dependent
    /// like everything else in <see cref="RsonNumberPadding"/>: under IndentEqual every element is
    /// flush against column 0 (observed on every Code array in Mod_EvoAmmoBox.rson, e.g. the
    /// single-line array at line 240 and the 9-line array at lines 268-276); under FlatTwo every
    /// element sits 2 spaces deeper than the usual element indent (observed on the one Code array in
    /// Mod_ExpPhysGun_AfterQuestDone.rson, lines 93-110: bracket at indent 10, elements at lead 14).
    /// Either way, the padding on the very last element's line is the same `elementIndent - 2` a
    /// normally-indented element would get — only the leading whitespace differs, not the trailer —
    /// which is why <see cref="WriteTrailer"/> below is still called with the unmodified
    /// <paramref name="elementIndent"/> regardless of what was just written on the line.</summary>
    private static void WriteJsonArrayElements(StringBuilder sb, RsonNumberPadding padding, int elementIndent, JsonElement array)
    {
        var elements = array.EnumerateArray().ToList();
        for (int i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            bool last = i == elements.Count - 1;
            if (element.ValueKind == JsonValueKind.Object)
            {
                WriteIndent(sb, elementIndent);
                sb.Append("{\r\n");
                WriteJsonObjectProperties(sb, padding, elementIndent + 2, element);
                WriteIndent(sb, elementIndent);
                sb.Append('}');
                WriteTrailer(sb, elementIndent, last);
            }
            else
            {
                WriteIndent(sb, padding == RsonNumberPadding.FlatTwo ? elementIndent + 2 : 0);
                AppendBareScalar(sb, element);
                WriteTrailer(sb, elementIndent, last);
            }
        }
    }

    private static void AppendBareScalar(StringBuilder sb, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                sb.Append('"');
                AppendEscaped(sb, element.GetString() ?? "");
                sb.Append('"');
                break;
            case JsonValueKind.True:
                sb.Append("true");
                break;
            case JsonValueKind.False:
                sb.Append("false");
                break;
            case JsonValueKind.Null:
                sb.Append("null");
                break;
            case JsonValueKind.Number:
                sb.Append(element.GetRawText());
                break;
            default:
                throw new NotSupportedException($"Cannot write array element of unexpected JSON value kind {element.ValueKind}.");
        }
    }

    // --- Line-level primitives -------------------------------------------------------------------
    //
    // Every value line follows the same shape: indent, "key":, then either the value immediately or
    // padded by <see cref="ValuePad"/> spaces (see <see cref="RsonNumberPadding"/> for which), or, for
    // an array-valued key, nothing but `indent` spaces of padding before the newline that starts its
    // "[" -- that particular padding is the same regardless of convention, unlike a scalar value's own.
    // The line then ends in a trailer: a bare comma if more properties/elements follow in the same
    // object/array, otherwise `indent - 2` trailing spaces and no comma. The trailer rule and the
    // array-key padding were measured across all same-line values and all structural (brace/bracket)
    // lines in both fixtures with zero exceptions; only a scalar value's own padding differs between
    // them, per <see cref="ValuePad"/>.

    /// <summary>The one place <see cref="RsonNumberPadding"/> actually changes what gets written: 2
    /// spaces for every scalar kind under FlatTwo, or (under IndentEqual) `indent` spaces for a number
    /// and none at all for a string/bool/null.</summary>
    private static int ValuePad(RsonNumberPadding padding, int indent, bool isNumber) =>
        padding switch
        {
            RsonNumberPadding.FlatTwo => 2,
            RsonNumberPadding.IndentEqual => isNumber ? indent : 0,
            _ => throw new NotSupportedException($"Unknown padding convention {padding}."),
        };

    private static void WriteString(StringBuilder sb, RsonNumberPadding padding, int indent, string key, string value, bool last)
    {
        WriteIndent(sb, indent);
        AppendKey(sb, key);
        sb.Append(' ', ValuePad(padding, indent, isNumber: false));
        sb.Append('"');
        AppendEscaped(sb, value);
        sb.Append('"');
        WriteTrailer(sb, indent, last);
    }

    private static void WriteNumber(StringBuilder sb, RsonNumberPadding padding, int indent, string key, int value, bool last)
    {
        WriteIndent(sb, indent);
        AppendKey(sb, key);
        sb.Append(' ', ValuePad(padding, indent, isNumber: true));
        sb.Append(value.ToString(CultureInfo.InvariantCulture));
        WriteTrailer(sb, indent, last);
    }

    private static void WriteBool(StringBuilder sb, RsonNumberPadding padding, int indent, string key, bool value, bool last)
    {
        WriteIndent(sb, indent);
        AppendKey(sb, key);
        sb.Append(' ', ValuePad(padding, indent, isNumber: false));
        sb.Append(value ? "true" : "false");
        WriteTrailer(sb, indent, last);
    }

    private static void WriteArrayHeader(StringBuilder sb, int indent, string key)
    {
        WriteIndent(sb, indent);
        AppendKey(sb, key);
        sb.Append(' ', indent);
        sb.Append("\r\n");
        WriteIndent(sb, indent);
        sb.Append("[\r\n");
    }

    private static void WriteArrayClose(StringBuilder sb, int indent, bool last)
    {
        WriteIndent(sb, indent);
        sb.Append(']');
        WriteTrailer(sb, indent, last);
    }

    private static void AppendKey(StringBuilder sb, string key) => sb.Append('"').Append(key).Append("\":");

    private static void WriteIndent(StringBuilder sb, int indent) => sb.Append(' ', indent);

    /// <summary>indent is never less than 2 at any call site (2 is the top-level header indent), so
    /// `indent - 2` never goes negative; a bug that broke that invariant should throw here rather than
    /// silently emit a negative-length pad.</summary>
    private static void WriteTrailer(StringBuilder sb, int indent, bool last)
    {
        if (last)
            sb.Append(' ', indent - 2);
        else
            sb.Append(',');
        sb.Append("\r\n");
    }

    /// <summary>Mirrors standard JSON string escaping, except non-ASCII characters are written raw
    /// rather than as \uXXXX escapes, matching every Cyrillic string in the corpus.</summary>
    private static void AppendEscaped(StringBuilder sb, string value)
    {
        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                case '\b':
                    sb.Append("\\b");
                    break;
                case '\f':
                    sb.Append("\\f");
                    break;
                default:
                    if (c < 0x20)
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }
    }
}
