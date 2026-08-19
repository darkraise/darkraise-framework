using System;
using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

/// <summary>A code string located inside <see cref="ScrScript.Tail"/>. <paramref name="Start"/> and
/// <paramref name="Length"/> are byte offsets relative to the tail, and <paramref name="Length"/>
/// includes the 2-byte 0x0000 terminator.</summary>
public sealed record ScrCodeSpan(string Kind, string Name, int Start, int Length);

/// <summary>
/// Walks the .scr tail positionally to locate every editable code string — InitCode, TurnCode,
/// DialogBeginCode, and one per state, dialog, dialog message and dialog answer — without building a
/// model for the structures that precede and separate them (local vars, stars, places, items, groups,
/// group links). The field order and the version-6-only fields on Star, StarLink, Ship and Group come
/// from the reference implementation's CompiledScript.load and are the authority for this walk.
///
/// Every structure this walk passes over but doesn't interpret is still copied byte-for-byte by
/// <see cref="ScrWriter"/> (it only ever splices the recorded code spans), so under-modelling a field
/// here is safe. Mis-sizing one is not: it desynchronises every span found after it. That is why every
/// read routes through <see cref="SpanReader"/> or <see cref="ScrCursor"/>, whose bounds checks this
/// walk converts to <see cref="ResFormatException"/> the moment they fire.
/// </summary>
public static class ScrTailScanner
{
    private const string FormatName = ScrCursor.FormatName;

    public static IReadOnlyList<ScrCodeSpan> Scan(ReadOnlySpan<byte> tail, uint version)
    {
        var spans = new List<ScrCodeSpan>();
        var reader = new SpanReader(tail);

        try
        {
            // Version 8 carries the same tail shape as 7; only 6 has the extra legacy fields below.
            bool legacy = version < 7;

            int localVarCount = ReadCount(ref reader, "localVarCount");
            for (int i = 0; i < localVarCount; i++)
            {
                ScrCursor.ReadWideString(tail, ref reader); // name
                SkipVar(tail, ref reader);
            }

            reader.ReadInt32LE(); // constellations — scalar, not a count

            int starCount = ReadCount(ref reader, "starCount");
            for (int i = 0; i < starCount; i++)
            {
                ScrCursor.ReadWideString(tail, ref reader); // name
                SkipStar(tail, ref reader, legacy);
            }

            int placeCount = ReadCount(ref reader, "placeCount");
            for (int i = 0; i < placeCount; i++)
            {
                ScrCursor.ReadWideString(tail, ref reader); // name
                SkipPlace(tail, ref reader);
            }

            int itemCount = ReadCount(ref reader, "itemCount");
            for (int i = 0; i < itemCount; i++)
            {
                ScrCursor.ReadWideString(tail, ref reader); // name
                SkipItem(tail, ref reader);
            }

            int groupCount = ReadCount(ref reader, "groupCount");
            for (int i = 0; i < groupCount; i++)
            {
                ScrCursor.ReadWideString(tail, ref reader); // name
                SkipGroup(tail, ref reader, legacy);
            }

            int groupLinkCount = ReadCount(ref reader, "groupLinkCount");
            for (int i = 0; i < groupLinkCount; i++)
            {
                SkipGroupLink(ref reader); // no per-element name in the stream
            }

            spans.Add(ReadCodeSpan(tail, ref reader, "InitCode", ""));
            spans.Add(ReadCodeSpan(tail, ref reader, "TurnCode", ""));
            spans.Add(ReadCodeSpan(tail, ref reader, "DialogBeginCode", ""));

            int stateCount = ReadCount(ref reader, "stateCount");
            for (int i = 0; i < stateCount; i++)
            {
                string name = ScrCursor.ReadWideString(tail, ref reader);
                SkipStateHeader(tail, ref reader);
                spans.Add(ReadCodeSpan(tail, ref reader, "StateCode", name));
            }

            int dialogCount = ReadCount(ref reader, "dialogCount");
            for (int i = 0; i < dialogCount; i++)
            {
                string name = ScrCursor.ReadWideString(tail, ref reader);
                spans.Add(ReadCodeSpan(tail, ref reader, "DialogCode", name)); // Dialog has no fields but its code
            }

            int msgCount = ReadCount(ref reader, "msgCount");
            for (int i = 0; i < msgCount; i++)
            {
                ScrCursor.ReadWideString(tail, ref reader); // command — no per-element name in the stream
                spans.Add(ReadCodeSpan(tail, ref reader, "DialogMsgCode", i.ToString()));
            }

            int answerCount = ReadCount(ref reader, "answerCount");
            for (int i = 0; i < answerCount; i++)
            {
                ScrCursor.ReadWideString(tail, ref reader); // command — no per-element name in the stream
                ScrCursor.ReadWideString(tail, ref reader); // answer — never .Trim()'d; we only skip it
                spans.Add(ReadCodeSpan(tail, ref reader, "DialogAnswerCode", i.ToString()));
            }
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ResFormatException(FormatName, reader.Position,
                "Tail scan ran past the end of the buffer; the file is truncated or corrupt.", ex);
        }

        return spans;
    }

