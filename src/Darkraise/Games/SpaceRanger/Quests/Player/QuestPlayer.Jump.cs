using System.Collections.Immutable;
using Darkraise.Games.SpaceRanger.Quests.Formula;
using Darkraise.Games.SpaceRanger.Quests.Model;

namespace Darkraise.Games.SpaceRanger.Quests.Player;

public static partial class QuestPlayer
{
    /// <summary>Upstream <c>performJump</c>, without its wall-clock timestamp.</summary>
    public static QuestGameState Jump(QuestDocument doc, QuestGameState state, int jumpId)
    {
        var random = new AleaRandom(state.AleaState);
        var next = state with { PerformedJumps = state.PerformedJumps.Add(jumpId), SoundName = null };
        next = JumpInternal(doc, next, jumpId, random);
        return next with { AleaState = [.. random.ExportState()] };
    }

    /// <summary>The debug panel's edit: the value is clamped, and at a location the choices are evaluated again with it.
    /// No visit is counted, no change applies, no critical parameter fires, and the draws are not kept, so the random
    /// sequence of the run is untouched.</summary>
    public static QuestGameState WithParameter(QuestDocument doc, QuestGameState state, int slot, double value)
    {
        if (slot < 0 || slot >= doc.Parameters.Count || slot >= state.ParamValues.Length)
            throw new QuestPlayException($"Parameter {Id(slot + 1)} does not exist.");
        // NaN passes both clamp comparisons below and would then pass every condition test.
        if (!double.IsFinite(value))
            throw new QuestPlayException("A parameter value must be a finite number.");
        var p = doc.Parameters[slot];
        if (value > p.Max)
            value = p.Max;
        if (value < p.Min)
            value = p.Min;
        var edited = state with { ParamValues = state.ParamValues.SetItem(slot, value) };
        if (edited.Phase != QuestPhase.Location || FindLocation(doc, edited.LocationId) is not { } location)
            return edited;
        if (location.Type is QuestLocationType.Fail or QuestLocationType.Death or QuestLocationType.Success)
            return edited;
        return edited with { PossibleJumps = PossibleJumpsAt(doc, edited, new AleaRandom(edited.AleaState)) };
    }

    /// <summary>Upstream <c>validateWinningLog</c>: every jump must be on offer when taken, and the run must end won.</summary>
    public static bool ValidateWinningLog(QuestDocument doc, string seed, IReadOnlyList<int> jumps, QuestSubstitutes subs)
    {
        var state = Init(doc, seed);
        foreach (int id in jumps)
        {
            if (!View(doc, state, subs).Choices.Any(c => c.JumpId == id))
                return false;
            state = Jump(doc, state, id);
        }
        return View(doc, state, subs).Outcome == QuestOutcome.Won;
    }

    /// <summary>Upstream's performJumpInternal and calculateLocation call each other for automatic jumps, always as the
    /// last thing they do; the port runs that tail call as a loop, so a long chain cannot overflow the stack.</summary>
    private static QuestGameState JumpInternal(QuestDocument doc, QuestGameState state, int jumpId, IQuestRandom random)
    {
        for (int chain = 0; ; chain++)
        {
            if (chain > MaxAutoJumps)
                throw new QuestPlayException(
                    $"More than {MaxAutoJumps} automatic jumps in a row: the quest loops through locations with no text."
                );
            state = JumpStep(doc, state, jumpId, random, out int? autoJump);
            if (autoJump is not { } next)
                return state;
            jumpId = next;
        }
    }

