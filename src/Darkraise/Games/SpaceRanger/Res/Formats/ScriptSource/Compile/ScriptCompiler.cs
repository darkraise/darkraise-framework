namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;

/// <summary>
/// Assembles a <see cref="ScriptSourceDocument"/> into the bytes of a compiled <c>.scr</c> and the
/// localization table that ships beside it.
///
/// The write order below <em>is</em> the file layout, and <see cref="ScrTailScanner"/> — verified
/// against 308 shipped files with zero trailing bytes — is the authority on which fields exist and
/// how wide they are. The 2004 Delphi reference documents file version 5 and writes a superset:
/// Star.is_subspace, StarLink.angle/relation/deviation, Ship.rating/score and
/// Group.friendship/rating/score are all absent from 7 and 8, and emitting any of them
/// desynchronises every field after it.
///
/// The same write order is also the order string literals are extracted in, which is why one
/// <see cref="ScriptTextExtractor"/> spans the whole compile: identifiers are allocated as literals
/// are first encountered, so a per-section extractor would renumber a translator's work.
/// </summary>
public static class ScriptCompiler
{
    /// <summary>Base indent of every code span stored on a record (state, dialog, message, answer),
    /// as measured across the corpus. The four whole-file sections use
    /// <see cref="ScriptCodeEmitter.BaseLevel"/> instead.</summary>
    private const string RecordLevel = "    ";

    private const string DialogMsgKind = "DialogMsgCode";

    /// <summary>The whole set of "Code.Type" values a code root can be emitted under. Must stay in
    /// step with the four <c>EmitSection</c> calls: a value here with no call silences a root that
    /// is still being dropped.</summary>
    private static readonly string[] Sections = ["Global", "Init", "Turn", "DialogBegin"];

    public static ScriptCompileResult Compile(ScriptSourceDocument document, ScriptCompileOptions options)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(options);