    /// <summary>Reads a count field and rejects it outright if negative or clearly larger than the
    /// tail could hold. A generic minimum of 1 byte per element is used everywhere here (rather than
    /// a precise per-structure figure) so this can never falsely reject a valid file.</summary>
    private static int ReadCount(ref SpanReader reader, string what)
    {
        int count = reader.ReadInt32LE();
        ScrCursor.EnsureCountFits(count, 1, reader.Remaining, reader.Position, what);
        return count;
    }

    private static ScrCodeSpan ReadCodeSpan(ReadOnlySpan<byte> tail, ref SpanReader reader, string kind, string name)
    {
        int start = reader.Position;
        ScrCursor.ReadWideString(tail, ref reader);
        return new ScrCodeSpan(kind, name, start, reader.Position - start);
    }

    /// <summary>Depth ceiling for nested array variables. No real file nests at all — every array
    /// element in the corpus is a scalar — but the recursion below is driven by untrusted bytes, and
    /// seven bytes of corrupt input buy one more frame. A cap turns that into a
    /// <see cref="ResFormatException"/> instead of an uncatchable stack overflow.</summary>
    private const int MaxVarDepth = 32;

    // Var.load: type byte, then a typed payload. Mirrors ScrReader.ReadVar's shape but only advances
    // the cursor — local vars are never modelled, so an array element's content never needs
    // validating here, unlike ScrReader's global vars which must be reproducible from ScrVar alone.
    //
    // An array's elements are themselves full variable records — widestr name, type byte, typed
    // payload — so the element walk recurses. Most files carry only (empty name, type 0) placeholders,
    // which is why sizing an element as name + tag alone survived contact with the corpus for so long;
    // files that store real values in an array (Mod_ArtiDesignDepartment.scr's DD_weapon_exist holds
    // nine Integer elements, 7 bytes each) then under-read 4 bytes per element and desynchronise.
    private static void SkipVar(ReadOnlySpan<byte> tail, ref SpanReader reader, int depth = 0)
    {
        if (depth > MaxVarDepth)
        {
            throw new ResFormatException(FormatName, reader.Position,
                $"Array variables nested more than {MaxVarDepth} deep; the file is corrupt.");
        }

        var type = (ScrVarType)reader.ReadByte();
        switch (type)
        {
            case ScrVarType.Unknown:
                break; // A bare tag with no payload: the placeholder every padded array element uses.
            case ScrVarType.Integer:
            case ScrVarType.Dword:
                reader.Skip(4);
                break;
            case ScrVarType.Float:
                ScrCursor.ReadFloat64(ref reader);
                break;
            case ScrVarType.String:
                ScrCursor.ReadWideString(tail, ref reader);
                break;
            case ScrVarType.Array:
                int count = ReadCount(ref reader, "array variable element count");
                for (int i = 0; i < count; i++)
                {
                    ScrCursor.ReadWideString(tail, ref reader); // element name
                    SkipVar(tail, ref reader, depth + 1);
                }
                break;
            default:
                // Falling through with no payload would be a guess at this tag's size, and a wrong
                // guess desynchronises everything after it — silently, since the walk carries on and
                // only fails much later somewhere unrelated. Refuse the file instead.
                throw new ResFormatException(FormatName, reader.Position - 1,
                    $"Unknown script variable type tag {(byte)type}; refusing to guess its payload size.");
        }
    }

