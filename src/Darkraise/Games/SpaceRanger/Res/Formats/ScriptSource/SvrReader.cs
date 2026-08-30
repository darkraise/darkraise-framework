namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Io;

/// <summary>
/// Reads the binary form of an authored RScript project into the same <see cref="ScriptSourceDocument"/>
/// the JSON reader produces.
///
/// <para>The layout comes from the RScript editor's own Delphi sources: <c>Form_Main.pas</c> writes
/// the magic, the version and the view position, then <c>MainSave</c> (main.pas) and the polymorphic
/// object walk in <c>GraphUnit.pas</c>; each object's fields are its class's <c>Save</c> in
/// <c>src/Form_*.pas</c>, and the primitive encodings are <c>EC_Buf.pas</c>. That source documents
/// file version 5 only. Versions 7 and 8 were recovered by decoding the real corpus and requiring
/// the walk to end on the file's last byte — see <see cref="Read"/> for what that establishes and
/// what it does not.</para>
///
/// <para><b>Payload shapes here are NOT the ones <see cref="RsonReader"/> produces.</b> Both readers
/// fill the same <see cref="ScriptSourceDocument"/> and agree on every typed property — id, type,
/// name, category, position, parent, links, rects, text table — but three
/// <see cref="ScriptObject.Payload"/> entries differ, because each reader reproduces its own file
/// format rather than converting to a common form:
/// <list type="bullet">
/// <item><c>Code</c> (on Tif/Twhile/Top) is a single JSON string here, holding the whole script body
/// with its line breaks embedded. From .rson it is a JSON <em>array</em>, one element per line.</item>
/// <item><c>Total.Lines</c> accompanies that array in .rson and is absent here, since the binary
/// stores no line count.</item>
/// <item><c>DMsg.Num</c> (TDialogMsg) and <c>AMsg.Num</c> (TDialogAnswer) are present in .rson as
/// decimal strings and absent here, for the same reason: the binary does not store them. They are
/// the ordinal of the message within its dialog, and an editor is expected to maintain them.</item>
/// </list>
/// Nothing in this assembly depends on the difference — the writer only ever round-trips documents
/// that came from .rson, and the twin cross-check compares typed properties, not payloads. Any
/// consumer that accepts documents from <em>both</em> readers must handle both shapes, or normalise
/// on import; reading <c>Code</c> as an array will fail on every .svr-sourced document, and reading
/// it as a string will fail on every .rson-sourced one.</para>
/// </summary>
public static class SvrReader
{
    private const string FormatName = "svr";

    /// <summary>Shared with the JSON form: both encode one object model.</summary>
    private const uint ScriptSourceMagic = 0x22334455;

    /// <summary>Versions 5, 7 and 8 all decode cleanly against the corpus. 6 is accepted on the
    /// assumption it shares 7's header, which is unverified — no version-6 file exists in any tree
    /// surveyed — but a wrong assumption there desynchronises the walk and is caught by the
    /// end-of-buffer check rather than producing a plausible-looking wrong document. Versions below
    /// 5 need the pre-5 branches of the Delphi <c>Load</c> methods, which are deliberately not
    /// implemented because no such file exists to test them against.</summary>
    private const int MinVersion = 5;

    private const int MaxVersion = 8;

    /// <summary>The version at which the header stopped writing the output-text path as a
    /// BlockPar keyed by language and started writing it as a plain string, and stopped writing the
    /// (always empty) translation block. Established by decoding: with the pre-8 header the version-8
    /// files desynchronise immediately, and with the version-8 header they run to the exact last
    /// byte.</summary>
    private const int FlatTextOutVersion = 8;

    /// <summary>BlockPars in the corpus are one level deep. The bound exists so a corrupt file
    /// cannot recurse until the stack overflows, which no <c>catch</c> can turn back into a
    /// skipped file.</summary>
    private const int MaxBlockParDepth = 32;

