using System.Collections.Immutable;
using System.Globalization;
using Darkraise.Games.SpaceRanger.Quests.Formula;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

namespace Darkraise.Games.SpaceRanger.Quests.Player;

/// <summary>Port of upstream <c>src/lib/qmplayer/funcs.ts</c> at the commit UPSTREAM.md pins: pure functions over an
/// immutable <see cref="QuestGameState"/>. JavaScript semantics are kept where upstream relies on them; each is listed
/// in UPSTREAM.md. Change and condition entries resolve per slot: the last entry for a slot wins, an entry naming no
/// slot is ignored, and a slot with no entry is a zero units change and a [min..max] condition, as upstream's dense
/// arrays are.</summary>
public static partial class QuestPlayer
{
    public const int JumpIAgree = -1;
    public const int JumpNext = -2;
    public const int JumpGoBackToShip = -3;
    public const int DaysToPassQuest = 35;

    /// <summary>A chain of automatic jumps through textless locations can loop forever; .NET cannot catch the stack
    /// overflow that follows, so a chain stops here.</summary>
    public const int MaxAutoJumps = 1000;

    private const uint HeaderQm2 = 0x423A35D2u;
    private const uint HeaderQm3 = 0x423A35D3u;
    private const uint HeaderQm4 = 0x423A35D4u;
    private const string TrackResetDefaultMusic = "Quest";

    public static bool IsOldTge(uint header) => header is HeaderQm2 or HeaderQm3 or HeaderQm4 or QmmHeaders.V7OldTge;

    public static QuestGameState Init(QuestDocument doc, string seed)
    {
        var random = new AleaRandom(seed);
        var start =
            doc.Locations.FirstOrDefault(l => l.Type == QuestLocationType.Start)
            ?? throw new QuestPlayException("The quest has no start location.");
        var values = new double[doc.Parameters.Count];
        for (int i = 0; i < values.Length; i++)
        {
            var p = doc.Parameters[i];
            string where = $"Parameter {(i + 1).ToString(CultureInfo.InvariantCulture)} starting value";
            if (p.Active == 0)
                values[i] = 0;
            else if (p.IsMoney != 0)
                values[i] = PlayFormula.Calc(
                    $"[{(p.Max > 2000 ? 2000 : p.Max).ToString(CultureInfo.InvariantCulture)}]",
                    [],
                    random,
                    where
                );
            else
                values[i] = PlayFormula.Calc(ReplaceFirstH(p.Starting ?? ""), [], random, where);
        }
        return new QuestGameState
        {
            Phase = QuestPhase.Starting,
            LocationId = start.Id,
            ParamValues = [.. values],
            ParamShow = [.. Enumerable.Repeat(true, values.Length)],
            AleaState = [.. random.ExportState()],
            AleaSeed = seed,
        };
    }