    // Star.load: constellation; is_subspace (v6 only); no_kling; no_come_kling; starlinks; planets; ships.
    private static void SkipStar(ReadOnlySpan<byte> tail, ref SpanReader reader, bool legacy)
    {
        reader.Skip(4); // constellation
        if (legacy)
            reader.Skip(1); // is_subspace
        reader.Skip(1); // no_kling
        reader.Skip(1); // no_come_kling

        int starLinkCount = ReadCount(ref reader, "starLinkCount");
        for (int i = 0; i < starLinkCount; i++)
            SkipStarLink(ref reader, legacy);

        int planetCount = ReadCount(ref reader, "planetCount");
        for (int i = 0; i < planetCount; i++)
        {
            ScrCursor.ReadWideString(tail, ref reader); // name
            SkipPlanet(tail, ref reader);
        }

        int shipCount = ReadCount(ref reader, "shipCount");
        for (int i = 0; i < shipCount; i++)
            SkipShip(tail, ref reader, legacy);
    }

    // StarLink.load: end_star; angle (v6 only); distance min/max; relation min/max + deviation (v6 only); is_hole.
    private static void SkipStarLink(ref SpanReader reader, bool legacy)
    {
        reader.Skip(4); // end_star
        if (legacy)
            reader.Skip(4); // angle
        reader.Skip(8); // distance min/max
        if (legacy)
        {
            reader.Skip(8); // relation min/max
            reader.Skip(4); // deviation
        }
        reader.Skip(1); // is_hole
    }

    // Planet.load: race; owner; economy; government; range min/max; dialog.
    private static void SkipPlanet(ReadOnlySpan<byte> tail, ref SpanReader reader)
    {
        reader.Skip(4); // race
        reader.Skip(4); // owner
        reader.Skip(4); // economy
        reader.Skip(4); // government
        reader.Skip(8); // range min/max
        ScrCursor.ReadWideString(tail, ref reader); // dialog
    }

    // Ship.load: count; owner; type; is_player; speed min/max; weapon; cargohook; emptyspace;
    // rating min/max (v6 only); status (trader/warrior/pirate min/max); score min/max (v6 only);
    // strength min/max (single); ruins.
    private static void SkipShip(ReadOnlySpan<byte> tail, ref SpanReader reader, bool legacy)
    {
        reader.Skip(4); // count
        reader.Skip(4); // owner
        reader.Skip(4); // type
        reader.Skip(1); // is_player
        reader.Skip(8); // speed min/max
        reader.Skip(4); // weapon
        reader.Skip(4); // cargohook
        reader.Skip(4); // emptyspace
        if (legacy)
            reader.Skip(8); // rating min/max
        reader.Skip(24); // status: trader/warrior/pirate min/max (3 * 2 * int)
        if (legacy)
            reader.Skip(8); // score min/max
        reader.Skip(8); // strength min/max (single)
        ScrCursor.ReadWideString(tail, ref reader); // ruins
    }

    // Place.load: star; type; then optional fields whose presence depends on the *value* of type
    // (pt_: FREE=0, NEAR_PLANET=1, IN_PLANET=2, TO_STAR=3, NEAR_ITEM=4, FROM_SHIP=5), not on version.
    // Type 6 is beyond that enum: instead of naming an object it names two script variables holding
    // the coordinates, so it carries two widestrs and then the radius. Mod_ShuMercsHQ.scr is the only
    // file in the corpus that uses it, and the two names its one type-6 place carries — QuestPlaceX
    // and QuestPlaceY — are Integer local variables declared earlier in that same file.
    private static void SkipPlace(ReadOnlySpan<byte> tail, ref SpanReader reader)
    {
        ScrCursor.ReadWideString(tail, ref reader); // star
        uint type = reader.ReadUInt32LE();

        if (type == 6)
        {
            ScrCursor.ReadWideString(tail, ref reader); // x variable
            ScrCursor.ReadWideString(tail, ref reader); // y variable
            reader.Skip(4); // radius
            return;
        }

        if (type > 6)
        {
            // Which optional fields follow is decided entirely by this value, so an unrecognised one
            // leaves no safe default: taking the generic path silently mis-sizes the place and the
            // walk fails later somewhere unrelated, which is how the type-6 place presented.
            throw new ResFormatException(FormatName, reader.Position - 4,
                $"Unknown place type {type}; refusing to guess which optional fields follow it.");
        }

        if (type != 0) // not FREE
            ScrCursor.ReadWideString(tail, ref reader); // object
        if (type == 0) // FREE
            reader.Skip(4); // angle
        if (type == 0 || type == 3 || type == 5) // FREE, TO_STAR, FROM_SHIP
            reader.Skip(4); // distance
        if (type != 2) // not IN_PLANET
            reader.Skip(4); // radius
        if (type == 3 || type == 5) // TO_STAR, FROM_SHIP
            reader.Skip(4); // angle (second, mutually exclusive with the FREE-only angle above)
    }

