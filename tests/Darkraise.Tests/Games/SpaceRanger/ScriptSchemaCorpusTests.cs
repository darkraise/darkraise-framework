namespace Darkraise.Tests.Games.SpaceRanger;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Schema;
using Xunit;

/// <summary>
/// The schema claims to name every integer the shipped scripts store. This sweep is what makes that
/// claim falsifiable: every Choice and Flags value in the corpus must land in a table, every
/// dependency must resolve, and the presence rules must agree with what the compiler writes.
/// <para/>
/// A value with no name is REPORTED, never absorbed by widening a table — it is either a mapping
/// error or a bit the modding reference marks Unverified, and both need the owner.
/// </summary>
public class ScriptSchemaCorpusTests
{
    private sealed record Payload(
        string File,
        string Type,
        IReadOnlyDictionary<string, JsonElement> Values,
        ScriptSourceDocument Document
    );

    /// <summary>0x22334455, the u32 every real RScript source opens with. Community mirrors carry
    /// files wearing the .svr extension that are something else entirely; sniffing first keeps a
    /// foreign file from counting as a reader failure.</summary>
    private const uint ScriptSourceMagic = 0x22334455u;

    private static IReadOnlyList<string> Roots()
    {
        var roots = new List<string>();

        if (Environment.GetEnvironmentVariable("DARKRAISE_SCRIPT_CORPUS") is { Length: > 0 } extra)
        {
            roots.AddRange(extra.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "..", "darkraise-modder", "tests", "fixtures", "srhd");
            if (Directory.Exists(candidate))
            {
                roots.Add(candidate);
                break;
            }
        }

        return roots.Where(Directory.Exists).ToList();
    }

    private static bool HasScriptSourceMagic(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> head = stackalloc byte[4];
        return stream.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4
            && BinaryPrimitives.ReadUInt32LittleEndian(head) == ScriptSourceMagic;
    }

    private static IReadOnlyList<(string File, ScriptSourceDocument Document)> Documents()
    {
        var documents = new List<(string File, ScriptSourceDocument Document)>();
        foreach (string root in Roots())
        {
            foreach (string path in Directory.EnumerateFiles(root, "*.rson", SearchOption.AllDirectories))
            {
                documents.Add((path, RsonReader.ReadFile(path)));
            }

            foreach (string path in Directory.EnumerateFiles(root, "*.svr", SearchOption.AllDirectories))
            {
                if (HasScriptSourceMagic(path))
                {
                    documents.Add((path, SvrReader.ReadFile(path)));
                }
            }
        }

        return documents;
    }

    private static IReadOnlyList<Payload> Payloads()
    {
        var payloads = new List<Payload>();
        foreach ((string file, var document) in Documents())
        {
            foreach (var o in document.Objects)
            {
                payloads.Add(new Payload(file, o.Type, o.Payload, document));
            }

            foreach (var link in document.Links)
            {
                payloads.Add(new Payload(file, link.Type, link.Payload, document));
            }
        }

        return payloads;
    }

    private static IReadOnlyList<ScriptField> FieldsFor(string type) =>
        (ScriptSchema.ForType(type) ?? ScriptSchema.ForLinkType(type))?.Fields ?? [];

    private static IReadOnlyList<ScriptChoice> TableFor(ScriptField field, IReadOnlyDictionary<string, JsonElement> payload)
    {
        if (field.OptionsBy is { } by && field.ChoicesBy is { } tables)
        {
            return tables.TryGetValue(ScriptPayload.Int(payload, by), out var table) ? table : [];
        }

        return field.Choices ?? [];
    }

    [Fact]
    public void TheCorpusIsReachableOrTheSweepIsHonestAboutBeingEmpty()
    {
        var documents = Documents();
        if (documents.Count == 0)
        {
            return; // xunit 2.9.3 has no dynamic Assert.Skip; degrade to a pass on a partial checkout.
        }

        Assert.All(documents, d => Assert.NotEmpty(d.Document.Objects));
    }

    [Fact]
    public void EveryChoiceValueInTheCorpusHasAName()
    {
        var unnamed = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var payload in Payloads())
        {
            foreach (var field in FieldsFor(payload.Type))
            {
                if (field.Kind != ScriptFieldKind.Choice || !payload.Values.ContainsKey(field.Key))
                {
                    continue;
                }

                if (!ScriptSchema.IsPresent(field, payload.Values))
                {
                    continue;
                }

                int value = ScriptPayload.Int(payload.Values, field.Key);
                if (!TableFor(field, payload.Values).Any(c => c.Value == value))
                {
                    unnamed.Add($"{payload.Type}.{field.Key} = {value} [{Path.GetFileName(payload.File)}]");
                }
            }
        }