    public static QuestView View(QuestDocument doc, QuestGameState state, QuestSubstitutes subs)
    {
        // A copy of the random state: what View draws only affects how this state reads, never the next state.
        var random = new AleaRandom(state.AleaState);
        // Upstream evaluates text, then parameter lines, then choices, all from this one copy; the order is the draw order.
        string Text(string? text, int? diamond = null) => Replace(text, doc, state, subs, diamond, random);
        List<string> Lines() => ParamsState(doc, state, subs, random);
        string? track = SpecialTrack(state.TrackName);
        switch (state.Phase)
        {
            case QuestPhase.Starting:
                return new QuestView(
                    Text(doc.TaskText),
                    [],
                    [new QuestChoice(subs.IAgree, JumpIAgree, true)],
                    QuestOutcome.Running,
                    null,
                    null,
                    null
                );
            case QuestPhase.Jump:
            {
                var jump = LastJump(doc, state);
                string text = Text(jump.Description);
                return new QuestView(
                    text,
                    Lines(),
                    [new QuestChoice(subs.Next, JumpNext, true)],
                    QuestOutcome.Running,
                    state.ImageName,
                    track,
                    state.SoundName
                );
            }
            case QuestPhase.Location:
            case QuestPhase.CritOnLocation:
            {
                var location =
                    FindLocation(doc, state.LocationId) ?? throw new QuestPlayException($"No Location {Id(state.LocationId)}.");
                string own = TextAt(location, ShowingTextId(location, state, random));
                var lastJump = state.LastJumpId is { } lastId ? FindJump(doc, lastId) : null;
                string shown =
                    location.Type == QuestLocationType.Empty && !string.IsNullOrEmpty(lastJump?.Description)
                        ? lastJump!.Description!
                        : own;
                string text = Text(shown);
                var lines = Lines();
                IReadOnlyList<QuestChoice> choices;
                if (state.Phase == QuestPhase.CritOnLocation)
                    choices = [new QuestChoice(subs.Next, JumpNext, true)];
                else if (location.Type is QuestLocationType.Fail or QuestLocationType.Death)
                    choices = [];
                else if (location.Type == QuestLocationType.Success)
                    choices = [new QuestChoice(subs.GoBackToShip, JumpGoBackToShip, true)];
                else
                    choices =
                    [
                        .. state.PossibleJumps.Select(x =>
                        {
                            var jump =
                                FindJump(doc, x.Id)
                                ?? throw new QuestPlayException($"No Transition {Id(x.Id)} among the offered choices.");
                            string choice = Text(jump.Text);
                            return new QuestChoice(choice.Length > 0 ? choice : subs.Next, x.Id, x.Active);
                        }),
                    ];
                var outcome = location.Type switch
                {
                    QuestLocationType.Death => QuestOutcome.Dead,
                    QuestLocationType.Fail => QuestOutcome.Failed,
                    _ => QuestOutcome.Running,
                };
                return new QuestView(text, lines, choices, outcome, state.ImageName, track, state.SoundName);
            }
            case QuestPhase.CritOnJump:
            case QuestPhase.CritOnLocationLastMessage:
            {
                int crit = state.CritParamId ?? throw new QuestPlayException("No critical parameter in a critical phase.");
                var changes =
                    state.Phase == QuestPhase.CritOnJump
                        ? LastJump(doc, state).Changes
                        : (
                            FindLocation(doc, state.LocationId)
                            ?? throw new QuestPlayException($"No Location {Id(state.LocationId)}.")
                        ).Changes;
                var p = doc.Parameters[crit];
                string text = Text(Or(ChangeFor(changes, crit)?.CritText, p.CritText ?? ""));
                var lines = Lines();
                bool success = p.Type == QuestParameterType.Success;
                IReadOnlyList<QuestChoice> choices = success ? [new QuestChoice(subs.GoBackToShip, JumpGoBackToShip, true)] : [];
                var outcome =
                    success ? QuestOutcome.Running
                    : p.Type == QuestParameterType.Fail ? QuestOutcome.Failed
                    : QuestOutcome.Dead;
                return new QuestView(text, lines, choices, outcome, state.ImageName, track, state.SoundName);
            }
            case QuestPhase.JumpAndNextCrit:
            {
                var jump = LastJump(doc, state);
                string text = Text(jump.Description);
                return new QuestView(
                    text,
                    Lines(),
                    [new QuestChoice(subs.Next, JumpNext, true)],
                    QuestOutcome.Running,
                    state.ImageName,
                    track,
                    state.SoundName
                );
            }
            case QuestPhase.ReturnedEnding:
                return new QuestView(Text(doc.SuccessText), [], [], QuestOutcome.Won, null, null, null);
            default:
                throw new QuestPlayException($"Unknown phase {state.Phase}.");
        }
    }

    /// <summary>Upstream <c>_sortJumps</c>: a selection sort by showing order that breaks ties with the seeded random, so
    /// the order is unstable but the same for a seed.</summary>
    public static List<T> SortJumps<T>(IReadOnlyList<T> input, Func<T, int> showingOrder, IQuestRandom random)
    {
        var output = input.ToList();
        for (int i = 0; i < output.Count; i++)
        {
            int? minimum = null;
            var minimumIndexes = new List<int>();
            for (int ii = i; ii < output.Count; ii++)
            {
                int order = showingOrder(output[ii]);
                if (minimum is null || order < minimum)
                {
                    minimum = order;
                    minimumIndexes = [ii];
                }
                else if (order == minimum)
                    minimumIndexes.Add(ii);
            }
            int pick = minimumIndexes.Count == 1 ? minimumIndexes[0] : minimumIndexes[(int)random.Next(minimumIndexes.Count)];
            (output[i], output[pick]) = (output[pick], output[i]);
        }
        return output;
    }

    internal static QuestJump? FindJump(QuestDocument doc, int id) => doc.Jumps.FirstOrDefault(j => j.Id == id);

    internal static QuestLocation? FindLocation(QuestDocument doc, int id) => doc.Locations.FirstOrDefault(l => l.Id == id);

    internal static QuestParameterChange? ChangeFor(List<QuestParameterChange> changes, int slot)
    {
        for (int i = changes.Count - 1; i >= 0; i--)
            if (changes[i].ParameterNumber == slot + 1)
                return changes[i];
        return null;
    }

    internal static QuestJumpCondition? ConditionFor(List<QuestJumpCondition> conditions, int slot)
    {
        for (int i = conditions.Count - 1; i >= 0; i--)
            if (conditions[i].ParameterNumber == slot + 1)
                return conditions[i];
        return null;
    }

    /// <summary>JavaScript's <c>a || b</c> on strings: an empty string counts as absent.</summary>
    internal static string? Or(string? a, string? b) => string.IsNullOrEmpty(a) ? b : a;

