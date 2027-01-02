using System.Runtime.InteropServices;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Motion;

/// <summary>An event of an animation or a transition for the page to fire; the time is in seconds.</summary>
internal readonly record struct MotionEvent(
    HtmlElement Element,
    CssPseudoElement Pseudo,
    bool IsTransition,
    string Type,
    string Name,
    double Elapsed
);

/// <summary>What the style of an element or pseudo-element was cascaded from.</summary>
internal readonly record struct CascadeInput(
    MatchedRules Matched,
    DeclarationBlock? Hints,
    DeclarationBlock? Inline,
    ComputedStyle? Parent
);

/// <summary>An animation or a transition on the clock.</summary>
internal abstract class RunningMotion
{
    internal MotionTiming Timing { get; set; }

    // When its time was zero; NaN until the frame after it was made or set going, as browsers start them.
    internal double Start { get; set; } = double.NaN;

    // The time it starts with, and where it was paused, NaN while it runs.
    internal double Lag { get; set; }

    // How fast its time goes; only a script changes it.
    internal double Rate { get; set; } = 1;
    internal double Held { get; set; } = double.NaN;

    // The last phase and iteration the page was told of.
    internal MotionPhase Phase { get; set; }
    internal double Iteration { get; set; }

    internal bool IsPaused => !double.IsNaN(Held);

    internal double TimeAt(double now) =>
        IsPaused ? Held
        : double.IsNaN(Start) || Rate == 0 ? Lag
        : (now - Start) * Rate;

    // Its time goes on from the lag as of now.
    internal void SetGoing(double now) => Start = Rate == 0 ? double.NaN : now - Lag / Rate;
}

internal sealed class RunningAnimation(string name, CssKeyframes keyframes) : RunningMotion
{
    internal string Name { get; } = name;

    internal CssKeyframes Keyframes { get; set; } = keyframes;

    internal CssValue? Easing { get; set; }

    // That of the whole way, which a script can give beside those between the frames.
    internal CssValue? WholeEasing { get; set; }

    internal MotionComposite Composite { get; set; }

    // The element's style with each frame's declarations, for the frames around the last times; dropped past a few.
    internal Dictionary<int, ComputedStyle> FrameStyles { get; } = [];
}

/// <param name="property">The longhand.</param>
/// <param name="to">The computed value it ends at, which a later style is compared with.</param>
internal sealed class RunningTransition(CssProperty property, CssValue to) : RunningMotion
{
    internal CssProperty Property { get; } = property;

    internal CssValue To { get; } = to;

    // Both ends with their colours resolved.
    internal required CssValue From { get; init; }
    internal required CssValue Target { get; init; }

    internal required CssValue? Easing { get; init; }

    // CSS Transitions 1 §3.1: where a way back would end at, and the part of its duration this one took.
    internal required CssValue ReversingStart { get; init; }
    internal double Shortening { get; init; } = 1;
}

/// <summary>The animations and transitions of one element or pseudo-element.</summary>
internal sealed class MovingElement(HtmlElement element, CssPseudoElement pseudo)
{
    internal HtmlElement Element { get; } = element;
    internal CssPseudoElement Pseudo { get; } = pseudo;
    internal List<RunningAnimation> Animations { get; set; } = [];
    internal List<RunningTransition> Transitions { get; } = [];

    // The animations of scripts, in the order they were made; they stay while the element has no box.
    internal List<RunningAnimation> Scripted { get; } = [];

    // What its style is without them, and what that was made from.
    internal ComputedStyle? Basis { get; set; }
    internal CascadeInput Input { get; set; }
}

/// <summary>
/// The CSS animations and transitions of a document (CSS Animations 1, CSS Transitions 1): which run, how far each is at
/// the time of the last frame, and the events they raise. <see cref="StyleEngine"/> asks for the values they set when it
/// styles an element, and the page moves the clock with <c>Tick</c>.
/// </summary>
internal sealed partial class StyleMotion
{
    // The animations and transitions a page has at once; the ones past it are not run, and their end shows.
    internal const int MaxRunning = 2048;