        if (options.Version is not (7u or 8u))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.Version,
                "Only script versions 7 and 8 can be compiled; earlier versions carry fields no source document holds."
            );
        }

        return new Compilation(document, options).Run();
    }

    /// <summary>
    /// Builds the <c>DAnswer</c> line a <c>TDialogAnswer</c> stores ahead of its code span. Public
    /// so the four shapes are testable without standing up a whole dialog.
    ///
    /// Every non-empty name is a command. The 2004 source recognises only nine by name and falls
    /// through to the plain form for anything else, but the corpus ships commands it never knew
    /// (<c>restart</c>, <c>block</c>), so the allowlist is gone.
    /// </summary>
    public static string BuildAnswerSpan(
        string name,
        string message,
        string level,
        string arguments = "",
        string messageCode = ""
    )
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(messageCode);

        // Zero-length, not blank-after-trimming: one corpus answer is named " " and ships as
        // DAnswer(' '), so trimming before this test would move it to the wrong row.
        if (name.Length == 0)
        {
            // An answer with neither name nor message ships as DAnswer(''): the double-quoted form
            // would be extracted into a CT() reference to an empty string that no table holds.
            // Zero-length, not blank-after-trimming — an empty name with a " " message ships as
            // DAnswer(" ") and must keep it.
            if (message.Length == 0 && messageCode.Length == 0)
            {
                return level + "DAnswer('');\r\n";
            }

            return level + "DAnswer(" + WrapMessage(ScriptCodeEmitter.ToCodeText(message), arguments, messageCode) + ");\r\n";
        }

        // 'main' never carries a message: 25 bare 'main' and zero 'main~' across the corpus.
        if (string.Equals(name, "main", StringComparison.OrdinalIgnoreCase) && messageCode.Length == 0)
        {
            return level + "DAnswer('main');\r\n";
        }

        if (message.Trim().Length == 0 && messageCode.Length == 0)
        {
            return level + "DAnswer('" + name + "');\r\n";
        }

        return level
            + "DAnswer('"
            + name
            + "~'+"
            + WrapMessage(ScriptCodeEmitter.ToCodeText(message), arguments, messageCode)
            + ");\r\n";
    }

    /// <summary>A message the inliner could not unwrap stays one argument of a Format, exactly as a
    /// DText head does. Empty arguments mean the ordinary bare literal, which is all but a handful of
    /// the corpus.
    /// <para/>
    /// Raw code wins outright: a message left as a <c>CT()</c> reference is not text at all, and
    /// quoting it would extract the identifier string as a fresh row.</summary>
    private static string WrapMessage(string text, string arguments, string messageCode) =>
        messageCode.Length > 0 ? messageCode
        : arguments.Length > 0 ? "Format(\"" + text + "\"," + arguments + ")"
        : "\"" + text + "\"";

    /// <summary>
    /// Trims a code span to the terminator the stored field actually carries. The emitter ends every
    /// line with CRLF, but only a <c>DialogMsgCode</c> span keeps its last one: all 3831 terminated
    /// spans of that kind end CRLF and all 6134 spans of every other kind end with a bare CR.
    /// </summary>
    private static string FinalizeSpan(string text, string kind) =>
        kind == DialogMsgKind || !text.EndsWith('\n') ? text : text[..^1];

    private sealed class Compilation
    {
        private readonly ScriptSourceDocument document;
        private readonly ScriptCompileOptions options;
        private readonly ScriptCompileContext context;
        private readonly ScriptCodeEmitter emitter;
        private readonly ScriptTextExtractor extractor;
        private readonly List<string> diagnostics = [];

        /// <summary>Names the script exposes to code as variables. Populated while the records are
        /// written but serialized ahead of them, so it has to be a list built in one pass and
        /// flushed afterwards.</summary>
        private readonly List<ScrVar> locals = [];

        private readonly HashSet<string> dialogNames;

        internal Compilation(ScriptSourceDocument document, ScriptCompileOptions options)
        {
            this.document = document;
            this.options = options;
            context = ScriptCompileContext.Create(document);
            emitter = new ScriptCodeEmitter(context, diagnostics);

            // The override wins so a deliberate rename can retarget the table; otherwise the document's
            // own record wins, which is what keeps a cloned script pointing at the table it shipped
            // naming instead of silently orphaning every translated string.
            string name =
                options.ScriptNameOverride ?? (document.TextTableName.Length > 0 ? document.TextTableName : document.ScriptName);
            // The mode comes off the DOCUMENT, never off save-time options: a document reopened from
            // .rson must compile the same way it did when it was derived.
            extractor = new ScriptTextExtractor(
                document.Text,
                "Script." + name + ".",
                document.PreserveTextReferences,
                options.ReservedTextIds
            );

            dialogNames = context.Dialogs.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        }

        internal ScriptCompileResult Run()
        {
            byte[] header = WriteHeader();
            CollectDeclaredVariables();
            byte[] body = WriteBody();
            ReportUnsectionedCodeRoots();
            byte[] localTable = WriteLocalTable();

            byte[] script = new byte[header.Length + localTable.Length + body.Length];
            header.CopyTo(script, 0);
            localTable.CopyTo(script, header.Length);
            body.CopyTo(script, header.Length + localTable.Length);

            return new ScriptCompileResult
            {
                Script = script,
                Text = OrderedTable(),
                Diagnostics = diagnostics,
            };
        }

        /// <summary>
        /// The emitted table is ordered by the identifier's decimal <em>text</em>, not by first
        /// encounter and not numerically: all 130 corpus sources carrying more than one entry are
        /// ordered that way, and only 39 of them happen to also be in numeric order (e.g. one runs
        /// 35, 39, 4, 41). The reference keeps the table in a name-keyed block, which is where that
        /// ordering comes from.
        /// </summary>
        private List<ScriptTextEntry> OrderedTable() =>
            extractor.Table.OrderBy(e => e.Id.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal).ToList();

        private byte[] WriteHeader()
        {
            var header = new ScrTailBuilder();
            header.WriteUInt32(options.Version);
            header.WriteUInt32(0); // backpatched below, once the global section's length is known

            var globals = context.ByType("TVar").Where(v => BoolOf(v.Payload, "Global")).ToList();

            header.WriteInt32(globals.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var variable in globals)
            {
                RejectBadVariableName(variable, seen);
                header.WriteVar(ToScrVar(variable));
            }

            header.WriteWideString(EmitSection("Global", "GlobalCode"));

            byte[] bytes = header.ToArray();
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), (uint)bytes.Length);
            return bytes;
        }

        private void CollectDeclaredVariables()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var variable in context.ByType("TVar").Where(v => !BoolOf(v.Payload, "Global")))
            {
                RejectBadVariableName(variable, seen);
                locals.Add(ToScrVar(variable));
            }
        }

        private byte[] WriteLocalTable()
        {
            var table = new ScrTailBuilder();
            table.WriteInt32(locals.Count);
            foreach (var variable in locals)
            {
                table.WriteVar(variable);
            }

            return table.ToArray();
        }

        private byte[] WriteBody()
        {
            var tail = new ScrTailBuilder();

            WriteStars(tail);
            WritePlaces(tail);
            WriteItems(tail);
            WriteGroups(tail);
            WriteGroupLinks(tail);

            tail.WriteWideString(EmitSection("Init", "InitCode"));
            tail.WriteWideString(EmitSection("Turn", "TurnCode"));
            tail.WriteWideString(EmitSection("DialogBegin", "DialogBeginCode"));

            WriteStates(tail);
            WriteDialogs(tail);
            WriteDialogMessages(tail);
            WriteDialogAnswers(tail);

            return tail.ToArray();
        }

        private void WriteStars(ScrTailBuilder tail)
        {
            // A scalar, not a record count: the reference writes how many distinct constellations
            // the stars name, and the star records follow under their own count.
            var constellations = new HashSet<int>();
            foreach (var star in context.Stars)
            {
                int constellation = IntOf(star.Payload, "Constellation") - 1;
                if (constellation >= 0)
                {
                    constellations.Add(constellation);
                }
            }

            tail.WriteInt32(constellations.Count);
            tail.WriteInt32(context.Stars.Count);

            for (int i = 0; i < context.Stars.Count; i++)
            {
                var star = context.Stars[i];
                tail.WriteWideString(star.Name);
                Declare(star.Name, (uint)i);

                tail.WriteInt32(IntOf(star.Payload, "Constellation") - 1);
                tail.WriteBoolean(BoolOf(star.Payload, "NoKling"));
                tail.WriteBoolean(BoolOf(star.Payload, "NoComeKling"));

                WriteStarLinks(tail, star, i);
                WritePlanets(tail, star);
                WriteShips(tail, star);
            }
        }

        /// <summary>
        /// Writes each undirected star link once, from whichever end sits later in the
        /// priority-sorted star list. Writing it from both ends doubles the count and desynchronises
        /// the walk.
        ///
        /// Which end emits is easy to read backwards, so, from Form_Build.pas:786, inside the loop
        /// over star <c>i</c>: <c>if listar.IndexOf(ps2) &gt;= i then li.Delete(u)</c>. The link is
        /// <em>deleted</em> when the other star is at or after <c>i</c>, so only links to strictly
        /// earlier stars survive and the star holding them is the later of the two.
        /// </summary>
        private void WriteStarLinks(ScrTailBuilder tail, ScriptObject star, int index)
        {
            var links = new List<(int EndStar, ScriptLink Link)>();
            foreach (var link in document.Links)
            {
                if (link.Type != "TStarLink")
                {
                    continue;
                }

                int otherId =
                    link.Begin == star.Id ? link.End
                    : link.End == star.Id ? link.Begin
                    : -1;
                if (otherId < 0)
                {
                    continue;
                }

                var other = context.Stars.FirstOrDefault(s => s.Id == otherId);
                if (other is null)
                {
                    diagnostics.Add(Where(star) + $": star link to #{otherId}, which is not a star in this document");
                    continue;
                }

                int otherIndex = context.IndexOfStar(other);
                if (otherIndex < index)
                {
                    links.Add((otherIndex, link));
                }
            }

            tail.WriteInt32(links.Count);
            foreach (var (endStar, link) in links)
            {
                tail.WriteUInt32((uint)endStar);
                tail.WriteInt32(IntOf(link.Payload, "DistMin"));
                tail.WriteInt32(IntOf(link.Payload, "DistMax"));
                tail.WriteBoolean(BoolOf(link.Payload, "Hole"));
            }
        }

        private void WritePlanets(ScrTailBuilder tail, ScriptObject star)
        {
            var planets = context.RelatedTargets(star, "TPlanet");
            tail.WriteInt32(planets.Count);
            foreach (var planet in planets)
            {
                tail.WriteWideString(planet.Name);
                Declare(planet.Name, 0);

                tail.WriteUInt32((uint)IntOf(planet.Payload, "Race"));
                tail.WriteUInt32((uint)IntOf(planet.Payload, "Owner"));
                tail.WriteUInt32((uint)IntOf(planet.Payload, "Economy"));

                // "Goverment" is the corpus spelling; the correctly spelled key does not exist.
                tail.WriteUInt32((uint)IntOf(planet.Payload, "Goverment"));

                tail.WriteInt32(IntOf(planet.Payload, "RangeMin"));
                tail.WriteInt32(IntOf(planet.Payload, "RangeMax"));
                tail.WriteWideString(ReferencedName(planet, "Dialog"));
            }
        }

        private void WriteShips(ScrTailBuilder tail, ScriptObject star)
        {
            var ships = context.RelatedTargets(star, "TStarShip");
            tail.WriteInt32(ships.Count);
            foreach (var ship in ships)
            {
                // A ship carries no name field: it is addressed only through its star.
                tail.WriteInt32(IntOf(ship.Payload, "Count"));
                tail.WriteUInt32((uint)IntOf(ship.Payload, "Owner"));
                tail.WriteUInt32((uint)IntOf(ship.Payload, "Ship.Type"));
                tail.WriteBoolean(BoolOf(ship.Payload, "Player"));
                tail.WriteInt32(IntOf(ship.Payload, "SpeedMin"));
                tail.WriteInt32(IntOf(ship.Payload, "SpeedMax"));
                tail.WriteInt32(IntOf(ship.Payload, "Weapon"));
                tail.WriteInt32(IntOf(ship.Payload, "CargoHook"));
                tail.WriteInt32(IntOf(ship.Payload, "EmptySpace"));
                WriteStatuses(tail, ship);
                tail.WriteSingle(SingleOf(ship, "StrengthMin"));
                tail.WriteSingle(SingleOf(ship, "StrengthMax"));
                tail.WriteWideString(TextOf(ship.Payload, "Ruins"));
            }
        }

        private void WritePlaces(ScrTailBuilder tail)
        {
            var places = context.ByType("TPlace");
            tail.WriteInt32(places.Count);
            foreach (var place in places)
            {
                tail.WriteWideString(place.Name);
                Declare(place.Name, 0);

                var star = FirstOrNull(context.RelatedTargets(place, "TStar"));
                tail.WriteWideString(star?.Name ?? string.Empty);

                int type = IntOf(place.Payload, "Place.Type");
                tail.WriteUInt32((uint)type);

                if (type == 6)
                {
                    // Not an object pair: type 6 carries the two coordinates as the game reads them —
                    // a number, or the name of a variable holding one — spliced in verbatim.
                    tail.WriteWideString(Coordinate(place, "Obj1"));
                    tail.WriteWideString(Coordinate(place, "Obj2"));
                    tail.WriteInt32(IntOf(place.Payload, "Radius"));
                    continue;
                }

                if (type > 6)
                {
                    // The generic path below would be a guess, and ScrTailScanner refuses to guess
                    // here too: the emitted file would be one this build cannot read back. Refusing
                    // outright is the only honest answer.
                    throw new ResFormatException(
                        "scr",
                        0,
                        Where(place) + $": unknown place type {type}; refusing to guess which optional fields follow it"
                    );
                }

                if (type != 0)
                {
                    tail.WriteWideString(RequiredName(place, "Obj1"));
                }

                if (type == 0)
                {
                    tail.WriteSingle(SingleOf(place, "Angle"));
                }

                if (type is 0 or 3 or 5)
                {
                    tail.WriteSingle(SingleOf(place, "Dist"));
                }

                if (type != 2)
                {
                    tail.WriteInt32(IntOf(place.Payload, "Radius"));
                }

                if (type is 3 or 5)
                {
                    // A second angle, mutually exclusive with the type-0 one above.
                    tail.WriteSingle(SingleOf(place, "Angle"));
                }
            }
        }

        private void WriteItems(ScrTailBuilder tail)
        {
            var items = context.ByType("TItem");
            tail.WriteInt32(items.Count);
            foreach (var item in items)
            {
                tail.WriteWideString(item.Name);
                Declare(item.Name, 0);

                var container =
                    FirstOrNull(context.RelatedTargets(item, "TPlace"))
                    ?? FirstOrNull(context.RelatedTargets(item, "TGroup"))
                    ?? FirstOrNull(context.RelatedTargets(item, "TPlanet"));

                int kind = IntOf(item.Payload, "Class");
                if (container is null && kind != 5)
                {
                    diagnostics.Add(Where(item) + ": no place, group or planet holds it");
                }

                tail.WriteWideString(container?.Name ?? string.Empty);

                // "Class" and "Level" are the corpus keys; the reference's field names for the same
                // two slots are MainType and Lavel and do not appear in any source file.
                tail.WriteInt32(kind);
                tail.WriteInt32(IntOf(item.Payload, "Item.Type"));
                tail.WriteInt32(IntOf(item.Payload, "Size"));
                tail.WriteInt32(IntOf(item.Payload, "Level"));
                tail.WriteInt32(IntOf(item.Payload, "Radius"));
                tail.WriteInt32(IntOf(item.Payload, "Owner"));
                tail.WriteWideString(TextOf(item.Payload, "Useless"));
            }
        }

        private void WriteGroups(ScrTailBuilder tail)
        {
            tail.WriteInt32(context.Groups.Count);
            for (int i = 0; i < context.Groups.Count; i++)
            {
                var group = context.Groups[i];
                tail.WriteWideString(group.Name);
                Declare(group.Name, (uint)i);

                var planet = FirstOrNull(context.RelatedTargets(group, "TPlanet"));
                if (planet is null)
                {
                    diagnostics.Add(Where(group) + ": no planet is linked to it");
                }

                tail.WriteWideString(planet?.Name ?? string.Empty);

                var state = FirstOrNull(context.RelatedTargets(group, "TState"));
                if (state is null)
                {
                    diagnostics.Add(Where(group) + ": no state is linked to it");
                }

                tail.WriteInt32(state is null ? 0 : context.IndexOfState(state));

                tail.WriteUInt32((uint)IntOf(group.Payload, "Owner"));
                tail.WriteUInt32((uint)IntOf(group.Payload, "Group.Type"));
                tail.WriteInt32(IntOf(group.Payload, "CntShipMin"));
                tail.WriteInt32(IntOf(group.Payload, "CntShipMax"));
                tail.WriteInt32(IntOf(group.Payload, "SpeedMin"));
                tail.WriteInt32(IntOf(group.Payload, "SpeedMax"));
                tail.WriteInt32(IntOf(group.Payload, "Weapon"));
                tail.WriteInt32(IntOf(group.Payload, "CargoHook"));
                tail.WriteInt32(IntOf(group.Payload, "EmptySpace"));
                tail.WriteBoolean(BoolOf(group.Payload, "AddPlayer"));
                WriteStatuses(tail, group);
                tail.WriteInt32(IntOf(group.Payload, "DistSearch"));
                tail.WriteWideString(ReferencedName(group, "Dialog"));
                tail.WriteSingle(SingleOf(group, "StrengthMin"));
                tail.WriteSingle(SingleOf(group, "StrengthMax"));
                tail.WriteWideString(TextOf(group.Payload, "Ruins"));
            }
        }

        private void WriteGroupLinks(ScrTailBuilder tail)
        {
            var links = document.Links.Where(l => l.Type == "TGroupLink").ToList();
            tail.WriteInt32(links.Count);
            foreach (var link in links)
            {
                tail.WriteInt32(GroupIndex(link, link.Begin));
                tail.WriteInt32(GroupIndex(link, link.End));
                tail.WriteInt32(IntOf(link.Payload, "Rel1"));
                tail.WriteInt32(IntOf(link.Payload, "Rel2"));
                string owner = $"TGroupLink {link.Begin}->{link.End}";
                tail.WriteSingle(SingleOf(link.Payload, "WarWeightMin", owner));
                tail.WriteSingle(SingleOf(link.Payload, "WarWeightMax", owner));
            }
        }

        private void WriteStates(ScrTailBuilder tail)
        {
            tail.WriteInt32(context.States.Count);
            foreach (var state in context.States)
            {
                tail.WriteWideString(state.Name);

                int move = IntOf(state.Payload, "Move");
                tail.WriteUInt32((uint)move);

                // NONE and FREE carry no object; every other movement kind names its target.
                if (move is not (0 or 5))
                {
                    tail.WriteWideString(RequiredName(state, "MoveObj"));
                }

                WriteAttackList(tail, state);

                tail.WriteWideString(ReferencedName(state, "TakeItem"));
                tail.WriteBoolean(BoolOf(state.Payload, "TakeAllItem"));
                tail.WriteWideString(StateMessage(state, "OnTalk"));
                tail.WriteWideString(StateMessage(state, "OnActCode"));
                tail.WriteWideString(EtherCall(state));
                tail.WriteWideString(Finalized(emitter.EmitChildren(state, RecordLevel), "StateCode"));
            }
        }

        private void WriteAttackList(ScrTailBuilder tail, ScriptObject state)
        {
            var names = new List<string>();
            if (state.Payload.TryGetValue("Attack.Items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in items.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    foreach (var property in entry.EnumerateObject())
                    {
                        // An entry is a bag of fields, only the "Target.N" ones of which name a
                        // target, and TryGetInt32 throws rather than declining when the element is
                        // not a number at all.
                        if (!property.Name.StartsWith("Target.", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out int id))
                        {
                            diagnostics.Add(Where(state) + $": attack target '{property.Name}' is not an integer");
                            continue;
                        }

                        var target = document.FindById(id);
                        if (target is null)
                        {
                            diagnostics.Add(Where(state) + $": attack target #{id} is not in the document");
                            continue;
                        }

                        names.Add(target.Name);
                    }
                }
            }

            // The declared count is not used as the field: sources exist whose Attack.Count exceeds
            // the targets they actually list (26 states across the corpus), and writing a count the
            // names do not back desynchronises every record after it.
            int declared = IntOf(state.Payload, "Attack.Count");
            if (declared != names.Count)
            {
                diagnostics.Add(Where(state) + $": Attack.Count is {declared} but {names.Count} targets are listed");
            }

            tail.WriteInt32(names.Count);
            foreach (string name in names)
            {
                tail.WriteWideString(name);
            }
        }

        private void WriteDialogs(ScrTailBuilder tail)
        {
            tail.WriteInt32(context.Dialogs.Count);
            for (int i = 0; i < context.Dialogs.Count; i++)
            {
                var dialog = context.Dialogs[i];
                tail.WriteWideString(dialog.Name);
                Declare(dialog.Name, (uint)i);
                tail.WriteWideString(Finalized(emitter.EmitChildren(dialog, RecordLevel), "DialogCode"));
            }
        }

        private void WriteDialogMessages(ScrTailBuilder tail)
        {
            tail.WriteInt32(context.DialogMessages.Count);
            foreach (var message in context.DialogMessages)
            {
                tail.WriteWideString(message.Name);

                // The message's own text opens its span, and — unlike every line the emitter
                // produces — carries no terminator of its own. That is what leaves 8 corpus spans
                // ending in a bare ';': a message with no linked children is this line and nothing
                // else.
                // Msg.Args is set only for a message whose stored head kept a Format wrapper the inliner
                // could not fold: the text is one argument of that call, and the rest are code.
                string code = TextOf(message.Payload, "Msg.Code");
                string arguments = TextOf(message.Payload, "Msg.Args");
                string text = ScriptCodeEmitter.ToCodeText(TextOf(message.Payload, "Msg"));
                string head = RecordLevel + "DText(" + WrapMessage(text, arguments, code) + ");";
                tail.WriteWideString(Finalized(head + emitter.EmitChildren(message, RecordLevel), DialogMsgKind));
            }
        }

        private void WriteDialogAnswers(ScrTailBuilder tail)
        {
            tail.WriteInt32(context.DialogAnswers.Count);
            foreach (var answer in context.DialogAnswers)
            {
                // The record's command and the DAnswer line disagree in case on at least one corpus
                // script (Mod_RevElection stores Planet against a line reading 'planet~'), so the
                // payload may override the record's spelling. The line always uses Name.
                string command = TextOf(answer.Payload, "Command");
                tail.WriteWideString(command.Length > 0 ? command : answer.Name);

                // The answer line is a synthesized statement rather than a walked block, and the
                // stored field drops its terminator entirely.
                string span = BuildAnswerSpan(
                    answer.Name,
                    TextOf(answer.Payload, "Msg"),
                    RecordLevel,
                    TextOf(answer.Payload, "Msg.Args"),
                    TextOf(answer.Payload, "Msg.Code")
                );
                tail.WriteWideString(extractor.Extract(span.TrimEnd('\r', '\n')));

                tail.WriteWideString(Finalized(emitter.EmitChildren(answer, RecordLevel), "DialogAnswerCode"));
            }
        }

        private static void WriteStatuses(ScrTailBuilder tail, ScriptObject owner)
        {
            foreach (
                string key in new[]
                {
                    "StatusTraderMin",
                    "StatusTraderMax",
                    "StatusWarriorMin",
                    "StatusWarriorMax",
                    "StatusPirateMin",
                    "StatusPirateMax",
                }
            )
            {
                tail.WriteInt32(IntOf(owner.Payload, key));
            }
        }

        private string EmitSection(string codeType, string kind)
        {
            var roots = context.CodeRoots().Where(r => TextOf(r.Payload, "Code.Type") == codeType);
            return Finalized(emitter.EmitSection(roots), kind);
        }

        /// <summary>
        /// A code root whose "Code.Type" matches none of the four sections is emitted by nothing, and
        /// it takes its whole linked subtree with it. Losing authored code while every other verdict
        /// stays clean is indistinguishable from a correct compile, so the four sections are followed
        /// by a sweep for the roots none of them claimed.
        /// </summary>
        private void ReportUnsectionedCodeRoots()
        {
            foreach (var root in context.CodeRoots())
            {
                string codeType = TextOf(root.Payload, "Code.Type");
                if (Array.IndexOf(Sections, codeType) < 0)
                {
                    diagnostics.Add(
                        Where(root)
                            + $": Code.Type '{codeType}' names no section, so this root and everything linked from it is not emitted"
                    );
                }
            }
        }

        private string Finalized(string text, string kind) => extractor.Extract(FinalizeSpan(text, kind));

        /// <summary>
        /// The overloaded out/in-msg field: empty, a dialog to open, or a raw engine hook. The
        /// comparison against a dialog name is untrimmed and the value trimmed only on the way out,
        /// matching the reference; anything else is stored verbatim. 495 of the corpus's 547
        /// non-empty values are dialog names and the other 52 are hooks such as
        /// "[t_OnStep|]\r\nPlayerActCode();" — none is a DText call.
        /// </summary>
        private string StateMessage(ScriptObject state, string key)
        {
            string value = TextOf(state.Payload, key);
            if (value.Trim().Length == 0)
            {
                return string.Empty;
            }

            return dialogNames.Contains(value) ? value.Trim() : value;
        }

        private string EtherCall(ScriptObject state)
        {
            string message = TextOf(state.Payload, "EMsg");
            if (message.Trim().Length == 0)
            {
                return string.Empty;
            }

            // Empty in all 946 state records of the 308 shipped files and in all 864 source states,
            // so this branch has no oracle: it is a reconstruction from the reference, flagged so a
            // differential run reports it rather than trusting it.
            diagnostics.Add(Where(state) + ": EMsg is not empty; the emitted Ether call has no corpus precedent");

            string call =
                RecordLevel
                + "Ether("
                + IntOf(state.Payload, "EType").ToString(CultureInfo.InvariantCulture)
                + ",'"
                + TextOf(state.Payload, "EUnique")
                + "',\""
                + ScriptCodeEmitter.ToCodeText(message)
                + "\",CurShip);";
            return extractor.Extract(call);
        }

        private void Declare(string name, uint value) =>
            locals.Add(
                new ScrVar
                {
                    Name = name,
                    Type = ScrVarType.Dword,
                    Value = value,
                }
            );

        private int GroupIndex(ScriptLink link, int id)
        {
            var group = context.Groups.FirstOrDefault(g => g.Id == id);
            if (group is not null)
            {
                return context.IndexOfGroup(group);
            }

            diagnostics.Add($"TGroupLink {link.Begin}->{link.End}: #{id} is not a group in this document");
            return 0;
        }

        private void RejectBadVariableName(ScriptObject variable, HashSet<string> seen)
        {
            string name = variable.Name;
            if (name.Length == 0)
            {
                diagnostics.Add(Where(variable) + ": variable name is empty");
            }
            else if (name != name.Trim())
            {
                diagnostics.Add(Where(variable) + ": variable name has leading or trailing whitespace");
            }

            if (!seen.Add(name))
            {
                diagnostics.Add(Where(variable) + ": variable name is already declared");
            }
        }

        private ScrVar ToScrVar(ScriptObject variable)
        {
            string type = TextOf(variable.Payload, "Var.Type");
            string init = TextOf(variable.Payload, "Init");

            switch (type)
            {
                case "Int":
                    return new ScrVar
                    {
                        Name = variable.Name,
                        Type = ScrVarType.Integer,
                        Value = IntegerInit(variable, init),
                    };
                case "Dword":
                    return new ScrVar
                    {
                        Name = variable.Name,
                        Type = ScrVarType.Dword,
                        Value = (uint)IntegerInit(variable, init),
                    };
                case "Float":
                    return new ScrVar
                    {
                        Name = variable.Name,
                        Type = ScrVarType.Float,
                        Value = DoubleInit(variable, init),
                    };
                case "Str":
                    return new ScrVar
                    {
                        Name = variable.Name,
                        Type = ScrVarType.String,
                        Value = init,
                    };
                case "Array":
                    return new ScrVar
                    {
                        Name = variable.Name,
                        Type = ScrVarType.Array,
                        ArrayCount = ArrayInit(variable, init),
                        ArrayElements = DecodeArrayElements(TextOf(variable.Payload, "Array.Elements")),
                    };
                default:
                    if (type != "Unknown")
                    {
                        diagnostics.Add(Where(variable) + $": unknown variable type '{type}'");
                    }

                    return new ScrVar { Name = variable.Name, Type = ScrVarType.Unknown };
            }
        }

        /// <summary>
        /// The inverse of <c>ScriptDeriver.Encode</c>: <c>name:type:value</c> per element, joined by
        /// <c>;</c>. An absent or malformed value yields no elements, which reproduces the trivial
        /// placeholder every other corpus array writes rather than guessing at a shape.
        /// </summary>
        private static List<ScrArrayElement> DecodeArrayElements(string encoded)
        {
            if (encoded.Length == 0)
                return [];

            var elements = new List<ScrArrayElement>();
            foreach (string part in encoded.Split(';'))
            {
                int name = part.IndexOf(':', StringComparison.Ordinal);
                int type = name < 0 ? -1 : part.IndexOf(':', name + 1);
                if (
                    type < 0
                    || !int.TryParse(
                        part.AsSpan(name + 1, type - name - 1),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int tag
                    )
                    || !Enum.IsDefined(typeof(ScrVarType), (byte)tag)
                )
                {
                    return [];
                }

                elements.Add(new ScrArrayElement(part[..name], (ScrVarType)tag, part[(type + 1)..]));
            }

            return elements;
        }

        /// <summary>An array's Init holds its element count, and an absent or unparseable one means
        /// one element, not none: 92 corpus arrays declare "" and every one of them ships with a
        /// single placeholder element.</summary>
        private int ArrayInit(ScriptObject variable, string init)
        {
            if (!int.TryParse(init.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
            {
                return 1;
            }

            if (count < 0)
            {
                // ScrVarIo sizes the record as 4 + count * 3, so a negative count under-sizes the
                // buffer and the write runs off the end of it.
                diagnostics.Add(Where(variable) + $": array element count '{init}' is negative");
                return 1;
            }

            return count;
        }

        private int IntegerInit(ScriptObject variable, string init)
        {
            if (init.Trim().Length == 0)
            {
                return 0;
            }

            if (int.TryParse(init.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                return value;
            }

            diagnostics.Add(Where(variable) + $": Init '{init}' is not an integer");
            return 0;
        }

        private double DoubleInit(ScriptObject variable, string init)
        {
            if (init.Trim().Length == 0)
            {
                return 0d;
            }

            if (
                double.TryParse(init.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            )
            {
                return value;
            }

            diagnostics.Add(Where(variable) + $": Init '{init}' is not a number");
            return 0d;
        }

        /// <summary>Resolves a "#" reference the record may legally omit: -1 writes an empty string,
        /// and only a reference that names a missing object is a diagnostic.</summary>
        private string ReferencedName(ScriptObject owner, string key)
        {
            int id = IntOf(owner.Payload, key, -1);
            if (id < 0)
            {
                return string.Empty;
            }

            var target = document.FindById(id);
            if (target is not null)
            {
                return target.Name;
            }

            diagnostics.Add(Where(owner) + $": {key} references #{id}, which is not in the document");
            return string.Empty;
        }

        /// <summary>Resolves a "#" reference the record cannot do without. The placeholder still goes
        /// into the stream — a missing widestring would shift every field after it — but never
        /// without a diagnostic.</summary>
        private string RequiredName(ScriptObject owner, string key)
        {
            int id = IntOf(owner.Payload, key, -1);
            if (id < 0)
            {
                diagnostics.Add(Where(owner) + $": {key} is required here but is not set");
                return string.Empty;
            }

            return ReferencedName(owner, key);
        }

        /// <summary>
        /// A coordinate of a type-6 place: text, written as typed. A payload derived before the field
        /// was text holds the id of the variable it named, so a number that finds an object is still
        /// resolved to that object's name rather than emitted as a literal.
        /// </summary>
        private string Coordinate(ScriptObject owner, string key)
        {
            if (owner.Payload.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.Number)
                return RequiredName(owner, key);

            string text = TextOf(owner.Payload, key).Trim();
            if (text.Length == 0)
                diagnostics.Add(Where(owner) + $": {key} is required here but is not set");
            return text;
        }

        private float SingleOf(ScriptObject owner, string key) => SingleOf(owner.Payload, key, Where(owner));

        private float SingleOf(Dictionary<string, JsonElement> payload, string key, string owner)
        {
            if (!payload.TryGetValue(key, out var value))
            {
                return 0f;
            }

            if (value.ValueKind == JsonValueKind.Number)
            {
                return value.GetSingle();
            }

            string text = (value.ValueKind == JsonValueKind.String ? value.GetString() : null) ?? string.Empty;
            if (text.Trim().Length == 0)
            {
                return 0f;
            }

            // Both separators occur, sometimes in the same file: the corpus carries "0,5" beside
            // "0.200000002980232" for the same field.
            if (float.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
            {
                return parsed;
            }

            diagnostics.Add($"{owner}: {key} '{text}' is not a number");
            return 0f;
        }

        private static string Where(ScriptObject obj) => $"{obj.Type} '{obj.Name}' (#{obj.Id})";

        private static ScriptObject? FirstOrNull(IReadOnlyList<ScriptObject> list) => list.Count > 0 ? list[0] : null;

        private static string TextOf(Dictionary<string, JsonElement> payload, string key) =>
            payload.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;

        private static int IntOf(Dictionary<string, JsonElement> payload, string key, int fallback = 0) =>
            payload.TryGetValue(key, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
                ? number
                : fallback;

        private static bool BoolOf(Dictionary<string, JsonElement> payload, string key) =>
            payload.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.True;
    }
}
