namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Edit;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Schema;

public enum ScriptReferenceSite
{
    Parent,
    LinkBegin,
    LinkEnd,
    PayloadField,
    AttackTarget,
}

/// <summary>
/// One place the document names an object by its <c>#</c>. <see cref="Key"/> is the payload key for a
/// field reference, the <c>Target.N</c> property name for an attack target, and empty otherwise.
/// </summary>
public sealed record ScriptReference(ScriptReferenceSite Site, ScriptObject? Object, ScriptLink? Link, string Key, int TargetId);

/// <summary>
/// Every id-keyed reference in a document, and the renumbering that keeps them valid.
/// <para/>
/// The payload sites are taken from <see cref="ScriptSchema"/> rather than a list of their own: a
/// second hardcoded list would drift from the schema the panels render, and the first symptom of that
/// drift is a reference quietly pointing at the wrong object after a delete.
/// </summary>
public static class ScriptReferences
{
    public static IReadOnlyList<ScriptReference> All(ScriptSourceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var references = new List<ScriptReference>();

        foreach (var node in document.Objects)
        {
            if (node.Parent >= 0)
            {
                references.Add(new ScriptReference(ScriptReferenceSite.Parent, node, null, "", node.Parent));
            }

            if (ScriptSchema.ForType(node.Type) is not { } schema)
            {
                continue;
            }

            foreach (var field in schema.Fields)
            {
                // Presence matters: a place's Obj1 is a reference under types 1-5 and the X coordinate
                // under type 6, and "150" read as an id would name a node the place never pointed at.
                if (field.Kind == ScriptFieldKind.ObjectRef && ScriptSchema.IsPresent(field, node.Payload))
                {
                    int target = ScriptPayload.Int(node.Payload, field.Key, -1);
                    if (target >= 0)
                    {
                        references.Add(new ScriptReference(ScriptReferenceSite.PayloadField, node, null, field.Key, target));
                    }
                }
                else if (field.Kind == ScriptFieldKind.AttackTargets)
                {
                    foreach (var (property, value) in AttackTargets(node, field.Key))
                    {
                        references.Add(new ScriptReference(ScriptReferenceSite.AttackTarget, node, null, property, value));
                    }
                }
            }
        }

        foreach (var link in document.Links)
        {
            references.Add(new ScriptReference(ScriptReferenceSite.LinkBegin, null, link, "", link.Begin));
            references.Add(new ScriptReference(ScriptReferenceSite.LinkEnd, null, link, "", link.End));
        }

        return references;
    }

    public static IReadOnlyList<ScriptReference> Dangling(ScriptSourceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var known = document.Objects.Select(o => o.Id).ToHashSet();
        return All(document).Where(r => !known.Contains(r.TargetId)).ToList();
    }

    public static IReadOnlyList<ScriptReference> To(ScriptSourceDocument document, int targetId) =>
        All(document).Where(r => r.TargetId == targetId).ToList();

    /// <summary>
    /// Translate every reference through <paramref name="map"/>. A target the map does not mention is
    /// left exactly as it was — this is a translation, not a sweep, so a caller remapping three ids
    /// does not silently disturb the rest.
    /// </summary>
    public static void Rewrite(ScriptSourceDocument document, IReadOnlyDictionary<int, int> map)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(map);

        foreach (var node in document.Objects)
        {
            if (node.Parent >= 0 && map.TryGetValue(node.Parent, out int parent))
            {
                node.Parent = parent;
            }

            if (ScriptSchema.ForType(node.Type) is not { } schema)
            {
                continue;
            }

            foreach (var field in schema.Fields)
            {
                // Presence matters: a place's Obj1 is a reference under types 1-5 and the X coordinate
                // under type 6, and "150" read as an id would name a node the place never pointed at.
                if (field.Kind == ScriptFieldKind.ObjectRef && ScriptSchema.IsPresent(field, node.Payload))
                {
                    int target = ScriptPayload.Int(node.Payload, field.Key, -1);
                    if (target >= 0 && map.TryGetValue(target, out int moved))
                    {
                        ScriptPayload.SetInt(node.Payload, field.Key, moved);
                    }
                }
                else if (field.Kind == ScriptFieldKind.AttackTargets)
                {
                    RewriteAttackTargets(node, field.Key, map);
                }
            }
        }

        foreach (var link in document.Links)
        {
            if (map.TryGetValue(link.Begin, out int begin))
            {
                link.Begin = begin;
            }

            if (map.TryGetValue(link.End, out int end))
            {
                link.End = end;
            }
        }
    }

    /// <summary>
    /// Compact ids back to a contiguous <c>0..N-1</c> and move every reference with them, returning
    /// the map that was applied. Ordered by the current id so relative order survives, which keeps
    /// the position-sorted emission order the compiler derives from it unchanged.
    /// </summary>
    public static IReadOnlyDictionary<int, int> Renumber(ScriptSourceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var ordered = document.Objects.OrderBy(o => o.Id).ToList();
        var map = new Dictionary<int, int>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            map[ordered[i].Id] = i;
        }

        // References are rewritten while the objects still carry their old ids; assigning first
        // would make the map look up values that had already moved.
        Rewrite(document, map);
        foreach (var node in ordered)
        {
            node.Id = map[node.Id];
        }

        return map;
    }

    private static IEnumerable<(string Property, int Value)> AttackTargets(ScriptObject node, string key)
    {
        if (!node.Payload.TryGetValue(key, out var items) || items.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var entry in items.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var property in entry.EnumerateObject())
            {
                // Only the "Target.N" properties name a target; an entry is a bag that may carry
                // other fields, and TryGetInt32 throws rather than declining on a non-number. The
                // index restarts per ENTRY -- all 205 corpus entries carry a "Target.0", 26 also a
                // "Target.1" and 6 a "Target.2" -- so dropping one leaves a gap the reader ignores.
                if (!property.Name.StartsWith("Target.", StringComparison.Ordinal))
                {
                    continue;
                }

                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out int id))
                {
                    yield return (property.Name, id);
                }
            }
        }
    }

    private static void RewriteAttackTargets(ScriptObject node, string key, IReadOnlyDictionary<int, int> map)
    {
        if (!node.Payload.TryGetValue(key, out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (var entry in items.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    entry.WriteTo(writer);
                    continue;
                }

                writer.WriteStartObject();
                foreach (var property in entry.EnumerateObject())
                {
                    bool isTarget =
                        property.Name.StartsWith("Target.", StringComparison.Ordinal)
                        && property.Value.ValueKind == JsonValueKind.Number
                        && property.Value.TryGetInt32(out _);

                    if (!isTarget)
                    {
                        property.WriteTo(writer);
                        continue;
                    }

                    int id = property.Value.GetInt32();
                    if (!map.TryGetValue(id, out int moved))
                    {
                        moved = id;
                    }

                    // A target mapped below zero was deleted; dropping the property is how the entry
                    // stops naming it. Attack.Count is left alone -- 26 corpus states already declare
                    // a count their list does not back, and repairing it here would hide that.
                    if (moved >= 0)
                    {
                        writer.WriteNumber(property.Name, moved);
                    }
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        using var parsed = JsonDocument.Parse(buffer.ToArray());
        node.Payload[key] = parsed.RootElement.Clone();
    }
}