    // Changes back and forth inside one script raise events without end.
    private const int MaxEvents = 4 * MaxRunning;

    private const int MaxFrameStyles = 8;

    internal const double FrameTime = 1000.0 / 60;

    private readonly Dictionary<HtmlElement, List<MovingElement>> _elements = new(ReferenceEqualityComparer.Instance);
    private List<MotionEvent> _events = [];
    private int _count;

    // The time of the last frame in milliseconds.
    internal double Now { get; private set; }

    // Off until a page shows its first frame: what its sheets change while they are read is no change to a reader.
    internal bool StartsTransitions { get; set; }

    // False shows the end of each animation and transition at once: only those that a script paused show another time.
    internal bool RunsClock { get; init; } = true;

    internal int Count => _count;

    internal IEnumerable<MovingElement> Elements => _elements.Values.SelectMany(list => list);

    internal MovingElement? Find(HtmlElement element, CssPseudoElement pseudo) =>
        _elements.TryGetValue(element, out List<MovingElement>? list) ? list.Find(moving => moving.Pseudo == pseudo) : null;

    internal List<MotionEvent> TakeEvents()
    {
        List<MotionEvent> events = _events;
        _events = [];
        _heldEvents = 0;
        return events;
    }

    // When the page has to move the clock next; null when nothing moves.
    internal double? NextFrame
    {
        get
        {
            if (_events.Count > 0)
                return Now;
            if (!RunsClock)
                return null;
            double next = double.PositiveInfinity;
            foreach (MovingElement moving in Elements)
            {
                foreach (RunningAnimation animation in moving.Animations)
                    next = Math.Min(next, Next(animation));
                foreach (RunningAnimation animation in moving.Scripted)
                    next = Math.Min(next, Next(animation));
                foreach (RunningTransition transition in moving.Transitions)
                    next = Math.Min(next, Next(transition));
            }
            return double.IsInfinity(next) ? null : next;
        }
    }

    private double Next(RunningMotion motion)
    {
        if (motion.Phase == MotionPhase.New || !motion.IsPaused && motion.Rate != 0 && double.IsNaN(motion.Start))
            return Now;
        if (motion.IsPaused || motion.Rate == 0)
            return double.PositiveInfinity;
        MotionTiming timing = motion.Timing;
        bool isForwards = motion.Rate > 0;
        if (motion.Phase == MotionPhase.Before)
            return isForwards ? motion.Start + timing.Delay / motion.Rate : double.PositiveInfinity;
        if (motion.Phase == MotionPhase.After && timing.PhaseAt(motion.TimeAt(Now)) == MotionPhase.After)
            return isForwards ? double.PositiveInfinity : motion.Start + (timing.Delay + timing.ActiveDuration) / motion.Rate;
        return Now + FrameTime;
    }

    // Moves the clock: starts what waited for a frame, raises the events of what came to another phase or iteration, and
    // names the elements whose styles move.
    internal void Tick(double now, HashSet<HtmlElement> moved)
    {
        Now = now;
        foreach (MovingElement moving in Elements)
        {
            bool moves = false;
            foreach (RunningAnimation animation in moving.Animations)
                moves |= Tick(moving, animation, "animation", animation.Name);
            foreach (RunningTransition transition in moving.Transitions)
                moves |= Tick(moving, transition, "transition", transition.Property.Name);
            foreach (RunningAnimation animation in moving.Scripted)
                moves |= Tick(moving, animation, "", "");
            if (moves)
                moved.Add(moving.Element);
        }
    }

