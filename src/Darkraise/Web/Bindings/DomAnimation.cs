using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Motion;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>A frame of an animation that a script made.</summary>
internal sealed class AnimationFrame
{
    public double? Offset { get; set; }

    // Not a number until it has its place.
    public double Computed { get; set; } = double.NaN;

    public string EasingText { get; set; } = "linear";

    // Null is linear.
    public CssValue? Easing { get; set; }

    // Null is that of the effect.
    public MotionComposite? Composite { get; set; }

    public List<CascadeDeclaration> Declarations { get; } = [];

    public List<(PropertyKey Key, string Text)> Written { get; } = [];

    // About what its declarations take.
    public long Bytes { get; set; }
}

/// <summary>The timing of an effect as scripts give it, in milliseconds; a duration of null is auto.</summary>
internal readonly record struct EffectTiming(
    double Delay,
    double EndDelay,
    double? Duration,
    double IterationStart,
    double Iterations,
    string Direction,
    string Fill,
    string Easing,
    CssValue? Curve
);

/// <summary>An <c>AnimationEffect</c>: what an animation sets, and in what time.</summary>
internal sealed class DomKeyframeEffect : JsObject
{
    public DomKeyframeEffect(JsObject prototype)
        : base(prototype) => Heap.Allocate(Heap.ObjectBytes);

    public DomKeyframeEffect(JsObject prototype, DomKeyframeEffect source)
        : this(prototype)
    {
        (Target, Pseudo, Composite, Frames, Given, Timing) = (
            source.Target,
            source.Pseudo,
            source.Composite,
            source.Frames,
            source.Given,
            source.Timing
        );
        Keyframes = source.Keyframes;
    }

    public HtmlElement? Target { get; set; }

    public CssPseudoElement Pseudo { get; set; }

    public MotionComposite Composite { get; set; }

    public List<AnimationFrame> Frames { get; private set; } = [];

    public CssKeyframes Keyframes { get; private set; } = new("", [], []);

    public EffectTiming Given { get; private set; } = new(0, 0, null, 0, 1, "normal", "auto", "linear", null);

    public MotionTiming Timing { get; private set; } = new(0, 0);

    public DomAnimation? Animation { get; set; }

    public double End => Math.Max(0, Given.Delay + Timing.ActiveDuration + Given.EndDelay);

    public double? ProgressAt(double time) =>
        Timing.ProgressAt(time) is { } progress
            ? Given.Curve is { } curve
                ? EasingFunction.Ease(curve, progress, Timing.IsBeforeStart(time))
                : progress
            : null;

    public void Set(EffectTiming given)
    {
        Given = given;
        Timing = new MotionTiming(
            given.Duration ?? 0,
            given.Delay,
            given.Iterations,
            given.Direction is "reverse" or "alternate-reverse",
            given.Direction is "alternate" or "alternate-reverse",
            given.Fill is "backwards" or "both",
            given.Fill is "forwards" or "both",
            given.IterationStart
        );
    }

    public void SetFrames(List<AnimationFrame> frames)
    {
        Frames = frames;
        Keyframes = new CssKeyframes(
            "",
            [.. frames.Select(frame => (frame.Computed, new DeclarationBlock(frame.Declarations)))],
            [.. frames.Select(frame => frame.Easing ?? Linear)]
        )
        {
            Composites = frames.Exists(static frame => frame.Composite is not null)
                ? [.. frames.Select(static frame => frame.Composite)]
                : null,
        };
    }

    internal static readonly CssValue Linear = CssGrammar.Keyword(
        new CssValueReader(CssDeclarationParser.Components("linear")),
        "linear"
    )!;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Animation);
        if (Target is not null)
            DomBindings.TraceTree(tracer, Target);
        foreach (AnimationFrame frame in Frames)
            tracer.Add(Heap.ObjectBytes + frame.Bytes);
        tracer.Add(Keyframes.TrackBytes);
        tracer.VisitReference(Given.Easing);
    }
}

