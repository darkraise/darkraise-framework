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
/// hand-rolled, column-aligned writer. A standard JSON writer cannot reproduce this: after a key's
/// colon, string and boolean values follow immediately, but numeric values (and the newline that
/// starts an array's value) are padded with a number of spaces equal to the line's own indent.
/// Whatever is the last property of an object, or the last element of an array, ends its line with
/// that same padding minus 2 instead of a trailing comma. Both rules were derived by measuring every
/// key-value line and every closing brace/bracket in <c>Mod_EvoAmmoBox.rson</c> (929 same-line values
/// and 348 structural lines, zero exceptions). A depth-dependent pad is not the only convention seen
/// in the wild, though: 13 of 14 real-world .rson files sampled from outside this repo instead pad
/// every scalar value (strings and booleans included) by a flat 2 spaces regardless of nesting depth
/// — e.g. <c>Cat_Guns.rson</c> writes `"Type":  "TDialog"` and `"Pos.x":  150` alike at every depth.
/// <c>Mod_EvoAmmoBox.rson</c>'s depth-dependent form was the minority in that sample, so a writer
/// aiming for byte-identical saves across arbitrary source files would need to detect and match each
/// file's own convention; this one only targets <c>Mod_EvoAmmoBox.rson</c>'s.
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

    public static void WriteFile(ScriptSourceDocument doc, string path) =>
        File.WriteAllText(path, Write(doc), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    public static string Write(ScriptSourceDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);

        var sb = new StringBuilder();
        sb.Append("{\r\n");

        WriteNumber(sb, 2, "FileID", doc.FileId, last: false);
        WriteNumber(sb, 2, "FileVersion", doc.FileVersion, last: false);
        WriteNumber(sb, 2, "ViewPos.x", doc.ViewPosX, last: false);
        WriteNumber(sb, 2, "ViewPos.y", doc.ViewPosY, last: false);
        WriteString(sb, 2, "ScriptName", doc.ScriptName, last: false);
        WriteString(sb, 2, "ScriptFileOut", doc.ScriptFileOut, last: false);
        WriteString(sb, 2, "ScriptTextOut", doc.ScriptTextOut, last: false);
        WriteNumber(sb, 2, "GraphPoint.Count", doc.Objects.Count, last: false);
        WriteNumber(sb, 2, "GraphLink.Count", doc.Links.Count, last: false);
        WriteNumber(sb, 2, "GraphRectText.Count", doc.Rects.Count, last: false);

        var countByCategory = new Dictionary<string, int>();
        foreach (var obj in doc.Objects)
            countByCategory[obj.Category] = countByCategory.GetValueOrDefault(obj.Category) + 1;
        foreach (var category in CategoryOrder)
            WriteNumber(sb, 2, category + ".Count", countByCategory.GetValueOrDefault(category), last: false);

        // Every array-valued section below (Visual.Objects/Visual.Links/Rect.Text/BlockPar.EC) is
        // omitted entirely when its collection is empty, exactly like the zero-count object categories
        // that never appear under Visual.Objects. RsonReader reads every one of these with
        // TryGetProperty, tolerating absence, which is the evidence this omission is a real feature of
        // the format and not just an artifact of this one fixture. Only "Rect.Text" (Rects.Count == 0)
        // is actually exercised by Mod_EvoAmmoBox.rson; Visual.Objects/Visual.Links/BlockPar.EC are
        // never empty there, so their omission path is inferred by symmetry, not directly observed.
        if (doc.Objects.Count > 0)
            WriteVisualObjects(sb, doc.Objects);

        if (doc.Links.Count > 0)
        {
            WriteArrayHeader(sb, 2, "Visual.Links");
            for (int i = 0; i < doc.Links.Count; i++)
                WriteLink(sb, 4, doc.Links[i], last: i == doc.Links.Count - 1);
            WriteArrayClose(sb, 2, last: false);
        }

        if (doc.Rects.Count > 0)
        {
            WriteArrayHeader(sb, 2, "Rect.Text");
            for (int i = 0; i < doc.Rects.Count; i++)
                WriteRect(sb, 4, doc.Rects[i], last: i == doc.Rects.Count - 1);
            WriteArrayClose(sb, 2, last: false);
        }

        bool hasText = doc.Text.Count > 0;

        // RsonReader's KnownHeaderKeys lists "BlockPar.EC" but not "BlockPar.EC.Total.Strings", and
        // the latter fails the ".Count" suffix check too (it ends in ".Strings"), so the reader files
        // it under UnknownHeaderFields rather than dropping it like every other count field. It is
        // still exactly that: doc.Text.Count, written explicitly above in its correct position. Left
        // in the generic pass below, it would be written a second time at the tail of the document.
        int unknownCount = doc.UnknownHeaderFields.Count(f => f.Key != "BlockPar.EC.Total.Strings");
        bool hasUnknown = unknownCount > 0;

        WriteNumber(sb, 2, "BlockPar.EC.Total.Strings", doc.Text.Count, last: !hasText && !hasUnknown);

        if (hasText)
        {
            WriteArrayHeader(sb, 2, "BlockPar.EC");
            for (int i = 0; i < doc.Text.Count; i++)
                WriteTextEntry(sb, 4, doc.Text[i], last: i == doc.Text.Count - 1);
            WriteArrayClose(sb, 2, last: !hasUnknown);
        }

        if (hasUnknown)
        {
            int i = 0;
            foreach (var field in doc.UnknownHeaderFields)
            {
                if (field.Key == "BlockPar.EC.Total.Strings")
                    continue;
                WriteJsonProperty(sb, 2, field.Key, field.Value, last: ++i == unknownCount);
            }
        }

        sb.Append('}');
        return sb.ToString();
    }

    /// <summary>"Visual.Objects" is a single-element array wrapping one object whose own properties
    /// are the category arrays, sorted ordinally by category name — unlike the value-padding
    /// convention (see the class remarks), this ordering held on all 15 real-world .rson files
    /// checked (the fixture plus 14 sampled from outside this repo), so it is treated as a stable
    /// rule rather than one more fixture-specific quirk. That single wrapping object is why it is
    /// never simply "the object graph".</summary>
    private static void WriteVisualObjects(StringBuilder sb, List<ScriptObject> objects)
    {
        WriteArrayHeader(sb, 2, "Visual.Objects");
        WriteIndent(sb, 4);
        sb.Append("{\r\n");

        var groups = objects.GroupBy(o => o.Category).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        for (int g = 0; g < groups.Count; g++)
        {
            var items = groups[g].ToList();
            WriteArrayHeader(sb, 6, groups[g].Key);
            for (int i = 0; i < items.Count; i++)
                WriteObject(sb, 8, items[i], last: i == items.Count - 1);
            WriteArrayClose(sb, 6, last: g == groups.Count - 1);
        }

        WriteIndent(sb, 4);
        sb.Append('}');
        WriteTrailer(sb, 4, last: true);
        WriteArrayClose(sb, 2, last: false);
    }

    private static void WriteObject(StringBuilder sb, int indent, ScriptObject obj, bool last)
    {
        WriteIndent(sb, indent);
        sb.Append("{\r\n");
        int f = indent + 2;
        WriteString(sb, f, "Type", obj.Type, last: false);
        WriteString(sb, f, "Name", obj.Name, last: false);
        WriteNumber(sb, f, "Pos.x", obj.PosX, last: false);
        WriteNumber(sb, f, "Pos.y", obj.PosY, last: false);
        WriteNumber(sb, f, "Parent", obj.Parent, last: false);
        WriteNumber(sb, f, "#", obj.Id, last: obj.Payload.Count == 0);

        int i = 0;
        foreach (var field in obj.Payload)
            WriteJsonProperty(sb, f, field.Key, field.Value, last: ++i == obj.Payload.Count);

        WriteIndent(sb, indent);
        sb.Append('}');
        WriteTrailer(sb, indent, last);
    }

    private static void WriteLink(StringBuilder sb, int indent, ScriptLink link, bool last)
    {
        WriteIndent(sb, indent);
        sb.Append("{\r\n");
        int f = indent + 2;
        WriteString(sb, f, "Type", link.Type, last: false);
        WriteNumber(sb, f, "Begin", link.Begin, last: false);
        WriteNumber(sb, f, "End", link.End, last: false);
        WriteNumber(sb, f, "Nom", link.Nom, last: false);
        WriteBool(sb, f, "Arrow", link.Arrow, last: true);
        WriteIndent(sb, indent);
        sb.Append('}');
        WriteTrailer(sb, indent, last);
    }

    /// <summary>The text table's "#" is a decimal string, unlike every other "#" in the format, which
    /// is a bare number (see <see cref="RsonReader"/>'s remarks on why AsInt must handle both).</summary>
    private static void WriteTextEntry(StringBuilder sb, int indent, ScriptTextEntry entry, bool last)
    {
        WriteIndent(sb, indent);
        sb.Append("{\r\n");
        int f = indent + 2;
        WriteString(sb, f, "#", entry.Id.ToString(CultureInfo.InvariantCulture), last: false);
        WriteString(sb, f, "String", entry.Text, last: true);
        WriteIndent(sb, indent);
        sb.Append('}');
        WriteTrailer(sb, indent, last);
    }

    private static void WriteRect(StringBuilder sb, int indent, ScriptRect rect, bool last)
    {
        WriteIndent(sb, indent);
        sb.Append("{\r\n");
        int f = indent + 2;
        int i = 0;
        foreach (var field in rect.Fields)
            WriteJsonProperty(sb, f, field.Key, field.Value, last: ++i == rect.Fields.Count);
        WriteIndent(sb, indent);
        sb.Append('}');
        WriteTrailer(sb, indent, last);
    }

    /// <summary>Generic fallback for <see cref="ScriptObject.Payload"/>, <see cref="ScriptRect.Fields"/>
    /// and <see cref="ScriptSourceDocument.UnknownHeaderFields"/>: fields this build does not model as
    /// typed properties, kept verbatim by replaying whatever JSON kind they were read as. Numbers use
    /// the source's own raw text rather than re-formatting through GetInt32/GetDouble, so a value this
    /// build cannot interpret still round-trips exactly regardless of its magnitude or shape.</summary>
    private static void WriteJsonProperty(StringBuilder sb, int indent, string key, JsonElement value, bool last)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                WriteString(sb, indent, key, value.GetString() ?? "", last);
                break;
            case JsonValueKind.True:
                WriteBool(sb, indent, key, true, last);
                break;
            case JsonValueKind.False:
                WriteBool(sb, indent, key, false, last);
                break;
            case JsonValueKind.Number:
                WriteIndent(sb, indent);
                AppendKey(sb, key);
                sb.Append(' ', indent);
                sb.Append(value.GetRawText());
                WriteTrailer(sb, indent, last);
                break;
            case JsonValueKind.Null:
                WriteIndent(sb, indent);
                AppendKey(sb, key);
                sb.Append("null");
                WriteTrailer(sb, indent, last);
                break;
            case JsonValueKind.Array:
                WriteArrayHeader(sb, indent, key);
                WriteJsonArrayElements(sb, indent + 2, value);
                WriteArrayClose(sb, indent, last);
                break;
            case JsonValueKind.Object:
                WriteIndent(sb, indent);
                AppendKey(sb, key);
                sb.Append(' ', indent);
                sb.Append("\r\n");
                WriteIndent(sb, indent);
                sb.Append("{\r\n");
                WriteJsonObjectProperties(sb, indent + 2, value);
                WriteIndent(sb, indent);
                sb.Append('}');
                WriteTrailer(sb, indent, last);
                break;
            default:
                throw new NotSupportedException($"Cannot write \"{key}\": unexpected JSON value kind {value.ValueKind}.");
        }
    }

    private static void WriteJsonObjectProperties(StringBuilder sb, int indent, JsonElement obj)
    {
        var properties = obj.EnumerateObject().ToList();
        for (int i = 0; i < properties.Count; i++)
            WriteJsonProperty(sb, indent, properties[i].Name, properties[i].Value, last: i == properties.Count - 1);
    }

    /// <summary>Every "Code" array in the fixture (a script object's line-by-line source) writes its
    /// string elements flush against column 0 instead of the usual element indent, while the padding
    /// on the last element's line still behaves as though it had been indented normally — a quirk of
    /// RScript's own writer, reproduced here rather than corrected. Observed on every Code array in
    /// Mod_EvoAmmoBox.rson (e.g. the single-line array at line 240 and the 9-line array at lines
    /// 268-276); applied to any non-object array element since bare values never appear elsewhere in
    /// the corpus to confirm or rule out the same treatment for numbers or booleans.</summary>
    private static void WriteJsonArrayElements(StringBuilder sb, int elementIndent, JsonElement array)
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
                WriteJsonObjectProperties(sb, elementIndent + 2, element);
                WriteIndent(sb, elementIndent);
                sb.Append('}');
                WriteTrailer(sb, elementIndent, last);
            }
            else
            {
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
    // Every value line follows the same shape: indent, "key":, then either the value immediately
    // (strings, booleans) or the value padded by exactly `indent` spaces (numbers; and, for an
    // array-valued key, nothing but the padding itself before the newline that starts its "["). The
    // line then ends in a trailer: a bare comma if more properties/elements follow in the same
    // object/array, otherwise `indent - 2` trailing spaces and no comma. This exact split — immediate
    // vs. indent-padded, comma vs. indent-2 trailer — was measured across all 929 same-line values and
    // all 348 structural (brace/bracket) lines in Mod_EvoAmmoBox.rson with zero exceptions.

    private static void WriteString(StringBuilder sb, int indent, string key, string value, bool last)
    {
        WriteIndent(sb, indent);
        AppendKey(sb, key);
        sb.Append('"');
        AppendEscaped(sb, value);
        sb.Append('"');
        WriteTrailer(sb, indent, last);
    }

    private static void WriteNumber(StringBuilder sb, int indent, string key, int value, bool last)
    {
        WriteIndent(sb, indent);
        AppendKey(sb, key);
        sb.Append(' ', indent);
        sb.Append(value.ToString(CultureInfo.InvariantCulture));
        WriteTrailer(sb, indent, last);
    }

    private static void WriteBool(StringBuilder sb, int indent, string key, bool value, bool last)
    {
        WriteIndent(sb, indent);
        AppendKey(sb, key);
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