    private bool Tick(MovingElement moving, RunningMotion motion, string kind, string name)
    {
        if (!motion.IsPaused && double.IsNaN(motion.Start))
            motion.SetGoing(Now);
        double time = motion.TimeAt(Now);
        MotionTiming timing = motion.Timing;
        MotionPhase before = motion.Phase;
        MotionPhase phase = timing.PhaseAt(time);
        motion.Phase = phase;
        // The page tells of those of scripts itself.
        if (kind.Length == 0)
            return phase != before || phase == MotionPhase.Active && !motion.IsPaused;
        double iteration = phase == MotionPhase.Active ? timing.IterationAt(time) : 0;
        if (kind == "transition" && before == MotionPhase.New)
            Raise(moving, kind + "run", name, Math.Clamp(-timing.Delay, 0, timing.ActiveDuration));
        if (before < MotionPhase.Active && phase >= MotionPhase.Active)
            Raise(moving, kind + "start", name, Math.Clamp(-timing.Delay, 0, timing.ActiveDuration));
        // Its style gave one that ended more time.
        else if (before == MotionPhase.After && phase == MotionPhase.Active)
            Raise(moving, "animationstart", name, timing.ActiveDuration);
        else if (phase == MotionPhase.Active && iteration > motion.Iteration)
            Raise(moving, "animationiteration", name, iteration * timing.Duration);
        if (before != MotionPhase.After && phase == MotionPhase.After)
            Raise(moving, kind + "end", name, timing.ActiveDuration);
        motion.Iteration = iteration;
        return phase != before || phase == MotionPhase.Active && !motion.IsPaused;
    }

    private void Raise(MovingElement moving, string type, string name, double elapsed)
    {
        if (_events.Count < MaxEvents)
            _events.Add(
                new MotionEvent(
                    moving.Element,
                    moving.Pseudo,
                    type.StartsWith("transition", StringComparison.Ordinal),
                    type,
                    name,
                    elapsed / 1000
                )
            );
    }

    internal MovingElement Moving(HtmlElement element, CssPseudoElement pseudo)
    {
        if (Find(element, pseudo) is { } known)
            return known;
        var moving = new MovingElement(element, pseudo);
        (CollectionsMarshal.GetValueRefOrAddDefault(_elements, element, out _) ??= []).Add(moving);
        return moving;
    }

    // Lets go of an element none of whose styles move any more.
    internal void Settle(MovingElement moving)
    {
        if (moving.Animations.Count > 0 || moving.Transitions.Count > 0 || moving.Scripted.Count > 0)
            return;
        if (_elements.TryGetValue(moving.Element, out List<MovingElement>? list) && list.Remove(moving) && list.Count == 0)
            _elements.Remove(moving.Element);
    }

    // The element is not shown any more, or is gone.
    internal void Cancel(HtmlElement element)
    {
        if (!_elements.TryGetValue(element, out List<MovingElement>? list))
            return;
        foreach (MovingElement moving in list.ToArray())
        {
            CancelAnimations(moving);
            CancelTransitions(moving);
            moving.Basis = null;
            moving.Input = default;
            Settle(moving);
        }
    }

    // A script's animation has an effect from now on; false when the page has as many as it may.
    internal bool Add(HtmlElement element, CssPseudoElement pseudo, RunningAnimation animation)
    {
        if (_count >= MaxRunning)
            return false;
        _count++;
        Moving(element, pseudo).Scripted.Add(animation);
        return true;
    }

    internal void Remove(HtmlElement element, CssPseudoElement pseudo, RunningAnimation animation)
    {
        if (Find(element, pseudo) is { } moving && moving.Scripted.Remove(animation))
            _count--;
    }

    // The animations of scripts go on in another one.
    internal void TakeScripted(StyleMotion other)
    {
        foreach (MovingElement from in other.Elements)
        foreach (RunningAnimation animation in from.Scripted)
            Add(from.Element, from.Pseudo, animation);
    }

    internal bool HasScripted => Elements.Any(moving => moving.Scripted.Count > 0);

    internal void CancelAnimations(MovingElement moving)
    {
        foreach (RunningAnimation animation in moving.Animations)
            Ended(moving, animation, "animationcancel", animation.Name);
        moving.Animations = [];
    }

