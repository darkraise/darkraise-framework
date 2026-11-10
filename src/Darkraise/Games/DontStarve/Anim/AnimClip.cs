namespace Darkraise.Games.DontStarve.Anim;

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Games.DontStarve.Anim.Render;

public enum AnimClipKind
{
    Elements,
    Frames,
    Variants,
}

/// <summary>Copied anim content: only the list of <see cref="Kind"/> holds items, and <see cref="Names"/> names their hashes.</summary>
public sealed record AnimClipPayload(
    AnimClipKind Kind,
    IReadOnlyList<AnimElement> Elements,
    IReadOnlyList<AnimFrame> Frames,
    IReadOnlyList<Animation> Variants,
    IReadOnlyDictionary<uint, string> Names
);

/// <summary>
/// The clipboard text of copied elements, frames or variants, and pasting it into an anim. Floats travel as the
/// signed 32-bit patterns of their bits, so a round trip keeps -0 and NaN payloads.
/// </summary>
public static class AnimClip
{
    public const string Tag = "darkraise-dst-anim/1";

    private const int ElementLength = 10;

    // --- serialise ---

    public static string Serialise(AnimClipPayload p)
    {
        ArgumentNullException.ThrowIfNull(p);
        string kind = KindName(p.Kind);
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("tag", Tag);
            w.WriteString("kind", kind);
            w.WriteStartObject("names");
            foreach (var (hash, name) in p.Names.OrderBy(n => n.Key))
                w.WriteString(hash.ToString(CultureInfo.InvariantCulture), name);
            w.WriteEndObject();
            w.WriteStartArray(kind);
            switch (p.Kind)
            {
                case AnimClipKind.Elements:
                    foreach (var element in p.Elements)
                        WriteElement(w, element);
                    break;
                case AnimClipKind.Frames:
                    foreach (var frame in p.Frames)
                        WriteFrame(w, frame);
                    break;
                default:
                    foreach (var variant in p.Variants)
                        WriteVariant(w, variant);
                    break;
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string KindName(AnimClipKind kind) =>
        kind switch
        {
            AnimClipKind.Elements => "elements",
            AnimClipKind.Frames => "frames",
            AnimClipKind.Variants => "variants",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown clip kind."),
        };

    private static void WriteElement(Utf8JsonWriter w, AnimElement e)
    {
        w.WriteStartArray();
        w.WriteNumberValue(e.SymbolHash);
        w.WriteNumberValue(e.SymbolFrame);
        w.WriteNumberValue(e.LayerHash);
        WriteBits(w, e.A);
        WriteBits(w, e.B);
        WriteBits(w, e.C);
        WriteBits(w, e.D);
        WriteBits(w, e.Tx);
        WriteBits(w, e.Ty);
        WriteBits(w, e.Z);
        w.WriteEndArray();
    }

    private static void WriteFrame(Utf8JsonWriter w, AnimFrame frame)
    {
        w.WriteStartObject();
        w.WriteStartArray("bounds");
        WriteBits(w, frame.X);
        WriteBits(w, frame.Y);
        WriteBits(w, frame.Width);
        WriteBits(w, frame.Height);
        w.WriteEndArray();
        w.WriteStartArray("events");
        foreach (uint hash in frame.Events)
            w.WriteNumberValue(hash);
        w.WriteEndArray();
        w.WriteStartArray("elements");
        foreach (var element in frame.Elements)
            WriteElement(w, element);
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteVariant(Utf8JsonWriter w, Animation v)
    {
        w.WriteStartObject();
        w.WriteString("name", v.Name);
        w.WriteNumber("facing", (byte)v.Facing);
        w.WriteNumber("bank", v.BankHash);
        w.WritePropertyName("rate");
        WriteBits(w, v.FrameRate);
        w.WriteStartArray("frames");
        foreach (var frame in v.Frames)
            WriteFrame(w, frame);
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteBits(Utf8JsonWriter w, float value) => w.WriteNumberValue(BitConverter.SingleToInt32Bits(value));

    // --- parse ---

    /// <summary>The payload the text holds, or null for any text this app did not write in this version.</summary>
    public static AnimClipPayload? Parse(string text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 16 });
            return ReadPayload(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
        // JsonDocument.Parse throws ArgumentException, not JsonException, for text that is not valid UTF-16 (a lone surrogate).
        catch (ArgumentException)
        {
            return null;
        }
        // Valid JSON can still hold an escaped lone surrogate, which GetString refuses with InvalidOperationException.
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static AnimClipPayload? ReadPayload(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null;
        if (!root.TryGetProperty("tag", out var tag) || tag.ValueKind != JsonValueKind.String || tag.GetString() != Tag)
            return null;
        if (!root.TryGetProperty("kind", out var kindJson) || kindJson.ValueKind != JsonValueKind.String)
            return null;
        string kindName = kindJson.GetString()!;
        AnimClipKind? kind = kindName switch
        {
            "elements" => AnimClipKind.Elements,
            "frames" => AnimClipKind.Frames,
            "variants" => AnimClipKind.Variants,
            _ => null,
        };
        if (kind is null)
            return null;
        if (!root.TryGetProperty("names", out var namesJson) || namesJson.ValueKind != JsonValueKind.Object)
            return null;
        var names = new Dictionary<uint, string>();
        foreach (var entry in namesJson.EnumerateObject())
        {
            if (
                !uint.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out uint hash)
                || entry.Value.ValueKind != JsonValueKind.String
                || !names.TryAdd(hash, entry.Value.GetString()!)
            )
                return null;
        }
        if (!root.TryGetProperty(kindName, out var items) || items.ValueKind != JsonValueKind.Array)
            return null;

        var elements = new List<AnimElement>();
        var frames = new List<AnimFrame>();
        var variants = new List<Animation>();
        foreach (var item in items.EnumerateArray())
        {
            switch (kind)
            {
                case AnimClipKind.Elements:
                    if (!TryReadElement(item, out var element))
                        return null;
                    elements.Add(element);
                    break;
                case AnimClipKind.Frames:
                    if (ReadFrame(item) is not { } frame)
                        return null;
                    frames.Add(frame);
                    break;
                default:
                    if (ReadVariant(item) is not { } variant)
                        return null;
                    variants.Add(variant);
                    break;
            }
        }
        return new AnimClipPayload(kind.Value, elements, frames, variants, names);
    }

    private static bool TryReadElement(JsonElement json, out AnimElement element)
    {
        element = default;
        if (json.ValueKind != JsonValueKind.Array || json.GetArrayLength() != ElementLength)
            return false;
        if (!TryUInt(json[0], out uint symbol) || !TryUInt(json[1], out uint symbolFrame) || !TryUInt(json[2], out uint layer))
            return false;
        Span<float> m = stackalloc float[ElementLength - 3];
        for (int i = 0; i < m.Length; i++)
            if (!TryBits(json[3 + i], out m[i]))
                return false;
        element = new AnimElement(symbol, symbolFrame, layer, m[0], m[1], m[2], m[3], m[4], m[5], m[6]);
        return true;
    }

    private static AnimFrame? ReadFrame(JsonElement json)
    {
        if (
            json.ValueKind != JsonValueKind.Object
            || !json.TryGetProperty("bounds", out var bounds)
            || bounds.ValueKind != JsonValueKind.Array
            || bounds.GetArrayLength() != 4
            || !json.TryGetProperty("events", out var events)
            || events.ValueKind != JsonValueKind.Array
            || !json.TryGetProperty("elements", out var elements)
            || elements.ValueKind != JsonValueKind.Array
        )
            return null;
        if (
            !TryBits(bounds[0], out float x)
            || !TryBits(bounds[1], out float y)
            || !TryBits(bounds[2], out float width)
            || !TryBits(bounds[3], out float height)
        )
            return null;
        var frame = new AnimFrame
        {
            X = x,
            Y = y,
            Width = width,
            Height = height,
        };
        foreach (var e in events.EnumerateArray())
        {
            if (!TryUInt(e, out uint hash))
                return null;
            frame.Events.Add(hash);
        }
        foreach (var e in elements.EnumerateArray())
        {
            if (!TryReadElement(e, out var element))
                return null;
            frame.Elements.Add(element);
        }
        return frame;
    }

    private static Animation? ReadVariant(JsonElement json)
    {
        if (
            json.ValueKind != JsonValueKind.Object
            || !json.TryGetProperty("name", out var name)
            || name.ValueKind != JsonValueKind.String
            || !json.TryGetProperty("facing", out var facing)
            || facing.ValueKind != JsonValueKind.Number
            || !facing.TryGetByte(out byte facingBits)
            || !json.TryGetProperty("bank", out var bank)
            || !TryUInt(bank, out uint bankHash)
            || !json.TryGetProperty("rate", out var rate)
            || !TryBits(rate, out float frameRate)
            || !json.TryGetProperty("frames", out var frames)
            || frames.ValueKind != JsonValueKind.Array
        )
            return null;
        var variant = new Animation
        {
            Name = name.GetString()!,
            Facing = (AnimFacing)facingBits,
            BankHash = bankHash,
            FrameRate = frameRate,
        };
        foreach (var f in frames.EnumerateArray())
        {
            if (ReadFrame(f) is not { } frame)
                return null;
            variant.Frames.Add(frame);
        }
        return variant;
    }

    private static bool TryUInt(JsonElement json, out uint value)
    {
        value = 0;
        return json.ValueKind == JsonValueKind.Number && json.TryGetUInt32(out value);
    }

    private static bool TryBits(JsonElement json, out float value)
    {
        value = 0;
        if (json.ValueKind != JsonValueKind.Number || !json.TryGetInt32(out int bits))
            return false;
        value = BitConverter.Int32BitsToSingle(bits);
        return true;
    }

    // --- paste ---

    /// <summary>
    /// Pastes elements into <paramref name="target"/>'s frame <paramref name="frame"/> at <paramref name="insertAt"/>,
    /// frames into <paramref name="target"/> at <paramref name="insertAt"/>, or variants as new variants of
    /// <paramref name="f"/>; the payload's names for hashes the pasted content uses join the name table (spec R9).
    /// Returns null when applied, else the refusal text, and a refused paste leaves <paramref name="f"/> as it was.
    /// </summary>
    public static string? Paste(
        AnimFile f,
        AnimClipPayload p,
        Animation? target,
        int frame,
        int insertAt,
        IAnimSymbolSource? symbols,
        out IReadOnlyList<Animation> createdVariants
    )
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(p);
        createdVariants = [];
        switch (p.Kind)
        {
            case AnimClipKind.Elements:
            {
                ArgumentNullException.ThrowIfNull(target);
                if (frame < 0 || frame >= target.Frames.Count)
                    throw new ArgumentOutOfRangeException(nameof(frame), frame, "No frame has this index.");
                var into = target.Frames[frame];
                if (insertAt < 0 || insertAt > into.Elements.Count)
                    throw new ArgumentOutOfRangeException(
                        nameof(insertAt),
                        insertAt,
                        "The frame has no element position with this index."
                    );
                if (p.Elements.Count > 0)
                {
                    into.Elements.InsertRange(insertAt, p.Elements);
                    AnimFrameBounds.ApplyKleiZ(into);
                    AnimFrameBounds.Refresh(into, symbols, keepStoredWhenUnresolved: true);
                }
                break;
            }
            case AnimClipKind.Frames:
            {
                ArgumentNullException.ThrowIfNull(target);
                if (insertAt < 0 || insertAt > target.Frames.Count)
                    throw new ArgumentOutOfRangeException(
                        nameof(insertAt),
                        insertAt,
                        "The animation has no frame position with this index."
                    );
                var copies = p.Frames.Select(AnimEditing.CloneFrame).ToList();
                foreach (var copy in copies)
                {
                    AnimFrameBounds.ApplyKleiZ(copy);
                    // Without a source the copied bounds stay; Refresh would zero an empty frame's.
                    if (symbols is not null)
                        AnimFrameBounds.Refresh(copy, symbols, keepStoredWhenUnresolved: false);
                }
                target.Frames.InsertRange(insertAt, copies);
                break;
            }
            case AnimClipKind.Variants:
            {
                if (p.Variants.Any(v => v.Facing == AnimFacing.None))
                    throw new ArgumentException("A pasted variant needs at least one facing.", nameof(p));
                if (PasteVariants(f, p, out var created) is { } refusal)
                    return refusal;
                createdVariants = created;
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(p), p.Kind, "Unknown clip kind.");
        }
        JoinNames(f, p);
        return null;
    }

    /// <summary>All or nothing: the first refusal removes the variants and the name-table entries this call added.</summary>
    private static string? PasteVariants(AnimFile f, AnimClipPayload p, out List<Animation> created)
    {
        created = [];
        var known = f.Names.Entries.Select(e => e.Key).ToHashSet();
        // A snapshot, since a payload may hold f.Animations itself and NewVariant appends to it.
        foreach (var v in p.Variants.ToArray())
        {
            Animation made = null!;
            string? refusal = BankName(f, p, v.BankHash) is { } bank
                ? AnimEditing.NewVariant(f, v.Name, bank, v.Facing, v.FrameRate, v, out made)
                : "Enter a bank name.";
            if (refusal is null)
            {
                created.Add(made);
                continue;
            }
            foreach (var c in created)
                f.Animations.Remove(c);
            // Edits only append to the table, so dropping the new hashes restores it exactly.
            foreach (uint hash in f.Names.Entries.Select(e => e.Key).Where(h => !known.Contains(h)).ToList())
                f.Names.Remove(hash);
            created.Clear();
            return refusal;
        }
        return null;
    }

    // A name whose hash is not the bank's would move the copy into another bank, so only a matching name counts.
    private static string? BankName(AnimFile f, AnimClipPayload p, uint bankHash)
    {
        if (p.Names.TryGetValue(bankHash, out string? named) && KleiHash.Of(named.Trim()) == bankHash)
            return named;
        return f.Names.TryGetName(bankHash, out string stored) && KleiHash.Of(stored.Trim()) == bankHash ? stored : null;
    }

    private static void JoinNames(AnimFile f, AnimClipPayload p)
    {
        var used = new SortedSet<uint>();
        void AddElements(IEnumerable<AnimElement> elements)
        {
            foreach (var e in elements)
            {
                used.Add(e.SymbolHash);
                used.Add(e.LayerHash);
            }
        }
        void AddFrames(IEnumerable<AnimFrame> frames)
        {
            foreach (var frame in frames)
            {
                used.UnionWith(frame.Events);
                AddElements(frame.Elements);
            }
        }
        switch (p.Kind)
        {
            case AnimClipKind.Elements:
                AddElements(p.Elements);
                break;
            case AnimClipKind.Frames:
                AddFrames(p.Frames);
                break;
            default:
                foreach (var v in p.Variants)
                {
                    used.Add(v.BankHash);
                    AddFrames(v.Frames);
                }
                break;
        }
        foreach (uint hash in used)
            if (p.Names.TryGetValue(hash, out string? name) && !f.Names.TryGetName(hash, out _) && KleiHash.Of(name) == hash)
                f.Names.Add(name);
    }
}