        Assert.Empty(unnamed);
    }

    [Fact]
    public void EverySetBitInTheCorpusHasAName()
    {
        var unnamed = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var payload in Payloads())
        {
            foreach (var field in FieldsFor(payload.Type))
            {
                if (field.Kind != ScriptFieldKind.Flags || !payload.Values.ContainsKey(field.Key))
                {
                    continue;
                }

                if (!ScriptSchema.IsPresent(field, payload.Values))
                {
                    continue;
                }

                uint mask = unchecked((uint)ScriptPayload.Int(payload.Values, field.Key));
                var named = field.Bits!.Select(b => b.Value).ToHashSet();

                // Bit 0 is the Use flag and is deliberately unnamed.
                for (int bit = 1; bit < 32; bit++)
                {
                    if ((mask & (1u << bit)) != 0 && !named.Contains(bit))
                    {
                        unnamed.Add($"{payload.Type}.{field.Key} bit {bit} (mask {mask}) [{Path.GetFileName(payload.File)}]");
                    }
                }
            }
        }

        Assert.Empty(unnamed);
    }

    [Fact]
    public void EveryOptionsBySiblingValueSelectsATable()
    {
        var unresolved = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var payload in Payloads())
        {
            foreach (var field in FieldsFor(payload.Type))
            {
                if (field.OptionsBy is not { } by || field.ChoicesBy is not { } tables)
                {
                    continue;
                }

                if (!ScriptSchema.IsPresent(field, payload.Values))
                {
                    continue;
                }

                int selector = ScriptPayload.Int(payload.Values, by);
                if (!tables.ContainsKey(selector))
                {
                    unresolved.Add($"{payload.Type}.{field.Key} by {by} = {selector} [{Path.GetFileName(payload.File)}]");
                }
            }
        }

        Assert.Empty(unresolved);
    }

    [Fact]
    public void EveryRefTypeBySiblingValuePointsAtThatKindOfObject()
    {
        var wrong = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var payload in Payloads())
        {
            foreach (var field in FieldsFor(payload.Type))
            {
                if (field.RefTypeBy is not { } byValue || field.PresentWhen is not { } selectorKey)
                {
                    continue;
                }

                if (!ScriptSchema.IsPresent(field, payload.Values) || !payload.Values.ContainsKey(field.Key))
                {
                    continue;
                }

                int selector = ScriptPayload.Int(payload.Values, selectorKey);
                if (!byValue.TryGetValue(selector, out string? expected))
                {
                    continue; // no entry means any object is legal
                }

                int id = ScriptPayload.Int(payload.Values, field.Key, -1);
                if (id < 0)
                {
                    continue; // -1 is "none"
                }

                var target = payload.Document.FindById(id);
                if (target is not null && target.Type != expected)
                {
                    wrong.Add(
                        $"{payload.Type}.{field.Key} with {selectorKey} = {selector} points at {target.Type}, "
                            + $"not {expected} [{Path.GetFileName(payload.File)}]"
                    );
                }
            }
        }

        Assert.Empty(wrong);
    }

    /// <summary>
    /// TPlace presence is a transcription of ScriptCompiler.WritePlaces, so it is checked against a
    /// second transcription of the same branches rather than against the corpus: the two disagreeing
    /// means one of them read the compiler wrong.
    /// </summary>
    [Fact]
    public void PlacePresenceMatchesTheCompilerBranches()
    {
        // Obj1 is two schema fields — the reference under types 1-5 and the X coordinate under 6 —
        // so presence is asked of the key: whichever field owns it at that type.
        var fields = ScriptSchema.ForType("TPlace")!.Fields;
        bool Present(string key, IReadOnlyDictionary<string, JsonElement> payload) =>
            fields.Where(f => f.Key == key).Count(f => ScriptSchema.IsPresent(f, payload)) switch
            {
                0 => false,
                1 => true,
                _ => throw new Xunit.Sdk.XunitException($"{key} is present as two fields at once"),
            };

        for (int type = 0; type <= 6; type++)
        {
            // WritePlaces, in order: type 6 writes Obj1, Obj2 and Radius and stops; otherwise type != 0
            // writes Obj1, type 0 writes Angle, types 0/3/5 write Dist, type != 2 writes Radius, and
            // types 3/5 write a second Angle. Type 6's early return needs no term of its own here —
            // it is neither 0, 3 nor 5, and it is not 2.
            bool obj1 = type != 0;
            bool obj2 = type == 6;
            bool angle = type is 0 or 3 or 5;
            bool dist = type is 0 or 3 or 5;
            bool radius = type != 2;

            var payload = new Dictionary<string, JsonElement>();
            ScriptPayload.SetInt(payload, "Place.Type", type);

            Assert.Equal(obj1, Present("Obj1", payload));
            Assert.Equal(obj2, Present("Obj2", payload));
            Assert.Equal(angle, Present("Angle", payload));
            Assert.Equal(dist, Present("Dist", payload));
            Assert.Equal(radius, Present("Radius", payload));
        }
    }

    /// <summary>
    /// TItem presence has no compiler branch to check against — WriteItems writes all seven fields for
    /// every class — so it is checked against the pages of the 2004 Form_Item, which is where the rule
    /// comes from: Equipment(Type,Size,Level,Owner), Weapon(Type,Size,Level,Radius,Owner),
    /// Goods(Type,Size), Artifact(Type,Owner), Useless(Useless), Unknown(nothing).
    /// </summary>
    [Fact]
    public void ItemPresenceMatchesTheOriginalFormPages()
    {
        var byKey = ScriptSchema.ForType("TItem")!.Fields.ToDictionary(f => f.Key);
        var pages = new Dictionary<int, string[]>
        {
            [0] = ["Item.Type", "Size", "Level", "Owner"],
            [1] = ["Item.Type", "Size", "Level", "Radius", "Owner"],
            [2] = ["Item.Type", "Size"],
            [3] = ["Item.Type", "Owner"],
            [4] = ["Useless"],
            [5] = [],
        };

        foreach ((int itemClass, string[] expected) in pages)
        {
            var payload = new Dictionary<string, JsonElement>();
            ScriptPayload.SetInt(payload, "Class", itemClass);

            var present = byKey
                .Values.Where(f => f.Key != "Class" && ScriptSchema.IsPresent(f, payload))
                .Select(f => f.Key)
                .OrderBy(k => k, StringComparer.Ordinal);

            Assert.Equal(expected.OrderBy(k => k, StringComparer.Ordinal), present);
        }
    }
}