    private void CancelTransitions(MovingElement moving)
    {
        foreach (RunningTransition transition in moving.Transitions)
            Ended(moving, transition, "transitioncancel", transition.Property.Name);
        moving.Transitions.Clear();
    }

    private void Ended(MovingElement moving, RunningMotion motion, string cancel, string name)
    {
        _count--;
        if (motion.Phase is MotionPhase.Before or MotionPhase.Active)
            Raise(moving, cancel, name, Math.Clamp(motion.TimeAt(Now) - motion.Timing.Delay, 0, motion.Timing.ActiveDuration));
    }

    // Brings an element's animations in line with its style: one of a name it had goes on, with the timing it has now.
    internal void SetAnimations(
        MovingElement moving,
        ComputedStyle style,
        IReadOnlyDictionary<string, CssKeyframes> keyframes,
        ISelectorMeter? meter
    )
    {
        List<RunningAnimation> old = moving.Animations;
        var next = new List<RunningAnimation>();
        IReadOnlyList<CssValue> names = Items(style.Get(MotionProperties.AnimationName));
        for (int i = 0; i < names.Count; i++)
        {
            meter?.Step(1 + old.Count / 16);
            if (names[i] is not CssCustomIdent { Name: var name } || !keyframes.TryGetValue(name, out CssKeyframes? frames))
                continue;
            int at = old.FindIndex(animation => animation.Name == name);
            RunningAnimation animation;
            if (at >= 0)
            {
                animation = old[at];
                old.RemoveAt(at);
                if (!ReferenceEquals(animation.Keyframes, frames))
                {
                    animation.Keyframes = frames;
                    animation.FrameStyles.Clear();
                }
            }
            else if (_count < MaxRunning)
            {
                _count++;
                animation = new RunningAnimation(name, frames);
            }
            else
                continue;
            string direction = Keyword(style, MotionProperties.AnimationDirection, i);
            string fill = Keyword(style, MotionProperties.AnimationFillMode, i);
            animation.Timing = new MotionTiming(
                Math.Max(0, Milliseconds(style, MotionProperties.AnimationDuration, i)),
                Milliseconds(style, MotionProperties.AnimationDelay, i),
                At(style, MotionProperties.AnimationIterationCount, i) is CssNumeric count
                    ? IterationsOf(count.Resolve(default, 0))
                    : double.PositiveInfinity,
                Reversed: direction is "reverse" or "alternate-reverse",
                Alternates: direction is "alternate" or "alternate-reverse",
                FillsBackwards: fill is "backwards" or "both",
                FillsForwards: fill is "forwards" or "both"
            );
            animation.Easing = At(style, MotionProperties.AnimationTimingFunction, i);
            bool paused = Keyword(style, MotionProperties.AnimationPlayState, i) == "paused";
            if (paused && !animation.IsPaused)
                animation.Held = animation.TimeAt(Now);
            else if (!paused && animation.IsPaused)
                (animation.Lag, animation.Start, animation.Held) = (animation.Held, double.NaN, double.NaN);
            next.Add(animation);
        }
        moving.Animations = old;
        CancelAnimations(moving);
        moving.Animations = next;
    }