/// <summary>An <c>Animation</c> of a script (Web Animations §4.4 and §6.4) on the page's clock.</summary>
internal sealed class DomAnimation : ListenerTarget
{
    private enum Waiting : byte
    {
        None,
        Play,
        Pause,
    }

    private readonly DomBindings _dom;
    private Waiting _waiting;
    private double? _hold;
    private bool _hasEnded;

    // What the style engine shows, while the animation sets anything.
    private RunningAnimation? _shown;

    public DomAnimation(JsObject prototype, DomBindings dom, DomKeyframeEffect? effect)
        : base(prototype)
    {
        Heap.Allocate(Heap.ObjectBytes);
        _dom = dom;
        Ready = Settled();
        Finished = new JsPromise(dom.Realm.PromisePrototype);
        if (effect is not null)
            SetEffect(effect);
    }

    public string Id { get; set; } = "";

    public DomKeyframeEffect? Effect { get; private set; }

    public JsPromise Ready { get; private set; }

    public JsPromise Finished { get; private set; }

    public string ReplaceState { get; private set; } = "active";

    // When its time was zero on the page's clock.
    public double? Start { get; private set; }

    public double Rate { get; private set; } = 1;

    // Whether the page holds it, with or without a script that does.
    public bool IsKept { get; set; }

    public bool IsPending => _waiting != Waiting.None;

    public double End => Effect?.End ?? 0;

    public double? Current => _hold ?? (Start is { } start && Rate != 0 ? (_dom.AnimationTime - start) * Rate : null);

    public string PlayState =>
        Current is not { } at
            ? IsPending
                ? "running"
                : "idle"
            : _waiting == Waiting.Pause || Start is null && _waiting != Waiting.Play
                ? "paused"
                : Rate > 0 && at >= End || Rate < 0 && at <= 0
                    ? "finished"
                    : "running";

    // It sets something now or will on its way (§4.5.5).
    public bool IsRelevant =>
        ReplaceState != "removed"
        && Current is { } at
        && Effect is { } effect
        && (
            effect.Timing.ProgressAt(at) is not null
            || effect.Timing.PhaseAt(at) == (Rate < 0 ? MotionPhase.After : MotionPhase.Before)
        );

    private bool Fills => Current is { } at && Effect?.Timing.ProgressAt(at) is not null;

    // When it has to be looked at next.
    public double Due =>
        IsPending ? _dom.AnimationTime
        : PlayState != "running" || Start is not { } start ? double.PositiveInfinity
        : Rate > 0 ? start + End / Rate
        : start;

    private JsPromise Settled()
    {
        var promise = new JsPromise(_dom.Realm.PromisePrototype);
        _dom.Realm.ResolvePromise(promise, AsValue());
        return promise;
    }

    public void SetEffect(DomKeyframeEffect? effect)
    {
        if (ReferenceEquals(Effect, effect))
            return;
        TakeOff();
        if (Effect is { } old)
            old.Animation = null;
        effect?.Animation?.SetEffect(null);
        Effect = effect;
        if (effect is not null)
            effect.Animation = this;
        Changed();
    }

    // Its effect is another one, or says something else.
    public void Changed()
    {
        TakeOff();
        Update(seeks: false);
    }

    public void Play() => Play("play");

    private void Play(string method)
    {
        double? at = Current;
        bool wasPausing = _waiting == Waiting.Pause;
        double? hold = _hold;
        if (Rate >= 0 && (at is null or < 0 || at >= End))
            hold = 0;
        else if (Rate < 0 && (at is null or <= 0 || at > End))
            hold = double.IsInfinity(End)
                ? throw _dom.Realm.DomException(
                    "InvalidStateError",
                    $"Failed to execute '{method}' on 'Animation': Cannot play reversed Animation with infinite target effect end."
                )
                : End;
        else if (Rate == 0 && at is null)
            hold = 0;
        if (hold is null && !wasPausing)
            return;
        _hold = hold ?? at;
        Start = null;
        Wait(Waiting.Play);
    }

