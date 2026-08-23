using System;
using System.Collections.Generic;
using System.Globalization;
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

    /// <summary>Located code spans only. Kept as the surface most callers need, and as the signature
    /// <see cref="ScrScript.CodeSpans"/> has always had.
    /// <para/>
    /// Note the cost this now carries: <see cref="ScrScript.CodeSpans"/> rescans on EVERY access and
    /// <c>GetCode</c>/<c>SetCode</c> each call it, so a 43-span script performs 43 full walks that now
    /// allocate every record rather than only the span list. Acceptable at corpus scale — the save
    /// sweep already runs 213 files in 7.5 seconds — but if a sweep slows measurably, cache the
    /// structure against the Tail assignment rather than reverting this.</summary>
    public static IReadOnlyList<ScrCodeSpan> Scan(ReadOnlySpan<byte> tail, uint version) => Read(tail, version).Spans;

    /// <summary>The same single walk, returning the records it reads as well as the spans it locates.</summary>
    public static ScrStructure Read(ReadOnlySpan<byte> tail, uint version)
    {
        var spans = new List<ScrCodeSpan>();
        var localVars = new List<ScrLocalVar>();
        var stars = new List<ScrStar>();
        var places = new List<ScrPlace>();
        var items = new List<ScrItem>();
        var groups = new List<ScrGroup>();
        var groupLinks = new List<ScrGroupLink>();
        var states = new List<ScrState>();
        var dialogs = new List<ScrDialog>();
        var messages = new List<ScrDialogMsg>();
        var answers = new List<ScrDialogAnswer>();
        int constellations;
        var reader = new SpanReader(tail);

        try
        {
            // Version 8 carries the same tail shape as 7; only 6 has the extra legacy fields below.
            bool legacy = version < 7;

            int localVarCount = ReadCount(ref reader, "localVarCount");
            for (int i = 0; i < localVarCount; i++)
            {
                string localName = ScrCursor.ReadWideString(tail, ref reader);
                localVars.Add(ReadLocalVar(tail, ref reader, localName));
            }

            constellations = reader.ReadInt32LE(); // scalar, not a count

            int starCount = ReadCount(ref reader, "starCount");
            for (int i = 0; i < starCount; i++)
            {
                string name = ScrCursor.ReadWideString(tail, ref reader);
                stars.Add(ReadStar(tail, ref reader, name, legacy));
            }

            int placeCount = ReadCount(ref reader, "placeCount");
            for (int i = 0; i < placeCount; i++)
            {
                string name = ScrCursor.ReadWideString(tail, ref reader);
                places.Add(ReadPlace(tail, ref reader, name));
            }

            int itemCount = ReadCount(ref reader, "itemCount");
            for (int i = 0; i < itemCount; i++)
            {
                string name = ScrCursor.ReadWideString(tail, ref reader);
                items.Add(ReadItem(tail, ref reader, name));
            }

            int groupCount = ReadCount(ref reader, "groupCount");
            for (int i = 0; i < groupCount; i++)
            {
                string name = ScrCursor.ReadWideString(tail, ref reader);
                groups.Add(ReadGroup(tail, ref reader, name, legacy));
            }

            int groupLinkCount = ReadCount(ref reader, "groupLinkCount");
            for (int i = 0; i < groupLinkCount; i++)
            {
                groupLinks.Add(ReadGroupLink(ref reader)); // no per-element name in the stream
            }

            spans.Add(ReadCodeSpan(tail, ref reader, "InitCode", ""));
            spans.Add(ReadCodeSpan(tail, ref reader, "TurnCode", ""));
            spans.Add(ReadCodeSpan(tail, ref reader, "DialogBeginCode", ""));

            int stateCount = ReadCount(ref reader, "stateCount");
            for (int i = 0; i < stateCount; i++)
            {
                string name = ScrCursor.ReadWideString(tail, ref reader);
                var header = ReadStateHeader(tail, ref reader);
                var span = ReadCodeSpan(tail, ref reader, "StateCode", name);
                spans.Add(span);
                states.Add(header with { Name = name, Code = span });
            }

            int dialogCount = ReadCount(ref reader, "dialogCount");
            for (int i = 0; i < dialogCount; i++)
            {
                string name = ScrCursor.ReadWideString(tail, ref reader);
                var span = ReadCodeSpan(tail, ref reader, "DialogCode", name); // Dialog has no fields but its code
                spans.Add(span);
                dialogs.Add(new ScrDialog(name, span));
            }

            int msgCount = ReadCount(ref reader, "msgCount");
            for (int i = 0; i < msgCount; i++)
            {
                string command = ScrCursor.ReadWideString(tail, ref reader); // no per-element name in the stream
                var span = ReadCodeSpan(tail, ref reader, "DialogMsgCode", i.ToString(CultureInfo.InvariantCulture));
                spans.Add(span);
                messages.Add(new ScrDialogMsg(command, span));
            }

            int answerCount = ReadCount(ref reader, "answerCount");
            for (int i = 0; i < answerCount; i++)
            {
                string command = ScrCursor.ReadWideString(tail, ref reader); // no per-element name in the stream
                string line = ScrCursor.ReadWideString(tail, ref reader); // never .Trim()'d
                var span = ReadCodeSpan(tail, ref reader, "DialogAnswerCode", i.ToString(CultureInfo.InvariantCulture));
                spans.Add(span);
                answers.Add(new ScrDialogAnswer(command, line, span));
            }
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ResFormatException(
                FormatName,
                reader.Position,
                "Tail scan ran past the end of the buffer; the file is truncated or corrupt.",
                ex
            );
        }

        return new ScrStructure
        {
            Spans = spans,
            Constellations = constellations,
            LocalVars = localVars,
            Stars = stars,
            Places = places,
            Items = items,
            Groups = groups,
            GroupLinks = groupLinks,
            States = states,
            Dialogs = dialogs,
            Messages = messages,
            Answers = answers,
        };
    }

    /// <summary>The four-byte fields the reference calls angle, distance and strength are IEEE
    /// single-precision, which the compiler's own WriteSingle calls confirm.</summary>
    private static float ReadSingle(ref SpanReader reader) => BitConverter.Int32BitsToSingle(reader.ReadInt32LE());

    /// <summary>
    /// A local variable's typed payload, kept rather than skipped. An array's elements are retained in
    /// full: the walk always read them correctly, but only the count survived into the model, so a
    /// rewrite re-emitted every element as the trivial placeholder and lost its value.
    /// </summary>
    private static ScrLocalVar ReadLocalVar(ReadOnlySpan<byte> tail, ref SpanReader reader, string name)
    {
        var type = (ScrVarType)reader.ReadByte();
        switch (type)
        {
            case ScrVarType.Unknown:
                return new ScrLocalVar(name, type, string.Empty); // a bare tag with no payload
            case ScrVarType.Integer:
                return new ScrLocalVar(name, type, reader.ReadInt32LE().ToString(CultureInfo.InvariantCulture));
            case ScrVarType.Dword:
                // ScriptCompiler routes "Dword" through IntegerInit, which parses with int.TryParse, so
                // a value above int.MaxValue would come back as a diagnostic and a zero. Stored as a
                // signed round trip instead, which reproduces the same four bytes.
                return new ScrLocalVar(name, type, ((int)reader.ReadUInt32LE()).ToString(CultureInfo.InvariantCulture));
            case ScrVarType.Float:
                return new ScrLocalVar(name, type, ScrCursor.ReadFloat64(ref reader).ToString("R", CultureInfo.InvariantCulture));
            case ScrVarType.String:
                return new ScrLocalVar(name, type, ScrCursor.ReadWideString(tail, ref reader));
            case ScrVarType.Array:
                int count = ReadCount(ref reader, "array variable element count");
                var elements = new List<ScrArrayElement>(count);
                for (int i = 0; i < count; i++)
                {
                    string elementName = ScrCursor.ReadWideString(tail, ref reader);
                    elements.Add(ReadArrayElement(tail, ref reader, elementName, 0));
                }

                return new ScrLocalVar(name, type, count.ToString(CultureInfo.InvariantCulture)) { Elements = elements };
            default:
                // Falling through with no payload would be a guess at this tag's size, and a wrong
                // guess desynchronises everything after it.
                throw new ResFormatException(
                    FormatName,
                    reader.Position - 1,
                    $"Unknown script variable type tag {(byte)type}; refusing to guess its payload size."
                );
        }
    }

    /// <summary>Depth ceiling for nested array variables. No real file nests at all, but the recursion
    /// below is driven by untrusted bytes and seven bytes of corrupt input buy one more frame. A cap
    /// turns that into a <see cref="ResFormatException"/> instead of an uncatchable stack overflow.</summary>
    private const int MaxVarDepth = 32;

    /// <summary>
    /// One array element: a full variable record of its own. EVERY shape is sized, because the walk
    /// locates code spans and mis-sizing one desynchronises every span after it — the element bug this
    /// replaced was silent for exactly that reason. What cannot be modelled is a nested array's own
    /// elements, which are sized and dropped; the count is kept so the loss is visible downstream.
    /// </summary>
    private static ScrArrayElement ReadArrayElement(ReadOnlySpan<byte> tail, ref SpanReader reader, string name, int depth)
    {
        if (depth > MaxVarDepth)
        {
            throw new ResFormatException(
                FormatName,
                reader.Position,
                $"Array variables nested more than {MaxVarDepth} deep; the file is corrupt."
            );
        }

        var type = (ScrVarType)reader.ReadByte();
        switch (type)
        {
            case ScrVarType.Unknown:
                return new ScrArrayElement(name, type, string.Empty); // a bare tag: the usual padding element
            case ScrVarType.Integer:
                return new ScrArrayElement(name, type, reader.ReadInt32LE().ToString(CultureInfo.InvariantCulture));
            case ScrVarType.Dword:
                return new ScrArrayElement(name, type, ((int)reader.ReadUInt32LE()).ToString(CultureInfo.InvariantCulture));
            case ScrVarType.Float:
                return new ScrArrayElement(
                    name,
                    type,
                    ScrCursor.ReadFloat64(ref reader).ToString("R", CultureInfo.InvariantCulture)
                );
            case ScrVarType.String:
                return new ScrArrayElement(name, type, ScrCursor.ReadWideString(tail, ref reader));
            case ScrVarType.Array:
                int nested = ReadCount(ref reader, "array variable element count");
                for (int i = 0; i < nested; i++)
                {
                    string nestedName = ScrCursor.ReadWideString(tail, ref reader);
                    ReadArrayElement(tail, ref reader, nestedName, depth + 1);
                }

                return new ScrArrayElement(name, type, nested.ToString(CultureInfo.InvariantCulture));
            default:
                // Falling through with no payload would be a guess at this tag's size, and a wrong guess
                // desynchronises everything after it — silently, since the walk carries on and only
                // fails much later somewhere unrelated. Refuse the file instead.
                throw new ResFormatException(
                    FormatName,
                    reader.Position - 1,
                    $"Unknown script variable type tag {(byte)type}; refusing to guess its payload size."
                );
        }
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

    private static ScrStar ReadStar(ReadOnlySpan<byte> tail, ref SpanReader reader, string name, bool legacy)
    {
        int constellation = reader.ReadInt32LE();
        if (legacy)
            reader.Skip(1); // is_subspace — v6 only, and a v6 file is never derived
        bool noKling = reader.ReadByte() != 0;
        bool noComeKling = reader.ReadByte() != 0;

        int starLinkCount = ReadCount(ref reader, "starLinkCount");
        var links = new List<ScrStarLink>(starLinkCount);
        for (int i = 0; i < starLinkCount; i++)
            links.Add(ReadStarLink(ref reader, legacy));

        int planetCount = ReadCount(ref reader, "planetCount");
        var planets = new List<ScrPlanet>(planetCount);
        for (int i = 0; i < planetCount; i++)
        {
            string planetName = ScrCursor.ReadWideString(tail, ref reader);
            planets.Add(ReadPlanet(tail, ref reader, planetName));
        }

        int shipCount = ReadCount(ref reader, "shipCount");
        var ships = new List<ScrShip>(shipCount);
        for (int i = 0; i < shipCount; i++)
            ships.Add(ReadShip(tail, ref reader, legacy));

        return new ScrStar(name, constellation, noKling, noComeKling, links, planets, ships);
    }

    // StarLink.load: end_star; angle (v6 only); distance min/max; relation min/max + deviation (v6 only); is_hole.
    private static ScrStarLink ReadStarLink(ref SpanReader reader, bool legacy)
    {
        int endStar = (int)reader.ReadUInt32LE();
        if (legacy)
            reader.Skip(4); // angle
        int distanceMin = reader.ReadInt32LE();
        int distanceMax = reader.ReadInt32LE();
        if (legacy)
        {
            reader.Skip(8); // relation min/max
            reader.Skip(4); // deviation
        }

        return new ScrStarLink(endStar, distanceMin, distanceMax, reader.ReadByte() != 0);
    }

    // Planet.load: race; owner; economy; government; range min/max; dialog.
    private static ScrPlanet ReadPlanet(ReadOnlySpan<byte> tail, ref SpanReader reader, string name)
    {
        uint race = reader.ReadUInt32LE();
        uint owner = reader.ReadUInt32LE();
        uint economy = reader.ReadUInt32LE();
        uint government = reader.ReadUInt32LE();
        int rangeMin = reader.ReadInt32LE();
        int rangeMax = reader.ReadInt32LE();

        return new ScrPlanet(
            name,
            race,
            owner,
            economy,
            government,
            rangeMin,
            rangeMax,
            ScrCursor.ReadWideString(tail, ref reader)
        );
    }

    // Ship.load: count; owner; type; is_player; speed min/max; weapon; cargohook; emptyspace;
    // rating min/max (v6 only); status (trader/warrior/pirate min/max); score min/max (v6 only);
    // strength min/max (single); ruins.
    private static ScrShip ReadShip(ReadOnlySpan<byte> tail, ref SpanReader reader, bool legacy)
    {
        int count = reader.ReadInt32LE();
        uint owner = reader.ReadUInt32LE();
        uint type = reader.ReadUInt32LE();
        bool isPlayer = reader.ReadByte() != 0;
        int speedMin = reader.ReadInt32LE();
        int speedMax = reader.ReadInt32LE();
        int weapon = reader.ReadInt32LE();
        int cargoHook = reader.ReadInt32LE();
        int emptySpace = reader.ReadInt32LE();
        if (legacy)
            reader.Skip(8); // rating min/max

        var status = new int[6]; // trader/warrior/pirate min/max
        for (int i = 0; i < status.Length; i++)
            status[i] = reader.ReadInt32LE();

        if (legacy)
            reader.Skip(8); // score min/max

        // Two reads feeding one constructor call: sequenced through locals, because argument
        // evaluation order is not something this should quietly depend on.
        float strengthMin = ReadSingle(ref reader);
        float strengthMax = ReadSingle(ref reader);

        return new ScrShip(
            count,
            owner,
            type,
            isPlayer,
            speedMin,
            speedMax,
            weapon,
            cargoHook,
            emptySpace,
            status,
            strengthMin,
            strengthMax,
            ScrCursor.ReadWideString(tail, ref reader)
        );
    }

    // Place.load: star; type; then optional fields whose presence depends on the *value* of type
    // (pt_: FREE=0, NEAR_PLANET=1, IN_PLANET=2, TO_STAR=3, NEAR_ITEM=4, FROM_SHIP=5), not on version.
    // Type 6 is beyond that enum: instead of naming an object it names two script variables holding
    // the coordinates, so it carries two widestrs and then the radius. Mod_ShuMercsHQ.scr is the only
    // file in the corpus that uses it, and the two names its one type-6 place carries — QuestPlaceX
    // and QuestPlaceY — are Integer local variables declared earlier in that same file.
    private static ScrPlace ReadPlace(ReadOnlySpan<byte> tail, ref SpanReader reader, string name)
    {
        string star = ScrCursor.ReadWideString(tail, ref reader);
        uint type = reader.ReadUInt32LE();

        if (type == 6)
        {
            string x = ScrCursor.ReadWideString(tail, ref reader);
            string y = ScrCursor.ReadWideString(tail, ref reader);
            return new ScrPlace(name, star, type, x, y, 0f, 0f, reader.ReadInt32LE());
        }

        if (type > 6)
        {
            // Which optional fields follow is decided entirely by this value, so an unrecognised one
            // leaves no safe default: taking the generic path silently mis-sizes the place and the
            // walk fails later somewhere unrelated, which is how the type-6 place presented.
            throw new ResFormatException(
                FormatName,
                reader.Position - 4,
                $"Unknown place type {type}; refusing to guess which optional fields follow it."
            );
        }

        string obj = type != 0 ? ScrCursor.ReadWideString(tail, ref reader) : string.Empty; // not FREE
        float angle = type == 0 ? ReadSingle(ref reader) : 0f; // FREE
        float distance = type is 0 or 3 or 5 ? ReadSingle(ref reader) : 0f; // FREE, TO_STAR, FROM_SHIP
        int radius = type != 2 ? reader.ReadInt32LE() : 0; // not IN_PLANET
        if (type is 3 or 5) // TO_STAR, FROM_SHIP
            angle = ReadSingle(ref reader); // second angle, mutually exclusive with the FREE-only one

        return new ScrPlace(name, star, type, obj, string.Empty, angle, distance, radius);
    }

    // Item.load: place; kind; type; size; level; radius; owner; useless. No version differences.
    private static ScrItem ReadItem(ReadOnlySpan<byte> tail, ref SpanReader reader, string name)
    {
        string container = ScrCursor.ReadWideString(tail, ref reader);
        int kind = reader.ReadInt32LE();
        int type = reader.ReadInt32LE();
        int size = reader.ReadInt32LE();
        int level = reader.ReadInt32LE();
        int radius = reader.ReadInt32LE();
        int owner = reader.ReadInt32LE();

        return new ScrItem(name, container, kind, type, size, level, radius, owner, ScrCursor.ReadWideString(tail, ref reader));
    }

    // Group.load: planet; state; owner; type; count min/max; speed min/max; weapon; cargohook;
    // emptyspace; friendship (v6 only); add_player; rating+score min/max (v6 only); status
    // (trader/warrior/pirate min/max); search_distance; dialog; strength min/max (single); ruins.
    private static ScrGroup ReadGroup(ReadOnlySpan<byte> tail, ref SpanReader reader, string name, bool legacy)
    {
        string planet = ScrCursor.ReadWideString(tail, ref reader);
        int state = reader.ReadInt32LE();
        uint owner = reader.ReadUInt32LE();
        uint type = reader.ReadUInt32LE();
        int countMin = reader.ReadInt32LE();
        int countMax = reader.ReadInt32LE();
        int speedMin = reader.ReadInt32LE();
        int speedMax = reader.ReadInt32LE();
        int weapon = reader.ReadInt32LE();
        int cargoHook = reader.ReadInt32LE();
        int emptySpace = reader.ReadInt32LE();
        if (legacy)
            reader.Skip(4); // friendship
        bool addPlayer = reader.ReadByte() != 0;
        if (legacy)
        {
            reader.Skip(8); // rating min/max
            reader.Skip(8); // score min/max
        }

        var status = new int[6]; // trader/warrior/pirate min/max
        for (int i = 0; i < status.Length; i++)
            status[i] = reader.ReadInt32LE();

        int searchDistance = reader.ReadInt32LE();
        string dialog = ScrCursor.ReadWideString(tail, ref reader);
        float strengthMin = ReadSingle(ref reader);
        float strengthMax = ReadSingle(ref reader);

        return new ScrGroup(
            name,
            planet,
            state,
            owner,
            type,
            countMin,
            countMax,
            speedMin,
            speedMax,
            weapon,
            cargoHook,
            emptySpace,
            addPlayer,
            status,
            searchDistance,
            dialog,
            strengthMin,
            strengthMax,
            ScrCursor.ReadWideString(tail, ref reader)
        );
    }

    // GroupLink.load: begin; end; relation[0]; relation[1]; war_weight min/max (single). No version
    // differences, and no per-element name in the stream.
    private static ScrGroupLink ReadGroupLink(ref SpanReader reader)
    {
        int begin = reader.ReadInt32LE();
        int end = reader.ReadInt32LE();
        int relation1 = reader.ReadInt32LE();
        int relation2 = reader.ReadInt32LE();

        // Sequenced through a local: two ReadSingle calls feeding one constructor must not depend on
        // argument evaluation order, or min and max swap silently.
        float warWeightMin = ReadSingle(ref reader);

        return new ScrGroupLink(begin, end, relation1, relation2, warWeightMin, ReadSingle(ref reader));
    }

    // State.load up to (not including) the trailing code widestr, which the caller captures as a span:
    // type; object (only when type is not NONE/FREE); attack list; take_item; take_all; out_msg;
    // in_msg; ether. Name and Code are filled by the caller, the only place both are known.
    private static ScrState ReadStateHeader(ReadOnlySpan<byte> tail, ref SpanReader reader)
    {
        uint move = reader.ReadUInt32LE();

        // mt_: NONE=0, MOVE=1, FOLLOW=2, JUMP=3, LANDING=4, FREE=5
        string moveObject = move is not (0 or 5) ? ScrCursor.ReadWideString(tail, ref reader) : string.Empty;

        int attackCount = ReadCount(ref reader, "State attack count");
        var attacks = new List<string>(attackCount);
        for (int i = 0; i < attackCount; i++)
            attacks.Add(ScrCursor.ReadWideString(tail, ref reader));

        string takeItem = ScrCursor.ReadWideString(tail, ref reader);
        bool takeAll = reader.ReadByte() != 0;
        string outMessage = ScrCursor.ReadWideString(tail, ref reader);
        string inMessage = ScrCursor.ReadWideString(tail, ref reader);
        string ether = ScrCursor.ReadWideString(tail, ref reader);

        return new ScrState(
            string.Empty,
            move,
            moveObject,
            attacks,
            takeItem,
            takeAll,
            outMessage,
            inMessage,
            ether,
            new ScrCodeSpan("StateCode", string.Empty, 0, 0)
        );
    }
}