    // The values the animations of an element set at the time of the last frame, the later ones over the earlier (Web
    // Animations §5.4).
    internal Dictionary<CssProperty, MotionValue>? AnimatedValues(
        MovingElement moving,
        ComputedStyle basis,
        Func<DeclarationBlock, ComputedStyle> styleWith,
        ISelectorMeter? meter
    )
    {
        Dictionary<CssProperty, MotionValue>? values = null;
        var between = new ValueInterpolation(meter);
        foreach (RunningAnimation animation in moving.Animations.Concat(moving.Scripted))
        {
            meter?.Step(1);
            double time = RunsClock || animation.IsPaused ? animation.TimeAt(Now) : double.PositiveInfinity;
            if (animation.Timing.ProgressAt(time) is not { } progress)
                continue;
            if (animation.WholeEasing is { } whole)
                progress = EasingFunction.Ease(whole, progress, animation.Timing.IsBeforeStart(time));
            CssKeyframes keyframes = animation.Keyframes;
            values ??= [];
            foreach ((CssProperty property, int[] frames) in keyframes.TracksOf(basis.Flow, meter))
            {
                meter?.Step(1 + frames.Length / 16);
                // The frames around the time; one that is missing at an end is what the property has without this animation.
                int next = 0;
                while (next < frames.Length && keyframes.Frames[frames[next]].Offset <= progress)
                    next++;
                if (next == frames.Length && frames.Length > 1 && keyframes.Frames[frames[^1]].Offset >= 1)
                    next--;
                // An easing can lead to before the first one.
                else if (next == 0 && frames.Length > 1 && keyframes.Frames[frames[0]].Offset <= 0)
                    next++;
                int from = next > 0 ? frames[next - 1] : -1;
                int to = next < frames.Length ? frames[next] : -1;
                double start = from >= 0 ? keyframes.Frames[from].Offset : 0;
                double end = to >= 0 ? keyframes.Frames[to].Offset : 1;
                MotionValue underlying = values.TryGetValue(property, out MotionValue set)
                    ? set
                    : new MotionValue(basis.Get(property), basis);
                MotionValue Of(int frame)
                {
                    if (frame < 0)
                        return underlying;
                    if (!animation.FrameStyles.TryGetValue(frame, out ComputedStyle? style))
                    {
                        if (animation.FrameStyles.Count >= MaxFrameStyles)
                            animation.FrameStyles.Clear();
                        animation.FrameStyles[frame] = style = styleWith(keyframes.Frames[frame].Block);
                    }
                    var own = new MotionValue(style.Get(property), style);
                    MotionComposite composite = keyframes.Composites?[frame] ?? animation.Composite;
                    return composite != MotionComposite.Replace && between.Sum(property, underlying, own, composite) is { } sum
                        ? own with
                        {
                            Value = sum,
                        }
                        : own;
                }
                if (end <= start)
                {
                    values[property] = Of(from);
                    continue;
                }
                CssValue? easing = (from >= 0 ? keyframes.Easings[from] : null) ?? animation.Easing;
                double part = EasingFunction.Ease(
                    easing,
                    (progress - start) / (end - start),
                    animation.Timing.IsBeforeStart(time)
                );
                MotionValue left = Of(from);
                MotionValue right = Of(to);
                values[property] =
                    between.At(property, left, right, part) is { } value ? left with { Value = value }
                    : part < 0.5 ? left
                    : right;
            }
        }
        return values;
    }