    /// <summary>The code-kind byte, in the spelling the JSON form uses. <c>Form_If.pas:22</c>
    /// documents 0, 1 and 2 as Normal, Init and Global; the JSON form renames Normal to "Turn" and
    /// adds a fourth name, and 3 is the only value beyond 2 that appears in version 7 and 8 files,
    /// so 3 is DialogBegin by elimination.</summary>
    private static readonly string[] CodeTypeNames = ["Turn", "Init", "Global", "DialogBegin"];

    private static readonly JsonElement JsonTrue = ParseJson("true");

    private static readonly JsonElement JsonFalse = ParseJson("false");

    public static ScriptSourceDocument ReadFile(string path) => Read(File.ReadAllBytes(path));

    /// <summary>
    /// Decodes one .svr file.
    ///
    /// <para>The walk is required to finish on the last byte of the buffer, and every class tag is
    /// required to name a known class. Together those make a mis-parse loud rather than silent: a
    /// field walk that lost sync would have to re-synchronise at exactly end-of-file, with every
    /// intervening length-prefixed string and tagged record still landing on a valid class name. All
    /// 46 real .svr files found across the local corpus satisfy both, and every id they contain
    /// resolves to an object in the list.</para>
    ///
    /// <para>What that does not establish is the meaning of individual fields inside a record of the
    /// right total size. Where the JSON form and the version-5 source disagree on a field's name,
    /// the name below follows the JSON form and the order follows the binary; fields the JSON form
    /// dropped keep their version-5 names.</para>
    /// </summary>
    public static ScriptSourceDocument Read(ReadOnlySpan<byte> data)
    {
        var reader = new SpanReader(data);

        try
        {
            return Walk(data, ref reader);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            // SpanReader signals a short read on a fixed-size field with its own bounds exception.
            // Truncation inside a string or a count is already caught structurally, but truncation
            // inside an int, byte or float reaches here, and callers catch ResFormatException to
            // treat one bad file as unreadable rather than fatal.
            throw new ResFormatException(
                FormatName,
                reader.Position,
                "The field walk ran past the end of the buffer; the file is truncated or corrupt.",
                ex
            );
        }
    }

    private static ScriptSourceDocument Walk(ReadOnlySpan<byte> data, ref SpanReader reader)
    {
        uint magic = reader.ReadUInt32LE();
        if (magic != ScriptSourceMagic)
        {
            throw new ResFormatException(
                FormatName,
                0,
                $"Not a script source: magic is 0x{magic:X8}, expected 0x{ScriptSourceMagic:X8}."
            );
        }

        int version = (int)reader.ReadUInt32LE();
        if (version < MinVersion || version > MaxVersion)
        {
            throw new ResFormatException(
                FormatName,
                4,
                $"Unsupported file version {version}; this build reads {MinVersion} to {MaxVersion}."
            );
        }

        var doc = new ScriptSourceDocument
        {
            FileId = unchecked((int)magic),
            FileVersion = version,
            ViewPosX = reader.ReadInt32LE(),
            ViewPosY = reader.ReadInt32LE(),
        };
        doc.ScriptName = ReadWideString(data, ref reader);
        doc.ScriptFileOut = ReadWideString(data, ref reader);

        if (version >= FlatTextOutVersion)
        {
            doc.ScriptTextOut = ReadWideString(data, ref reader);
        }
        else
        {
            ReadTextOutBlock(data, ref reader, doc);
            ReadTranslationBlock(data, ref reader, doc);
        }
        ReadTextTable(data, ref reader, doc);

        ReadObjects(data, ref reader, doc);
        ReadLinks(data, ref reader, doc);
        ReadRects(data, ref reader, doc);

        if (reader.Remaining != 0)
        {
            throw new ResFormatException(
                FormatName,
                reader.Position,
                $"{reader.Remaining} unread byte(s) after the last record: the field walk did not match this file."
            );
        }
        return doc;
    }