    private static QuestGameState JumpStep(
        QuestDocument doc,
        QuestGameState state,
        int jumpId,
        IQuestRandom random,
        out int? autoJump
    )
    {
        autoJump = null;
        if (jumpId == JumpGoBackToShip)
            return state with { Phase = QuestPhase.ReturnedEnding };

        var media = FindJump(doc, jumpId);
        state = state with
        {
            ImageName = Or(media?.Image, state.ImageName),
            TrackName = SpecialTrack(Or(media?.Track, state.TrackName)),
            SoundName = Or(media?.Sound, state.SoundName),
        };

        switch (state.Phase)
        {
            case QuestPhase.Starting:
                return CalculateLocation(doc, state with { Phase = QuestPhase.Location }, random, out autoJump);
            case QuestPhase.Jump:
            {
                var last = LastJump(doc, state);
                return CalculateLocation(
                    doc,
                    state with
                    {
                        LocationId = last.ToLocationId,
                        Phase = QuestPhase.Location,
                    },
                    random,
                    out autoJump
                );
            }
            case QuestPhase.Location:
            {
                if (!state.PossibleJumps.Any(x => x.Id == jumpId))
                    throw new QuestPlayException($"Transition {Id(jumpId)} is not offered at Location {Id(state.LocationId)}.");
                var jump = FindJump(doc, jumpId) ?? throw new QuestPlayException($"No Transition {Id(jumpId)}.");
                state = state with { LastJumpId = jumpId };
                if (jump.DayPassed != 0)
                    state = state with { DaysPassed = state.DaysPassed + 1 };
                state = state with
                {
                    JumpedCount = state.JumpedCount.SetItem(jumpId, state.JumpedCount.GetValueOrDefault(jumpId) + 1),
                };
                (state, var crits) = ParamsUpdate(doc, state, random, jump.Changes, $"Transition {Id(jump.Id)}");
                var target =
                    FindLocation(doc, jump.ToLocationId) ?? throw new QuestPlayException($"No Location {Id(jump.ToLocationId)}.");
                if (string.IsNullOrEmpty(jump.Description))
                {
                    if (crits.Count > 0)
                    {
                        int crit = crits[0];
                        return CritMedia(
                            state with
                            {
                                Phase = QuestPhase.CritOnJump,
                                CritParamId = crit,
                            },
                            ChangeFor(jump.Changes, crit),
                            doc.Parameters[crit]
                        );
                    }
                    return CalculateLocation(
                        doc,
                        state with
                        {
                            LocationId = target.Id,
                            Phase = QuestPhase.Location,
                        },
                        random,
                        out autoJump
                    );
                }
                if (crits.Count > 0)
                    return state with { Phase = QuestPhase.JumpAndNextCrit, CritParamId = crits[0] };
                if (target.Type == QuestLocationType.Empty)
                    return CalculateLocation(
                        doc,
                        state with
                        {
                            LocationId = target.Id,
                            Phase = QuestPhase.Location,
                        },
                        random,
                        out autoJump
                    );
                return state with { Phase = QuestPhase.Jump };
            }
            case QuestPhase.JumpAndNextCrit:
            {
                state = state with { Phase = QuestPhase.CritOnJump };
                if (state.CritParamId is not { } crit)
                    return state;
                var last = state.LastJumpId is { } id ? FindJump(doc, id) : null;
                return CritMedia(state, last is null ? null : ChangeFor(last.Changes, crit), doc.Parameters[crit]);
            }
            case QuestPhase.CritOnLocation:
                return state with { Phase = QuestPhase.CritOnLocationLastMessage };
            default:
                throw new QuestPlayException($"No transition can be taken in phase {state.Phase}.");
        }
    }

    private static QuestGameState CritMedia(QuestGameState state, QuestParameterChange? change, QuestParameter p) =>
        state with
        {
            ImageName = Or(change?.Image, Or(p.Image, state.ImageName)),
            TrackName = SpecialTrack(Or(change?.Track, Or(p.Track, state.TrackName))),
            SoundName = Or(change?.Sound, Or(p.Sound, state.SoundName)),
        };

    private static (QuestGameState State, List<int> Crits) ParamsUpdate(
        QuestDocument doc,
        QuestGameState state,
        IQuestRandom random,
        List<QuestParameterChange> changes,
        string owner
    )
    {
        var crits = new List<int>();
        var oldValues = state.ParamValues;
        var newValues = state.ParamValues.ToBuilder();
        var show = state.ParamShow.ToBuilder();
        for (int i = 0; i < doc.Parameters.Count; i++)
        {
            var change = ChangeFor(changes, i);
            if (change?.ShowingType == QuestShowingType.Show)
                show[i] = true;
            else if (change?.ShowingType == QuestShowingType.Hide)
                show[i] = false;
            if (change is not null)
                switch (change.Kind)
                {
                    case QuestChangeKind.Value:
                        newValues[i] = change.Change;
                        break;
                    case QuestChangeKind.Percentage:
                        newValues[i] = QuestFormula.JsRound(oldValues[i] * (100 + change.Change) / 100);
                        break;
                    case QuestChangeKind.Formula:
                        if (!string.IsNullOrEmpty(change.Formula))
                            newValues[i] = PlayFormula.Calc(
                                change.Formula,
                                oldValues,
                                random,
                                $"{owner} change of [p{Id(i + 1)}]"
                            );
                        break;
                    default:
                        newValues[i] = oldValues[i] + change.Change;
                        break;
                }
            var p = doc.Parameters[i];
            if (newValues[i] > p.Max)
                newValues[i] = p.Max;
            if (newValues[i] < p.Min)
                newValues[i] = p.Min;
            if (
                newValues[i] != oldValues[i]
                && p.Type != QuestParameterType.Normal
                && (
                    (p.CritType == QuestCritType.Max && newValues[i] == p.Max)
                    || (p.CritType == QuestCritType.Min && newValues[i] == p.Min)
                )
            )
                crits.Add(i);
        }
        return (state with { ParamValues = newValues.ToImmutable(), ParamShow = show.ToImmutable() }, crits);
    }