    // CSS Transitions 1 §3: compares an element's style with the one it had, and starts, keeps, turns or ends a transition
    // for each longhand. The style it had is the one shown, with what ran then.
    internal void SetTransitions(
        MovingElement moving,
        ComputedStyle before,
        ComputedStyle after,
        IReadOnlyDictionary<CssProperty, MotionValue>? animated,
        ISelectorMeter? meter
    )
    {
        IReadOnlyList<CssValue> names = Items(after.Get(MotionProperties.TransitionProperty));
        List<RunningTransition> transitions = moving.Transitions;
        var between = new ValueInterpolation(meter);
        meter?.Step(CssProperties.Longhands.Length / 16);
        HashSet<CssProperty>? ended = null;
        for (int i = transitions.Count - 1; i >= 0; i--)
        {
            RunningTransition running = transitions[i];
            int entry = EntryOf(running.Property);
            bool stands = StyleDifference.Same(running.To, after.Get(running.Property), meter);
            if (entry >= 0 && stands && running.Phase != MotionPhase.After)
                continue;
            transitions.RemoveAt(i);
            Ended(moving, running, "transitioncancel", running.Property.Name);
            // One that ended on this frame left the style shown a little before its end.
            if (stands && running.Phase == MotionPhase.After)
                (ended ??= []).Add(running.Property);
            if (entry >= 0 && !stands)
                Start(running.Property, entry, running);
        }
        foreach (CssProperty property in CssProperties.Longhands)
        {
            CssValue now = after.Get(property);
            if (ReferenceEquals(before.Get(property), now) || !MotionProperties.IsAnimatable(property))
                continue;
            if (animated?.ContainsKey(property) == true || ended?.Contains(property) == true)
                continue;
            if (transitions.Exists(running => running.Property == property))
                continue;
            if (!StyleDifference.Same(before.Get(property), now, meter) && EntryOf(property) is >= 0 and var entry)
                Start(property, entry, null);
        }

        // The last of the names that takes in the property.
        int EntryOf(CssProperty property)
        {
            meter?.Step(1 + names.Count / 4);
            for (int i = names.Count - 1; i >= 0; i--)
                if (
                    names[i] is CssKeyword { Name: "all" }
                    || names[i] is CssCustomIdent { Name: var name }
                        && CssProperties.Find(name) is { } named
                        && named.Longhands.Any(longhand => longhand.In(after.Flow) == property)
                )
                    return i;
            return -1;
        }

        void Start(CssProperty property, int entry, RunningTransition? running)
        {
            var from = new MotionValue(before.Get(property), before);
            var to = new MotionValue(after.Get(property), after);
            if (running is { Phase: MotionPhase.After })
                from = new MotionValue(running.Target, after);
            if (StyleDifference.Same(from.Value, to.Value, meter) || _count >= MaxRunning)
                return;
            double duration = Math.Max(0, Milliseconds(after, MotionProperties.TransitionDuration, entry));
            double delay = Milliseconds(after, MotionProperties.TransitionDelay, entry);
            if (duration + delay <= 0)
                return;
            CssValue? start = between.At(property, from, to, 0);
            CssValue? end = start is null ? null : between.At(property, from, to, 1);
            if (start is null || end is null)
            {
                if (Keyword(after, MotionProperties.TransitionBehavior, entry) != "allow-discrete")
                    return;
                (start, end) = (from.Value, to.Value);
            }
            double shortening = 1;
            CssValue reversing = from.Value;
            if (
                running is not null
                && running.Phase != MotionPhase.After
                && StyleDifference.Same(running.ReversingStart, to.Value, meter)
            )
            {
                double done = running.Timing.ProgressAt(running.TimeAt(Now)) ?? 1;
                shortening = Math.Clamp(
                    Math.Abs(EasingFunction.Ease(running.Easing, done) * running.Shortening + 1 - running.Shortening),
                    0,
                    1
                );
                duration *= shortening;
                delay = delay < 0 ? delay * shortening : delay;
                reversing = running.To;
            }
            _count++;
            // By name, as Chrome orders their events.
            int place = transitions.FindIndex(other => string.CompareOrdinal(other.Property.Name, property.Name) > 0);
            transitions.Insert(
                place < 0 ? transitions.Count : place,
                new RunningTransition(property, to.Value)
                {
                    From = start,
                    Target = end,
                    Easing = At(after, MotionProperties.TransitionTimingFunction, entry),
                    ReversingStart = reversing,
                    Shortening = shortening,
                    Timing = new MotionTiming(duration, delay, FillsBackwards: true),
                }
            );
        }
    }