    public void Pause()
    {
        if (_waiting == Waiting.Pause || PlayState == "paused")
            return;
        if (Current is null)
            _hold =
                Rate >= 0 ? 0
                : double.IsInfinity(End)
                    ? throw _dom.Realm.DomException(
                        "InvalidStateError",
                        "Failed to execute 'pause' on 'Animation': Cannot play reversed Animation with infinite target effect end."
                    )
                : End;
        Wait(Waiting.Pause);
    }

    private void Wait(Waiting kind)
    {
        if (!IsPending)
            Ready = new JsPromise(_dom.Realm.PromisePrototype);
        _waiting = kind;
        if (ReplaceState == "removed")
            ReplaceState = "active";
        Update(seeks: false);
    }

    private void SettleReady()
    {
        if (!IsPending)
            return;
        _waiting = Waiting.None;
        _dom.Realm.ResolvePromise(Ready, AsValue());
    }

    public void Finish()
    {
        if (Rate == 0 || Rate > 0 && double.IsInfinity(End))
            throw _dom.Realm.DomException(
                "InvalidStateError",
                "Failed to execute 'finish' on 'Animation': Cannot finish Animation with "
                    + (Rate == 0 ? "a playbackRate of 0." : "an infinite target effect end.")
            );
        double limit = Rate > 0 ? End : 0;
        _hold = limit;
        Start = _dom.AnimationTime - limit / Rate;
        SettleReady();
        Update(seeks: true);
    }

    public void Cancel()
    {
        if (PlayState != "idle")
        {
            JsValue reason = _dom.Realm.NewDomException(
                _dom.Realm.DomExceptionPrototype,
                "AbortError",
                "The user aborted a request."
            );
            if (IsPending)
            {
                _waiting = Waiting.None;
                Refuse(Ready, reason);
                Ready = Settled();
            }
            if (!_hasEnded)
                Refuse(Finished, reason);
            Finished = new JsPromise(_dom.Realm.PromisePrototype);
            _hasEnded = false;
            _dom.TellAnimation(this, "cancel", null);
        }
        _hold = Start = null;
        Update(seeks: false);
    }

    // Nobody has to look at it: that the script itself ended it is no fault.
    private void Refuse(JsPromise promise, JsValue reason)
    {
        promise.IsHandled = true;
        _dom.Realm.RejectPromise(promise, reason);
    }

    public void Reverse()
    {
        double rate = Rate;
        SetRate(-rate);
        try
        {
            Play("reverse");
        }
        catch (JsException)
        {
            SetRate(rate);
            throw;
        }
    }

    public void Persist()
    {
        if (ReplaceState == "active")
            ReplaceState = "persisted";
    }

    public void CommitStyles()
    {
        if (Effect is not { Target: { } target, Pseudo: CssPseudoElement.None } effect)
            return;
        StyleFlow flow = _dom.Page.StyleOf(target, null)?.Flow ?? default;
        _dom.Commit(target, effect.Keyframes.TracksOf(flow, DomBindings.Meter).Select(track => track.Property));
    }

    public void SetRate(double rate)
    {
        double? at = Current;
        Rate = rate;
        if (at is not null)
            Seek(at);
    }

    public void Seek(double? to)
    {
        if (to is not { } at)
        {
            if (Current is not null)
                throw JsException.Type(
                    "Failed to set the 'currentTime' property on 'Animation': currentTime may not be changed from resolved to unresolved"
                );
            return;
        }
        if (_hold is not null || Start is null || Rate == 0)
            _hold = at;
        else
            Start = _dom.AnimationTime - at / Rate;
        if (_waiting == Waiting.Pause)
        {
            (_hold, Start) = (at, null);
            SettleReady();
        }
        Update(seeks: true);
    }

    public void SetStart(double? to)
    {
        double? at = Current;
        Start = to;
        if (to is null)
            _hold = at;
        else if (Rate != 0)
            _hold = null;
        SettleReady();
        Update(seeks: true);
    }