    internal static string? SpecialTrack(string? track) => track == TrackResetDefaultMusic ? null : track;

    internal static string TextAt(QuestLocation location, int index) =>
        index >= 0 && index < location.Texts.Count ? location.Texts[index].Text ?? "" : "";

    /// <summary>Upstream <c>calculateLocationShowingTextId</c>, including its fallbacks to text 0.</summary>
    internal static int ShowingTextId(QuestLocation location, QuestGameState state, IQuestRandom random)
    {
        var withText = new List<int>();
        for (int i = 0; i < location.Texts.Count; i++)
            if (!string.IsNullOrEmpty(location.Texts[i].Text))
                withText.Add(i);
        if (location.IsTextByFormula != 0)
        {
            if (!string.IsNullOrEmpty(location.TextSelectFormula))
            {
                double id =
                    PlayFormula.Calc(
                        location.TextSelectFormula,
                        state.ParamValues,
                        random,
                        $"Location {Id(location.Id)} text select formula"
                    ) - 1;
                return
                    id >= 0
                    && id < location.Texts.Count
                    && id == Math.Floor(id)
                    && !string.IsNullOrEmpty(location.Texts[(int)id].Text)
                    ? (int)id
                    : 0;
            }
            int pick = (int)random.Next(withText.Count);
            return pick < withText.Count ? withText[pick] : 0;
        }
        if (withText.Count == 0 || !state.LocationVisitCount.TryGetValue(location.Id, out int visits))
            return 0;
        return withText[visits % withText.Count];
    }

    internal static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static QuestJump LastJump(QuestDocument doc, QuestGameState state) =>
        (state.LastJumpId is { } id ? FindJump(doc, id) : null)
        ?? throw new QuestPlayException($"No last transition {state.LastJumpId?.ToString(CultureInfo.InvariantCulture) ?? "-"}.");

    private static string ReplaceFirstH(string starting)
    {
        int h = starting.IndexOf('h', StringComparison.Ordinal);
        return h < 0 ? starting : string.Concat(starting.AsSpan(0, h), "..", starting.AsSpan(h + 1));
    }

    /// <summary>A failure inside a text is re-thrown naming where the text is shown, so the author can find the
    /// formula.</summary>
    private static string Replace(
        string? text,
        QuestDocument doc,
        QuestGameState state,
        QuestSubstitutes subs,
        int? diamond,
        IQuestRandom random
    )
    {
        try
        {
            return QuestSubstitution.Substitute(
                text ?? "",
                PlayerValues(state, subs),
                state.ParamValues,
                doc.Parameters,
                random,
                diamond
            );
        }
        catch (QuestPlayException ex)
        {
            string where = state.Phase switch
            {
                QuestPhase.Starting => "The quest's task text",
                QuestPhase.ReturnedEnding => "The quest's success text",
                _ => $"A text shown at Location {Id(state.LocationId)}",
            };
            throw new QuestPlayException($"{where}: {ex.Message}", ex);
        }
    }

    private static Dictionary<string, string> PlayerValues(QuestGameState state, QuestSubstitutes subs) =>
        new()
        {
            ["Ranger"] = subs.Ranger,
            ["Player"] = subs.Player,
            ["FromPlanet"] = subs.FromPlanet,
            ["FromStar"] = subs.FromStar,
            ["ToPlanet"] = subs.ToPlanet,
            ["ToStar"] = subs.ToStar,
            ["Money"] = subs.Money,
            ["Date"] = subs.DateText ?? SrDate(DaysToPassQuest, subs),
            ["Day"] = Id(DaysToPassQuest - state.DaysPassed),
            ["CurDate"] = SrDate(state.DaysPassed, subs),
        };

    /// <summary>Upstream <c>SRDateToString</c>: day, month name, and the calendar year plus 1000.</summary>
    private static string SrDate(int days, QuestSubstitutes subs)
    {
        var date = subs.StartDate.AddDays(days);
        return $"{Id(date.Day)} {subs.Months[date.Month - 1]} {Id(date.Year + 1000)}";
    }

    private static List<string> ParamsState(QuestDocument doc, QuestGameState state, QuestSubstitutes subs, IQuestRandom random)
    {
        var lines = new List<string>();
        for (int i = 0; i < doc.Parameters.Count && i < state.ParamValues.Length; i++)
        {
            var p = doc.Parameters[i];
            if (!state.ParamShow[i] || p.Active == 0)
                continue;
            double value = state.ParamValues[i];
            if (value == 0 && p.ShowWhenZero == 0)
                continue;
            foreach (var range in p.Ranges)
                if (value >= range.From && value <= range.To)
                {
                    lines.Add(Replace(range.Text, doc, state, subs, i, random));
                    break;
                }
        }
        return lines;
    }
}
