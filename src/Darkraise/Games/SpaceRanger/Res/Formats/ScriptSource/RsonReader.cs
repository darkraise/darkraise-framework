namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

/// <summary>
/// Reads the JSON form of an authored RScript project. Header keys are flat and dotted
/// ("ViewPos.x"), objects arrive grouped by category under a single-element "Visual.Objects" array,
/// and "#" is a number on objects but a string in the text table — so every integer read goes
/// through <see cref="AsInt"/> rather than assuming a JSON kind.
/// </summary>
public static class RsonReader
{
    private static readonly HashSet<string> KnownHeaderKeys =
    [
        "FileID",
        "FileVersion",
        "ViewPos.x",
        "ViewPos.y",
        "ScriptName",
        "ScriptFileOut",
        "ScriptTextOut",
        "Visual.Objects",
        "Visual.Links",
        "Rect.Text",
        "BlockPar.EC",
    ];

    private static readonly HashSet<string> ObjectBaseKeys = ["Type", "Name", "Pos.x", "Pos.y", "Parent", "#"];

    public static ScriptSourceDocument ReadFile(string path) => Read(File.ReadAllText(path));

    public static ScriptSourceDocument Read(string json)
    {
        using var jsonDoc = JsonDocument.Parse(json);
        var root = jsonDoc.RootElement;
        var doc = new ScriptSourceDocument
        {
            FileId = AsInt(root, "FileID"),
            FileVersion = AsInt(root, "FileVersion"),
            ViewPosX = AsInt(root, "ViewPos.x"),
            ViewPosY = AsInt(root, "ViewPos.y"),
            ScriptName = AsString(root, "ScriptName"),
            ScriptFileOut = AsString(root, "ScriptFileOut"),
            ScriptTextOut = AsString(root, "ScriptTextOut"),
        };

        foreach (var property in root.EnumerateObject())
        {
            // Counts are recomputed on write from the collections and each object's Category, so
            // they are not preserved here; anything else unrecognised is, because dropping it would
            // fail fidelity.
            if (!KnownHeaderKeys.Contains(property.Name) && !property.Name.EndsWith(".Count", StringComparison.Ordinal))
                doc.UnknownHeaderFields[property.Name] = property.Value.Clone();
        }

        if (root.TryGetProperty("Visual.Objects", out var groups))
        {
            foreach (var group in groups.EnumerateArray())
            foreach (var category in group.EnumerateObject())
            foreach (var item in category.Value.EnumerateArray())
                doc.Objects.Add(ReadObject(item, category.Name));
        }

        if (root.TryGetProperty("Visual.Links", out var links))
        {
            foreach (var link in links.EnumerateArray())
            {
                doc.Links.Add(
                    new ScriptLink
                    {
                        Type = AsString(link, "Type"),
                        Begin = AsInt(link, "Begin"),
                        End = AsInt(link, "End"),
                        Nom = AsInt(link, "Nom"),
                        Arrow = link.TryGetProperty("Arrow", out var arrow) && arrow.ValueKind == JsonValueKind.True,
                    }
                );
            }
        }

        if (root.TryGetProperty("Rect.Text", out var rects))
        {
            foreach (var rect in rects.EnumerateArray())
            {
                var parsed = new ScriptRect();
                foreach (var field in rect.EnumerateObject())
                    parsed.Fields[field.Name] = field.Value.Clone();
                doc.Rects.Add(parsed);
            }
        }

        if (root.TryGetProperty("BlockPar.EC", out var text))
        {
            foreach (var entry in text.EnumerateArray())
                doc.Text.Add(new ScriptTextEntry { Id = AsInt(entry, "#"), Text = AsString(entry, "String") });
        }

        return doc;
    }

    private static ScriptObject ReadObject(JsonElement item, string category)
    {
        var parsed = new ScriptObject
        {
            Id = AsInt(item, "#"),
            Type = AsString(item, "Type"),
            Name = AsString(item, "Name"),
            Category = category,
            PosX = AsInt(item, "Pos.x"),
            PosY = AsInt(item, "Pos.y"),
            Parent = AsInt(item, "Parent", -1),
        };
        foreach (var field in item.EnumerateObject())
        {
            if (!ObjectBaseKeys.Contains(field.Name))
                parsed.Payload[field.Name] = field.Value.Clone();
        }
        return parsed;
    }

    /// <summary>"#" is a number on objects and a string in the text table, so neither JSON kind can
    /// be assumed anywhere. <paramref name="defaultValue"/> matters for fields with a non-zero
    /// sentinel for "absent", such as <see cref="ScriptObject.Parent"/>'s -1.</summary>
    private static int AsInt(JsonElement parent, string name, int defaultValue = 0)
    {
        if (!parent.TryGetProperty(name, out var value))
            return defaultValue;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetInt32(),
            JsonValueKind.String => int.TryParse(value.GetString(), out int parsed) ? parsed : 0,
            _ => 0,
        };
    }

    private static string AsString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