    /// <summary>Before version 8 the output-text path is a BlockPar keyed by language. Every file in
    /// the corpus carries "rus"; one carries "eng" as well, so the extras are kept rather than
    /// dropped.</summary>
    private static void ReadTextOutBlock(ReadOnlySpan<byte> data, ref SpanReader reader, ScriptSourceDocument doc)
    {
        var entries = ReadBlockPar(data, ref reader, doc, 0);
        foreach (var entry in entries)
        {
            if (entry.Name == "rus" && entry.Block is null && doc.ScriptTextOut.Length == 0)
            {
                doc.ScriptTextOut = entry.Value ?? "";
                continue;
            }
            // Anything else this build does not model — a second language, or a nested block no
            // corpus file currently uses — is kept verbatim rather than dropped, matching
            // ReadTranslationBlock.
            doc.UnknownHeaderFields[$"ScriptTextOut.{entry.Name}"] = entry.Block is null
                ? JsonOf(entry.Value ?? "")
                : BlockParToJson(entry.Block);
        }
    }

    /// <summary>The second of the three pre-version-8 BlockPars. Nothing in this build models it and
    /// it is empty in every version-7 file, so it is preserved verbatim rather than interpreted.</summary>
    private static void ReadTranslationBlock(ReadOnlySpan<byte> data, ref SpanReader reader, ScriptSourceDocument doc)
    {
        var entries = ReadBlockPar(data, ref reader, doc, 0);
        if (entries.Count == 0)
            return;

        doc.UnknownHeaderFields["ScriptTranslate"] = BlockParToJson(entries);
    }