    // The values of the transitions that run; those that ended go.
    internal Dictionary<CssProperty, MotionValue>? TransitionValues(
        MovingElement moving,
        ComputedStyle style,
        ISelectorMeter? meter
    )
    {
        Dictionary<CssProperty, MotionValue>? values = null;
        var between = new ValueInterpolation(meter);
        for (int i = moving.Transitions.Count - 1; i >= 0; i--)
        {
            meter?.Step(1);
            RunningTransition transition = moving.Transitions[i];
            if (transition.Timing.ProgressAt(transition.TimeAt(Now)) is not { } progress)
            {
                moving.Transitions.RemoveAt(i);
                _count--;
                continue;
            }
            double part = EasingFunction.Ease(
                transition.Easing,
                progress,
                transition.Timing.IsBeforeStart(transition.TimeAt(Now))
            );
            var from = new MotionValue(transition.From, style);
            var to = new MotionValue(transition.Target, style);
            (values ??= [])[transition.Property] =
                between.At(transition.Property, from, to, part) is { } value ? @from with { Value = value }
                : part < 0.5 ? from
                : to;
        }
        return values;
    }

    private static IReadOnlyList<CssValue> Items(CssValue value) =>
        value is CssValueList { Separator: CssSeparator.Comma } list ? list.Items : [value];

    private static CssValue At(ComputedStyle style, CssProperty property, int index) =>
        Items(style.Get(property)) is var items ? items[index % items.Count] : null!;

    private static string Keyword(ComputedStyle style, CssProperty property, int index) =>
        (At(style, property, index) as CssKeyword)?.Name ?? "";

    private static double Milliseconds(ComputedStyle style, CssProperty property, int index) =>
        At(style, property, index) is CssNumeric time ? Milliseconds(time) : 0;

    private static double IterationsOf(double count) => double.IsNaN(count) ? 0 : Math.Max(0, count);

    private static double Milliseconds(CssNumeric time)
    {
        double value = time is CssNumericLiteral literal
            ? CssUnits.Canonical(literal.Value, literal.Unit).Value
            : time.Resolve(default, 0);
        return double.IsNaN(value) ? 0 : Math.Clamp(value, -1e9, 1e9) * 1000;
    }

    // Whether a style has a transition that takes any time.
    internal static bool HasTransition(ComputedStyle style) =>
        IsAnyAboveZero(style.Get(MotionProperties.TransitionDuration))
        || IsAnyAboveZero(style.Get(MotionProperties.TransitionDelay));

    private static bool IsAnyAboveZero(CssValue value) =>
        value is CssValueList list ? list.Items.Any(IsAnyAboveZero) : value is CssNumeric time && Milliseconds(time) > 0;
}

/// <summary>The longhands of animations and transitions.</summary>
internal static class MotionProperties
{
    internal static readonly CssProperty AnimationName = CssProperties.Find("animation-name")!;
    internal static readonly CssProperty AnimationDuration = CssProperties.Find("animation-duration")!;
    internal static readonly CssProperty AnimationTimingFunction = CssProperties.Find("animation-timing-function")!;
    internal static readonly CssProperty AnimationDelay = CssProperties.Find("animation-delay")!;
    internal static readonly CssProperty AnimationIterationCount = CssProperties.Find("animation-iteration-count")!;
    internal static readonly CssProperty AnimationDirection = CssProperties.Find("animation-direction")!;
    internal static readonly CssProperty AnimationFillMode = CssProperties.Find("animation-fill-mode")!;
    internal static readonly CssProperty AnimationPlayState = CssProperties.Find("animation-play-state")!;
    internal static readonly CssProperty TransitionProperty = CssProperties.Find("transition-property")!;
    internal static readonly CssProperty TransitionDuration = CssProperties.Find("transition-duration")!;
    internal static readonly CssProperty TransitionTimingFunction = CssProperties.Find("transition-timing-function")!;
    internal static readonly CssProperty TransitionDelay = CssProperties.Find("transition-delay")!;
    internal static readonly CssProperty TransitionBehavior = CssProperties.Find("transition-behavior")!;

    internal static bool IsAnimatable(CssProperty property) =>
        !property.Name.StartsWith("transition-", StringComparison.Ordinal)
        && !property.Name.StartsWith("animation-", StringComparison.Ordinal)
        && !FlowProperties.Contains(property);
}