    // Item.load: place; kind; type; size; level; radius; owner; useless. No version differences.
    private static void SkipItem(ReadOnlySpan<byte> tail, ref SpanReader reader)
    {
        ScrCursor.ReadWideString(tail, ref reader); // place
        reader.Skip(4); // kind
        reader.Skip(4); // type
        reader.Skip(4); // size
        reader.Skip(4); // level
        reader.Skip(4); // radius
        reader.Skip(4); // owner
        ScrCursor.ReadWideString(tail, ref reader); // useless
    }

    // Group.load: planet; state; owner; type; count min/max; speed min/max; weapon; cargohook;
    // emptyspace; friendship (v6 only); add_player; rating+score min/max (v6 only); status
    // (trader/warrior/pirate min/max); search_distance; dialog; strength min/max (single); ruins.
    private static void SkipGroup(ReadOnlySpan<byte> tail, ref SpanReader reader, bool legacy)
    {
        ScrCursor.ReadWideString(tail, ref reader); // planet
        reader.Skip(4); // state
        reader.Skip(4); // owner
        reader.Skip(4); // type
        reader.Skip(8); // count min/max
        reader.Skip(8); // speed min/max
        reader.Skip(4); // weapon
        reader.Skip(4); // cargohook
        reader.Skip(4); // emptyspace
        if (legacy)
            reader.Skip(4); // friendship
        reader.Skip(1); // add_player
        if (legacy)
        {
            reader.Skip(8); // rating min/max
            reader.Skip(8); // score min/max
        }
        reader.Skip(24); // status: trader/warrior/pirate min/max (3 * 2 * int)
        reader.Skip(4); // search_distance
        ScrCursor.ReadWideString(tail, ref reader); // dialog
        reader.Skip(8); // strength min/max (single)
        ScrCursor.ReadWideString(tail, ref reader); // ruins
    }

    // GroupLink.load: begin; end; relation[0]; relation[1]; war_weight min/max (single). No version
    // differences, and no per-element name in the stream.
    private static void SkipGroupLink(ref SpanReader reader)
    {
        reader.Skip(4); // begin
        reader.Skip(4); // end
        reader.Skip(4); // relation[0]
        reader.Skip(4); // relation[1]
        reader.Skip(8); // war_weight min/max (single)
    }

    // State.load up to (not including) the trailing code widestr, which the caller captures as a span:
    // type; object (only when type is not NONE/FREE); attack list; take_item; take_all; out_msg;
    // in_msg; ether.
    private static void SkipStateHeader(ReadOnlySpan<byte> tail, ref SpanReader reader)
    {
        uint type = reader.ReadUInt32LE();
        // mt_: NONE=0, MOVE=1, FOLLOW=2, JUMP=3, LANDING=4, FREE=5
        if (type != 0 && type != 5)
            ScrCursor.ReadWideString(tail, ref reader); // object

        int attackCount = ReadCount(ref reader, "State attack count");
        for (int i = 0; i < attackCount; i++)
            ScrCursor.ReadWideString(tail, ref reader);

        ScrCursor.ReadWideString(tail, ref reader); // take_item
        reader.Skip(1); // take_all
        ScrCursor.ReadWideString(tail, ref reader); // out_msg
        ScrCursor.ReadWideString(tail, ref reader); // in_msg
        ScrCursor.ReadWideString(tail, ref reader); // ether
    }
}