    private static JsonElement BlockParToJson(List<BlockParEntry> entries)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteBlockPar(writer, entries);
        }
        return ParseJson(buffer.WrittenSpan);
    }

    /// <summary>The build's string-extraction cache: a BlockPar whose every key is a decimal
    /// identifier and whose every value is the extracted string.</summary>
    private static void ReadTextTable(ReadOnlySpan<byte> data, ref SpanReader reader, ScriptSourceDocument doc)
    {
        int start = reader.Position;
        foreach (var entry in ReadBlockPar(data, ref reader, doc, 0))
        {
            if (
                entry.Block is not null
                || !int.TryParse(entry.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
            )
            {
                throw new ResFormatException(
                    FormatName,
                    start,
                    $"Text table entry '{entry.Name}' is not an identifier/string pair."
                );
            }
            doc.Text.Add(new ScriptTextEntry { Id = id, Text = entry.Value ?? "" });
        }
    }

    private static void ReadObjects(ReadOnlySpan<byte> data, ref SpanReader reader, ScriptSourceDocument doc)
    {
        // Smallest possible object: a 2-byte class-name terminator, two positions, an empty name and
        // a parent index.
        int count = reader.ReadInt32LE();
        EnsureCountFits(count, 16, reader.Remaining, reader.Position, "Object count");

        for (int id = 0; id < count; id++)
        {
            int tagAt = reader.Position;
            string type = ReadWideString(data, ref reader);
            if (!ScriptCategories.ByType.TryGetValue(type, out string? category))
            {
                throw new ResFormatException(FormatName, tagAt, $"Object {id} has unknown class '{type}'.");
            }

            var obj = new ScriptObject
            {
                Id = id,
                Type = type,
                Category = category,
                PosX = reader.ReadInt32LE(),
                PosY = reader.ReadInt32LE(),
            };
            obj.Name = ReadWideString(data, ref reader);
            obj.Parent = reader.ReadInt32LE();
            ReadObjectPayload(data, ref reader, obj);
            doc.Objects.Add(obj);
        }
    }

    private static void ReadObjectPayload(ReadOnlySpan<byte> data, ref SpanReader reader, ScriptObject obj)
    {
        var payload = obj.Payload;
        switch (obj.Type)
        {
            case "TStar":
                payload["Constellation"] = JsonOf(reader.ReadInt32LE());
                payload["Priority"] = JsonOf(reader.ReadInt32LE());
                // Dropped by the JSON writer but still written by the binary one: false in all 56
                // stars in the corpus, across all three versions.
                payload["Subspace"] = JsonOf(ReadBoolean(ref reader));
                payload["NoKling"] = JsonOf(ReadBoolean(ref reader));
                payload["NoComeKling"] = JsonOf(ReadBoolean(ref reader));
                break;

            case "TStarShip":
                payload["Count"] = JsonOf(reader.ReadInt32LE());
                payload["Owner"] = JsonOf(reader.ReadInt32LE());
                payload["Ship.Type"] = JsonOf(reader.ReadInt32LE());
                payload["Player"] = JsonOf(ReadBoolean(ref reader));
                payload["SpeedMin"] = JsonOf(reader.ReadInt32LE());
                payload["SpeedMax"] = JsonOf(reader.ReadInt32LE());
                payload["Weapon"] = JsonOf(reader.ReadInt32LE());
                payload["CargoHook"] = JsonOf(reader.ReadInt32LE());
                payload["EmptySpace"] = JsonOf(reader.ReadInt32LE());
                ReadRatingAndStatus(ref reader, payload);
                ReadStrengthAndRuins(data, ref reader, payload);
                break;

            case "TPlanet":
                payload["Race"] = JsonOf(reader.ReadInt32LE());
                payload["Owner"] = JsonOf(reader.ReadInt32LE());
                payload["Economy"] = JsonOf(reader.ReadInt32LE());
                payload["Goverment"] = JsonOf(reader.ReadInt32LE());
                payload["RangeMin"] = JsonOf(reader.ReadInt32LE());
                payload["RangeMax"] = JsonOf(reader.ReadInt32LE());
                payload["Dialog"] = JsonOf(reader.ReadInt32LE());
                break;

            case "TGroup":
                payload["Owner"] = JsonOf(reader.ReadInt32LE());
                payload["Group.Type"] = JsonOf(reader.ReadInt32LE());
                payload["CntShipMin"] = JsonOf(reader.ReadInt32LE());
                payload["CntShipMax"] = JsonOf(reader.ReadInt32LE());
                payload["SpeedMin"] = JsonOf(reader.ReadInt32LE());
                payload["SpeedMax"] = JsonOf(reader.ReadInt32LE());
                payload["Weapon"] = JsonOf(reader.ReadInt32LE());
                payload["CargoHook"] = JsonOf(reader.ReadInt32LE());
                payload["EmptySpace"] = JsonOf(reader.ReadInt32LE());
                // Dropped by the JSON writer; zero in all 72 groups in the corpus.
                payload["Friend"] = JsonOf(reader.ReadInt32LE());
                payload["AddPlayer"] = JsonOf(ReadBoolean(ref reader));
                ReadRatingAndStatus(ref reader, payload);
                payload["DistSearch"] = JsonOf(reader.ReadInt32LE());
                payload["Dialog"] = JsonOf(reader.ReadInt32LE());
                ReadStrengthAndRuins(data, ref reader, payload);
                break;

            case "TState":
                payload["Move"] = JsonOf(reader.ReadInt32LE());
                payload["MoveObj"] = JsonOf(reader.ReadInt32LE());
                // The bag shape the .rson form carries and the compiler reads — one object per
                // target with a "Target.N" member — not the binary's flat id list, which the
                // compiler skips entry by entry, leaving every imported state with no targets.
                payload["Attack.Items"] = ReadTargetBags(ref reader, payload);
                payload["TakeItem"] = JsonOf(reader.ReadInt32LE());
                payload["TakeAllItem"] = JsonOf(ReadBoolean(ref reader));
                // Named FMsgOut and FMsgIn in the version-5 source and OnTalk/OnActCode in the JSON
                // form. Nothing distinguishes them by value — the corpus writes the same string into
                // both — so the pairing is positional, which every other renamed field in this
                // format also is.
                payload["OnTalk"] = JsonOf(ReadWideString(data, ref reader));
                payload["OnActCode"] = JsonOf(ReadWideString(data, ref reader));
                payload["EType"] = JsonOf(reader.ReadInt32LE());
                payload["EUnique"] = JsonOf(ReadWideString(data, ref reader));
                payload["EMsg"] = JsonOf(ReadWideString(data, ref reader));
                break;

            case "TPlace":
                payload["Place.Type"] = JsonOf(reader.ReadInt32LE());
                payload["Angle"] = JsonOf(ReadSingle(ref reader));
                payload["Dist"] = JsonOf(ReadSingle(ref reader));
                payload["Radius"] = JsonOf(reader.ReadInt32LE());
                // The JSON form also carries Obj2, so a later version very likely appended a second
                // reference here. No version-7 or -8 file in the corpus contains a TPlace at all, so
                // this reads the version-5 shape; if a newer file does append a field the walk will
                // end short of the last byte and Read will reject the file.
                payload["Obj1"] = JsonOf(reader.ReadInt32LE());
                break;

            case "TItem":
                payload["Class"] = JsonOf(reader.ReadInt32LE());
                payload["Item.Type"] = JsonOf(reader.ReadInt32LE());
                payload["Size"] = JsonOf(reader.ReadInt32LE());
                payload["Level"] = JsonOf(reader.ReadInt32LE());
                payload["Radius"] = JsonOf(reader.ReadInt32LE());
                payload["Owner"] = JsonOf(reader.ReadInt32LE());
                payload["Useless"] = JsonOf(ReadWideString(data, ref reader));
                break;

            // Twhile appears in the JSON corpus with exactly Tif's field set and never in the binary
            // corpus, so it is read as a Tif. A wrong guess desynchronises the walk rather than
            // producing a wrong document.
            case "Tif":
            case "Twhile":
            case "Top":
                payload["Code"] = JsonOf(ReadWideString(data, ref reader));
                payload["Code.Type"] = JsonOf(ReadCodeType(ref reader));
                break;

            case "TEther":
                payload["Ether.Type"] = JsonOf(reader.ReadInt32LE());
                payload["Unique"] = JsonOf(ReadWideString(data, ref reader));
                payload["Msg"] = JsonOf(ReadWideString(data, ref reader));
                payload["Ship1"] = JsonOf(ReadWideString(data, ref reader));
                payload["Ship2"] = JsonOf(ReadWideString(data, ref reader));
                payload["Ship3"] = JsonOf(ReadWideString(data, ref reader));
                break;

            case "TVar":
                // The binary stores the editor's own type code — Str=3, Float=4, Array=5, NOT the
                // .scr enum. Every other layer — the .rson format, the schema, the inspector and
                // the compiler — names it, so a raw code compiled as an untyped variable and
                // showed the inspector a number.
                payload["Var.Type"] = JsonOf(ScriptVariableTypes.NameOfSvr(reader.ReadInt32LE()));
                payload["Init"] = JsonOf(ReadWideString(data, ref reader));
                payload["Global"] = JsonOf(ReadBoolean(ref reader));
                break;

            case "TDialog":
                break;

            case "TDialogMsg":
            case "TDialogAnswer":
                payload["Msg"] = JsonOf(ReadWideString(data, ref reader));
                break;

            default:
                throw new ResFormatException(FormatName, reader.Position, $"No field layout for class '{obj.Type}'.");
        }
    }

    /// <summary>The rating and status block TGroup and TStarShip share. Rating and Score are dropped
    /// by the JSON writer but still written by the binary one, so they keep their version-5 names.</summary>
    private static void ReadRatingAndStatus(ref SpanReader reader, Dictionary<string, JsonElement> payload)
    {
        payload["RatingMin"] = JsonOf(reader.ReadInt32LE());
        payload["RatingMax"] = JsonOf(reader.ReadInt32LE());
        payload["StatusTraderMin"] = JsonOf(reader.ReadInt32LE());
        payload["StatusTraderMax"] = JsonOf(reader.ReadInt32LE());
        payload["StatusWarriorMin"] = JsonOf(reader.ReadInt32LE());
        payload["StatusWarriorMax"] = JsonOf(reader.ReadInt32LE());
        payload["StatusPirateMin"] = JsonOf(reader.ReadInt32LE());
        payload["StatusPirateMax"] = JsonOf(reader.ReadInt32LE());
        payload["ScoreMin"] = JsonOf(reader.ReadInt32LE());
        payload["ScoreMax"] = JsonOf(reader.ReadInt32LE());
    }

    private static void ReadStrengthAndRuins(
        ReadOnlySpan<byte> data,
        ref SpanReader reader,
        Dictionary<string, JsonElement> payload
    )
    {
        payload["StrengthMin"] = JsonOf(ReadSingle(ref reader));
        payload["StrengthMax"] = JsonOf(ReadSingle(ref reader));
        payload["Ruins"] = JsonOf(ReadWideString(data, ref reader));
    }

    private static void ReadLinks(ReadOnlySpan<byte> data, ref SpanReader reader, ScriptSourceDocument doc)
    {
        // Smallest possible link: a 2-byte class-name terminator, two endpoints, Nom and Arrow.
        int count = reader.ReadInt32LE();
        EnsureCountFits(count, 15, reader.Remaining, reader.Position, "Link count");

        for (int i = 0; i < count; i++)
        {
            int tagAt = reader.Position;
            string type = ReadWideString(data, ref reader);
            var link = new ScriptLink
            {
                Type = type,
                Begin = reader.ReadInt32LE(),
                End = reader.ReadInt32LE(),
                Nom = reader.ReadInt32LE(),
                Arrow = ReadBoolean(ref reader),
            };
            switch (type)
            {
                case "TGraphLink":
                    break;

                case "TStarLink":
                    link.Payload["DistMin"] = JsonOf(reader.ReadInt32LE());
                    link.Payload["DistMax"] = JsonOf(reader.ReadInt32LE());
                    // AngleRange, RelMin and RelMax are dropped by the JSON writer but still written
                    // by the binary one, so they keep their version-5 names.
                    link.Payload["AngleRange"] = JsonOf(reader.ReadInt32LE());
                    link.Payload["RelMin"] = JsonOf(reader.ReadInt32LE());
                    link.Payload["RelMax"] = JsonOf(reader.ReadInt32LE());
                    link.Payload["Hole"] = JsonOf(ReadBoolean(ref reader));
                    break;

                case "TGroupLink":
                    link.Payload["Rel1"] = JsonOf(reader.ReadInt32LE());
                    link.Payload["Rel2"] = JsonOf(reader.ReadInt32LE());
                    link.Payload["WarWeightMin"] = JsonOf(ReadSingle(ref reader));
                    link.Payload["WarWeightMax"] = JsonOf(ReadSingle(ref reader));
                    break;

                case "TStateLink":
                    link.Payload["Expr"] = JsonOf(ReadWideString(data, ref reader));
                    link.Payload["Priority"] = JsonOf(reader.ReadInt32LE());
                    break;

                default:
                    throw new ResFormatException(FormatName, tagAt, $"Link {i} has unknown class '{type}'.");
            }
            doc.Links.Add(link);
        }
    }

    private static void ReadRects(ReadOnlySpan<byte> data, ref SpanReader reader, ScriptSourceDocument doc)
    {
        // Smallest possible rect: a 2-byte class-name terminator, the 58-byte fixed part, and the
        // two string terminators inside it.
        int count = reader.ReadInt32LE();
        EnsureCountFits(count, 60, reader.Remaining, reader.Position, "Rect count");

        for (int i = 0; i < count; i++)
        {
            int tagAt = reader.Position;
            string type = ReadWideString(data, ref reader);
            if (type != "TGraphRectText")
            {
                throw new ResFormatException(FormatName, tagAt, $"Rect {i} has unknown class '{type}'.");
            }

            var rect = new ScriptRect();
            rect.Fields["Type"] = JsonOf(type);
            rect.Fields["Rect.Left"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["Rect.Top"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["Rect.Right"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["Rect.Bottom"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["FStyle"] = JsonOf(reader.ReadByte());
            rect.Fields["FColor"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["BStyle"] = JsonOf(reader.ReadByte());
            rect.Fields["BColor"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["BSize"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["BCoef"] = JsonOf(ReadSingle(ref reader));
            rect.Fields["AlignX"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["AlignY"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["AlignRect"] = JsonOf(ReadBoolean(ref reader));
            rect.Fields["Text"] = JsonOf(ReadWideString(data, ref reader));
            rect.Fields["Color"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["Font"] = JsonOf(ReadWideString(data, ref reader));
            rect.Fields["FontSize"] = JsonOf(reader.ReadInt32LE());
            rect.Fields["fsBold"] = JsonOf(ReadBoolean(ref reader));
            rect.Fields["fsItalic"] = JsonOf(ReadBoolean(ref reader));
            rect.Fields["fsUnderline"] = JsonOf(ReadBoolean(ref reader));
            doc.Rects.Add(rect);
        }
    }

    private sealed record BlockParEntry(string Name, string? Value, List<BlockParEntry>? Block);

    /// <summary>Reads the editor's generic name/value tree (<c>EC_BlockPar.pas</c>). The leading
    /// flag says whether the writer emitted its sort index, which adds two integers per entry. The
    /// flag and those index bytes are the only part of a BlockPar the entry tree cannot express, so
    /// they are recorded on the document in walk order for a writer to reproduce.</summary>
    private static List<BlockParEntry> ReadBlockPar(
        ReadOnlySpan<byte> data,
        ref SpanReader reader,
        ScriptSourceDocument doc,
        int depth
    )
    {
        if (depth > MaxBlockParDepth)
        {
            throw new ResFormatException(FormatName, reader.Position, $"BlockPar nested deeper than {MaxBlockParDepth} levels.");
        }

        bool sorted = ReadBoolean(ref reader);
        int count = reader.ReadInt32LE();
        // Cheapest entry: the sort index if present, the kind byte, and two empty-string terminators.
        EnsureCountFits(count, sorted ? 13 : 5, reader.Remaining, reader.Position, "BlockPar entry count");

        // Reserved before the entry loop so a nested block lands after its parent, not before it.
        var sorting = new BlockParSorting { Sorted = sorted };
        doc.BlockParSorting.Add(sorting);

        var entries = new List<BlockParEntry>(count);
        for (int i = 0; i < count; i++)
        {
            if (sorted)
            {
                sorting.EntrySortIndices.Add(reader.ReadBytes(8).ToArray());
            }
            int kindAt = reader.Position;
            byte kind = reader.ReadByte();
            string name = ReadWideString(data, ref reader);
            entries.Add(
                kind switch
                {
                    1 => new BlockParEntry(name, ReadWideString(data, ref reader), null),
                    2 => new BlockParEntry(name, null, ReadBlockPar(data, ref reader, doc, depth + 1)),
                    _ => throw new ResFormatException(
                        FormatName,
                        kindAt,
                        $"BlockPar entry kind {kind} is neither a value (1) nor a block (2)."
                    ),
                }
            );
        }
        return entries;
    }

    private static void WriteBlockPar(Utf8JsonWriter writer, List<BlockParEntry> entries)
    {
        writer.WriteStartObject();
        foreach (var entry in entries)
        {
            writer.WritePropertyName(entry.Name);
            if (entry.Block is null)
                writer.WriteStringValue(entry.Value ?? "");
            else
                WriteBlockPar(writer, entry.Block);
        }
        writer.WriteEndObject();
    }

    /// <summary>Scans for the 0x0000 terminator and decodes only that span. Strings are
    /// null-terminated UTF-16LE with no length prefix (<c>EC_Buf.pas</c>), so an unterminated one
    /// means the walk is no longer on a string boundary.</summary>
    private static string ReadWideString(ReadOnlySpan<byte> data, ref SpanReader reader)
    {
        int start = reader.Position;
        int i = start;
        while (i + 1 < data.Length && (data[i] != 0 || data[i + 1] != 0))
        {
            i += 2;
        }
        if (i + 1 >= data.Length)
        {
            throw new ResFormatException(FormatName, start, "Unterminated wide string.");
        }

        string value = Encoding.Unicode.GetString(data[start..i]);
        reader.Seek(i + 2);
        return value;
    }

    private static bool ReadBoolean(ref SpanReader reader) => reader.ReadByte() != 0;

    private static float ReadSingle(ref SpanReader reader)
    {
        int at = reader.Position;
        float value = BinaryPrimitives.ReadSingleLittleEndian(reader.ReadBytes(4));
        if (!float.IsFinite(value))
        {
            throw new ResFormatException(FormatName, at, $"Float is {value}; the walk is not on a float boundary.");
        }
        return value;
    }

    private static string ReadCodeType(ref SpanReader reader)
    {
        int at = reader.Position;
        byte raw = reader.ReadByte();
        if (raw >= CodeTypeNames.Length)
        {
            throw new ResFormatException(
                FormatName,
                at,
                $"Code kind {raw} is outside the known range 0..{CodeTypeNames.Length - 1}."
            );
        }
        return CodeTypeNames[raw];
    }

    private static JsonElement ReadTargetBags(ref SpanReader reader, Dictionary<string, JsonElement> payload)
    {
        int count = reader.ReadInt32LE();
        EnsureCountFits(count, 4, reader.Remaining, reader.Position, "Target count");
        payload["Attack.Count"] = JsonOf(count);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            for (int i = 0; i < count; i++)
            {
                writer.WriteStartObject();
                writer.WriteNumber("Target." + i.ToString(CultureInfo.InvariantCulture), reader.ReadInt32LE());
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }

        return ParseJson(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    private static JsonElement ReadIdArray(ref SpanReader reader)
    {
        int count = reader.ReadInt32LE();
        EnsureCountFits(count, 4, reader.Remaining, reader.Position, "Target count");

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            for (int i = 0; i < count; i++)
            {
                writer.WriteNumberValue(reader.ReadInt32LE());
            }
            writer.WriteEndArray();
        }
        return ParseJson(buffer.WrittenSpan);
    }

    /// <summary>
    /// Rejects a count the remaining buffer could not possibly satisfy before it is used to size an
    /// allocation or drive a loop, mirroring <c>ScrCursor.EnsureCountFits</c>: without this a corrupt
    /// count near int.MaxValue surfaces as <see cref="OutOfMemoryException"/> instead of
    /// <see cref="ResFormatException"/>, the type callers catch to treat one bad file as unreadable
    /// rather than fatal.
    /// </summary>
    private static void EnsureCountFits(int count, int minElementSize, int remaining, int position, string what)
    {
        if (count < 0 || (long)count * minElementSize > remaining)
        {
            throw new ResFormatException(
                FormatName,
                position,
                $"{what} ({count}) is impossible: only {remaining} bytes remain and each element needs at least {minElementSize}."
            );
        }
    }

    private static JsonElement JsonOf(bool value) => value ? JsonTrue : JsonFalse;

    private static JsonElement JsonOf(int value) => ParseJson(value.ToString(CultureInfo.InvariantCulture));

    private static JsonElement JsonOf(float value) => ParseJson(value.ToString("R", CultureInfo.InvariantCulture));

    private static JsonElement JsonOf(string value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStringValue(value);
        }
        return ParseJson(buffer.WrittenSpan);
    }

    /// <summary>Builds a detached <see cref="JsonElement"/> from raw JSON. Going through
    /// <see cref="JsonDocument"/> rather than the serialiser keeps this free of the reflection the
    /// app's trimming warnings track.</summary>
    private static JsonElement ParseJson(ReadOnlySpan<byte> json)
    {
        var jsonReader = new Utf8JsonReader(json);
        using var parsed = JsonDocument.ParseValue(ref jsonReader);
        return parsed.RootElement.Clone();
    }

    private static JsonElement ParseJson(string json)
    {
        using var parsed = JsonDocument.Parse(json);
        return parsed.RootElement.Clone();
    }
}