    private static QuestGameState CalculateLocation(
        QuestDocument doc,
        QuestGameState state,
        IQuestRandom random,
        out int? autoJump
    )
    {
        autoJump = null;
        if (state.Phase != QuestPhase.Location)
            throw new QuestPlayException("Internal error: expecting the location phase.");
        int locationId = state.LocationId;
        // Upstream stores 0 on the first visit (its own comment wants 1); text rotation depends on it.
        state = state with
        {
            LocationVisitCount = state.LocationVisitCount.SetItem(
                locationId,
                state.LocationVisitCount.TryGetValue(locationId, out int visits) ? visits + 1 : 0
            ),
        };
        var location = FindLocation(doc, locationId) ?? throw new QuestPlayException($"No Location {Id(locationId)}.");

        int mediaId = ShowingTextId(location, state, random);
        var media = mediaId < location.Texts.Count ? location.Texts[mediaId] : null;
        state = state with
        {
            ImageName = Or(media?.Image, state.ImageName),
            TrackName = SpecialTrack(Or(media?.Track, state.TrackName)),
            SoundName = Or(media?.Sound, state.SoundName),
        };
        if (location.DayPassed != 0)
            state = state with { DaysPassed = state.DaysPassed + 1 };

        (state, var crits) = ParamsUpdate(doc, state, random, location.Changes, $"Location {Id(location.Id)}");
        bool oldTge = IsOldTge(doc.Header);
        state = state with { PossibleJumps = PossibleJumpsAt(doc, state, random) };

        foreach (int crit in crits)
        {
            var p = doc.Parameters[crit];
            bool failyWithChoices =
                (p.Type is QuestParameterType.Fail or QuestParameterType.Death) && state.PossibleJumps.Any(x => x.Active);
            if (oldTge && failyWithChoices)
                continue;
            var last = state.LastJumpId is { } lastId ? FindJump(doc, lastId) : null;
            // JavaScript's `lastJumpId && …`: a last jump with id 0 counts as none.
            bool lastHasDescription = state.LastJumpId is { } id && id != 0 && !string.IsNullOrEmpty(last?.Description);
            var phase =
                location.Type == QuestLocationType.Empty
                    ? (lastHasDescription ? QuestPhase.CritOnLocation : QuestPhase.CritOnLocationLastMessage)
                    : QuestPhase.CritOnLocation;
            state = CritMedia(state with { Phase = phase, CritParamId = crit }, ChangeFor(location.Changes, crit), p);
        }

        if (state.Phase == QuestPhase.Location && state.PossibleJumps.Length == 1)
        {
            var lone = state.PossibleJumps[0];
            var loneJump = FindJump(doc, lone.Id) ?? throw new QuestPlayException($"No Transition {Id(lone.Id)}.");
            var lastJump = state.LastJumpId is { } lastId ? FindJump(doc, lastId) : null;
            string own = TextAt(location, ShowingTextId(location, state, random));
            bool needAutoJump =
                lone.Active
                && string.IsNullOrEmpty(loneJump.Text)
                && (location.Type == QuestLocationType.Empty ? string.IsNullOrEmpty(lastJump?.Description) : own.Length == 0);
            if (needAutoJump)
                autoJump = loneJump.Id;
        }
        else if (state.Phase == QuestPhase.CritOnLocation)
        {
            var lastJump = state.LastJumpId is { } lastId ? FindJump(doc, lastId) : null;
            string own = TextAt(location, ShowingTextId(location, state, random));
            bool noText =
                location.Type == QuestLocationType.Empty ? string.IsNullOrEmpty(lastJump?.Description) : own.Length == 0;
            if (noText)
                state = state with { Phase = QuestPhase.CritOnLocationLastMessage };
        }
        return state;
    }