    // The page's clock has come to another frame.
    public void Move()
    {
        if (_waiting == Waiting.Play)
        {
            if (Start is null && _hold is { } from)
            {
                Start = Rate == 0 ? _dom.AnimationTime : _dom.AnimationTime - from / Rate;
                if (Rate != 0)
                    _hold = null;
            }
            SettleReady();
        }
        else if (_waiting == Waiting.Pause)
        {
            (_hold, Start) = (Current, null);
            SettleReady();
        }
        else if (PlayState != "finished" || _hasEnded)
            return;
        Update(seeks: false);
    }

    private void Update(bool seeks)
    {
        if (Start is { } start && !IsPending && Rate != 0)
        {
            double? at = seeks ? (_dom.AnimationTime - start) * Rate : Current;
            if (Rate > 0 && at >= End)
                _hold = seeks ? at : End;
            else if (Rate < 0 && at <= 0)
                _hold = seeks ? at : 0;
            else
            {
                if (seeks && _hold is { } held)
                    Start = _dom.AnimationTime - held / Rate;
                _hold = null;
            }
        }
        bool ends = PlayState == "finished" && !IsPending;
        if (ends && !_hasEnded)
        {
            _hasEnded = true;
            _dom.Realm.ResolvePromise(Finished, AsValue());
            _dom.TellAnimation(this, "finish", Current);
        }
        else if (!ends && _hasEnded)
        {
            _hasEnded = false;
            Finished = new JsPromise(_dom.Realm.PromisePrototype);
        }
        Show();
        if (ends && Fills)
            _dom.Replace(this);
    }

    public bool IsCoveredBy(DomAnimation later)
    {
        if (
            ReplaceState != "active"
            || !_hasEnded
            || _shown is null
            || later._shown is null
            || Effect is not { Target: { } target } effect
            || later.Effect is not { } over
            || !ReferenceEquals(over.Target, target)
            || over.Pseudo != effect.Pseudo
        )
            return false;
        StyleFlow flow = _dom.Page.Styles.StyleOf(target)?.Flow ?? default;
        IReadOnlyList<(CssProperty Property, int[] Frames)> covered = effect.Keyframes.TracksOf(flow, DomBindings.Meter);
        IReadOnlyList<(CssProperty Property, int[] Frames)> covering = over.Keyframes.TracksOf(flow, DomBindings.Meter);
        Heap.Step(covered.Count * covering.Count);
        return covered.All(track => covering.Any(other => other.Property == track.Property));
    }

    public void Remove()
    {
        ReplaceState = "removed";
        TakeOff();
        _dom.Keep(this, false);
        _dom.TellAnimation(this, "remove", Current);
    }

    private void Show()
    {
        bool isShown = IsRelevant;
        _dom.Keep(this, isShown || PlayState == "running");
        if (!isShown || Effect is not { Target: { } target } effect || effect.Keyframes.Frames.Count == 0)
        {
            TakeOff();
            return;
        }
        bool isNew = _shown is null;
        _shown ??= new RunningAnimation("", effect.Keyframes) { Easing = DomKeyframeEffect.Linear };
        _shown.Keyframes = effect.Keyframes;
        _shown.Timing = effect.Timing;
        _shown.Composite = effect.Composite;
        _shown.WholeEasing = effect.Given.Curve;
        _shown.Rate = Rate;
        _shown.Held = _hold ?? double.NaN;
        _shown.Start = Start ?? double.NaN;
        if (!isNew)
            _dom.Page.Styles.AnimationChanged(target, effect.Pseudo, _shown, ends: false);
        else if (!_dom.Page.Styles.Animate(target, effect.Pseudo, _shown))
            _shown = null;
    }

    public void TakeOff()
    {
        if (_shown is null || Effect is not { Target: { } target } effect)
            return;
        _dom.Page.Styles.AnimationChanged(target, effect.Pseudo, _shown, ends: true);
        _shown = null;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Heap.ObjectBytes);
        tracer.VisitReference(Id);
        tracer.Visit(Effect);
        tracer.Visit(Ready);
        tracer.Visit(Finished);
    }
}