    /// <summary>The choices at the current location (the second half of upstream's <c>calculateLocation</c>): jumps whose
    /// target is not over its visit limit, sorted by showing order, tested, then one per question text.</summary>
    private static ImmutableArray<QuestPossibleJump> PossibleJumpsAt(QuestDocument doc, QuestGameState state, IQuestRandom random)
    {
        bool oldTge = IsOldTge(doc.Header);
        var all = doc.Jumps.Where(j => j.FromLocationId == state.LocationId && Passable(doc, state, j, oldTge)).ToList();
        var sorted = SortJumps(all, j => j.ShowingOrder, random);
        var possible = sorted.Select(j => (Jump: j, Active: IsActive(doc, state, j, random))).ToList();

        var grouped = new List<(QuestJump Jump, bool Active)>();
        var seenTexts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in possible)
        {
            string text = entry.Jump.Text ?? "";
            if (!seenTexts.Add(text))
                continue;
            var same = possible.Where(x => (x.Jump.Text ?? "") == text).ToList();
            if (same.Count == 1)
            {
                bool active = entry.Active;
                if (entry.Jump.Priority < 1 && active)
                    active = random.Next(1000) < entry.Jump.Priority * 1000;
                if (active || entry.Jump.AlwaysShow != 0)
                    grouped.Add((entry.Jump, active));
                continue;
            }
            var activeSame = same.Where(x => x.Active).ToList();
            if (activeSame.Count > 0)
            {
                double maxPriority = 0;
                foreach (var x in activeSame)
                    if (x.Jump.Priority > maxPriority)
                        maxPriority = x.Jump.Priority;
                var notTooLow = activeSame.Where(x => x.Jump.Priority * 100 >= maxPriority).ToList();
                double sum = 0;
                foreach (var x in notTooLow)
                    sum = x.Jump.Priority + sum;
                double rnd = random.Next(1000000) / 1000000 * sum;
                foreach (var x in notTooLow)
                {
                    if (x.Jump.Priority >= rnd || ReferenceEquals(x.Jump, notTooLow[^1].Jump))
                    {
                        grouped.Add(x);
                        break;
                    }
                    rnd -= x.Jump.Priority;
                }
            }
            else if (same.FirstOrDefault(x => x.Jump.AlwaysShow != 0) is { Jump: not null } shown)
                grouped.Add(shown);
        }
        var withText = grouped.Where(x => !string.IsNullOrEmpty(x.Jump.Text)).ToList();
        var chosen =
            withText.Count > 0 ? withText : grouped.Where(x => x.Active && string.IsNullOrEmpty(x.Jump.Text)).Take(1).ToList();
        return [.. chosen.Select(x => new QuestPossibleJump(x.Jump.Id, x.Active))];
    }

    private static bool Passable(QuestDocument doc, QuestGameState state, QuestJump jump, bool oldTge)
    {
        var to = FindLocation(doc, jump.ToLocationId);
        // A never-visited target has no count; upstream's `undefined + 1 >= n` is false, so it is entered.
        if (
            to is not null
            && to.MaxVisits != 0
            && state.LocationVisitCount.TryGetValue(jump.ToLocationId, out int visits)
            && visits + 1 >= to.MaxVisits
        )
            return false;
        if (!oldTge)
            return true;
        var fromTarget = doc.Jumps.Where(x => x.FromLocationId == jump.ToLocationId).ToList();
        if (fromTarget.Count == 0)
            return true;
        return !fromTarget.All(x =>
            x.JumpingCountLimit != 0 && state.JumpedCount.TryGetValue(x.Id, out int n) && n >= x.JumpingCountLimit
        );
    }

    private static bool IsActive(QuestDocument doc, QuestGameState state, QuestJump jump, IQuestRandom random)
    {
        for (int i = 0; i < doc.Parameters.Count; i++)
        {
            var p = doc.Parameters[i];
            if (p.Active == 0)
                continue;
            var condition = ConditionFor(jump.Conditions, i);
            double value = state.ParamValues[i];
            if (value > (condition?.MustTo ?? p.Max) || value < (condition?.MustFrom ?? p.Min))
                return false;
            if (condition is null)
                continue;
            if (condition.MustEqualValues.Count > 0)
            {
                bool equal = condition.MustEqualValues.Any(x => x == value);
                if (condition.MustEqualValuesEqual != 0 ? !equal : equal)
                    return false;
            }
            if (condition.MustModValues.Count > 0)
            {
                bool divisible = condition.MustModValues.Any(x => value % x == 0);
                if (condition.MustModValuesMod != 0 ? !divisible : divisible)
                    return false;
            }
        }
        if (
            !string.IsNullOrEmpty(jump.FormulaToPass)
            && PlayFormula.Calc(jump.FormulaToPass, state.ParamValues, random, $"Transition {Id(jump.Id)} pass formula") == 0
        )
            return false;
        return !(
            jump.JumpingCountLimit != 0
            && state.JumpedCount.TryGetValue(jump.Id, out int jumped)
            && jumped >= jump.JumpingCountLimit
        );
    }
}
