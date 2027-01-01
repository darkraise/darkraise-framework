using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Motion;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Web Animations: what element.animate starts. The style engine shows them; their times, promises and events are kept here,
// so that a page that shows no motion still hears of their end.
internal sealed partial class DomBindings
{
    private readonly List<DomAnimation> _animations = [];
    private JsObject _animationPrototype = null!;
    private JsObject _effectPrototype = null!;
    private JsObject _documentTimeline = null!;

    // The time of the last frame, in milliseconds of the page's clock.
    internal double AnimationTime { get; private set; }

    private double AnimationOrigin => _origin.TotalMilliseconds;

    private void AddAnimations(JsObject elements, JsObject documents)
    {
        AnimationTime = Page.Now.TotalMilliseconds;
        AddTimeline(documents);
        AddEffects();
        AddAnimationObjects();
        Method(
            elements,
            "animate",
            1,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 1, "animate", "Element");
                DomBindings dom = Of(realm);
                JsValue options = Argument(arguments, 1);
                DomKeyframeEffect effect = dom.MakeEffect(dom._effectPrototype, element, arguments[0], options, "animate");
                var animation = new DomAnimation(dom._animationPrototype, dom, effect);
                if (options.ObjectOrNull?.Get("id") is { IsUndefined: false } id)
                    animation.Id = Text(realm, id);
                animation.Play();
                return animation.AsValue();
            }
        );
        Method(
            elements,
            "getAnimations",
            0,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                bool below = Argument(arguments, 0).ObjectOrNull?.Get("subtree") is { } subtree && Operations.ToBoolean(subtree);
                return Of(realm)
                    .AnimationsOf(effect =>
                        effect.Target is { } target
                        && (
                            ReferenceEquals(target, element) && (below || effect.Pseudo == CssPseudoElement.None)
                            || below && IsInside(target, element)
                        )
                    );
            }
        );
        Method(
            documents,
            "getAnimations",
            0,
            static (realm, self, _) =>
                IsInert(self)
                    ? new JsArray(realm.ArrayPrototype, []).AsValue()
                    : Of(realm).AnimationsOf(static effect => effect.Target is { } target && IsInPage(target))
        );
    }

    private static bool IsInside(HtmlNode node, HtmlNode root)
    {
        for (HtmlNode? at = node.ParentNode; at is not null; at = at.ParentNode)
        {
            Heap.Step();
            if (ReferenceEquals(at, root))
                return true;
        }
        return false;
    }

    private JsValue AnimationsOf(Func<DomKeyframeEffect, bool> isWanted)
    {
        var found = new List<JsValue>();
        foreach (DomAnimation animation in _animations)
        {
            Heap.Step();
            if (animation is { IsRelevant: true, Effect: { } effect } && isWanted(effect))
                found.Add(animation.AsValue());
        }
        Heap.Allocate((long)found.Count * Heap.ValueBytes);
        return new JsArray(Realm.ArrayPrototype, [.. found]).AsValue();
    }

    private void AddTimeline(JsObject documents)
    {
        var timelines = new JsObject(Realm.ObjectPrototype);
        NativeFunction timeline = Interface("AnimationTimeline", timelines, null, null);
        Getter(timelines, "currentTime", static (realm, _, _) => Of(realm).AnimationTime - Of(realm).AnimationOrigin);
        Getter(timelines, "duration", static (_, _, _) => JsValue.Null);
        var p = new JsObject(timelines);
        Interface("DocumentTimeline", p, timeline, null);
        _documentTimeline = new JsObject(p);
        NativeCall shown = Always(_documentTimeline);
        Getter(documents, "timeline", shown);
    }

    private void AddAnimationObjects()
    {
        JsObject p = _animationPrototype = new JsObject(EventTargetPrototype);
        Interface(
            "Animation",
            p,
            (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!,
            (realm, arguments, newTarget) =>
            {
                JsValue given = Argument(arguments, 0);
                if (!given.IsNullish && given.ObjectOrNull is not DomKeyframeEffect)
                    throw JsException.Type("Failed to construct 'Animation': parameter 1 is not of type 'AnimationEffect'.");
                return new DomAnimation(
                    Realm.PrototypeFor(newTarget, p),
                    this,
                    given.ObjectOrNull as DomKeyframeEffect
                ).AsValue();
            }
        );
        Getter(
            p,
            "id",
            static (_, self, _) => AnimationThis(self).Id,
            static (realm, self, arguments) =>
            {
                AnimationThis(self).Id = Text(realm, Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "effect",
            static (_, self, _) => AnimationThis(self).Effect?.AsValue() ?? JsValue.Null,
            static (_, self, arguments) =>
            {
                JsValue given = Argument(arguments, 0);
                AnimationThis(self)
                    .SetEffect(
                        given.IsNullish
                            ? null
                            : given.ObjectOrNull as DomKeyframeEffect
                                ?? throw JsException.Type(
                                    "Failed to set the 'effect' property on 'Animation': Failed to convert value to 'AnimationEffect'."
                                )
                    );
                return JsValue.Undefined;
            }
        );
        Getter(p, "timeline", static (realm, _, _) => Of(realm)._documentTimeline.AsValue());
        Getter(
            p,
            "startTime",
            static (realm, self, _) => Moment(AnimationThis(self).Start - Of(realm).AnimationOrigin),
            static (realm, self, arguments) =>
            {
                AnimationThis(self).SetStart(TimeOf(realm, Argument(arguments, 0)) + Of(realm).AnimationOrigin);
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "currentTime",
            static (_, self, _) => Moment(AnimationThis(self).Current),
            static (realm, self, arguments) =>
            {
                AnimationThis(self).Seek(TimeOf(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "overallProgress",
            static (_, self, _) =>
                AnimationThis(self) is { Current: { } at, End: > 0 and var end } ? Math.Clamp(at / end, 0, 1) : JsValue.Null
        );
        Getter(
            p,
            "playbackRate",
            static (_, self, _) => AnimationThis(self).Rate,
            static (realm, self, arguments) =>
            {
                AnimationThis(self).SetRate(FiniteRate(realm, arguments));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "updatePlaybackRate",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "updatePlaybackRate", "Animation");
                AnimationThis(self).SetRate(FiniteRate(realm, arguments));
                return JsValue.Undefined;
            }
        );
        Getter(p, "playState", static (_, self, _) => AnimationThis(self).PlayState);
        Getter(p, "pending", static (_, self, _) => AnimationThis(self).IsPending);
        Getter(p, "replaceState", static (_, self, _) => AnimationThis(self).ReplaceState);
        Getter(p, "ready", static (_, self, _) => AnimationThis(self).Ready.AsValue());
        Getter(p, "finished", static (_, self, _) => AnimationThis(self).Finished.AsValue());
        Act("play", static animation => animation.Play());
        Act("pause", static animation => animation.Pause());
        Act("finish", static animation => animation.Finish());
        Act("cancel", static animation => animation.Cancel());
        Act("reverse", static animation => animation.Reverse());
        Act("persist", static animation => animation.Persist());
        Act("commitStyles", static animation => animation.CommitStyles());
        foreach (string type in new[] { "finish", "cancel", "remove" })
            AddHandler(p, type);

        void Act(string name, Action<DomAnimation> act) =>
            Method(
                p,
                name,
                0,
                (_, self, _) =>
                {
                    act(AnimationThis(self));
                    return JsValue.Undefined;
                }
            );
    }

    private static JsValue Moment(double? at) => at is { } time ? Math.Round(time, 3) : JsValue.Null;

    private static double? TimeOf(Realm realm, JsValue given) =>
        given.IsNullish ? null
        : Operations.ToNumber(realm, given) is var time && double.IsFinite(time) ? time
        : throw JsException.Type("The provided double value is non-finite.");

    private static double FiniteRate(Realm realm, ReadOnlySpan<JsValue> arguments) =>
        Operations.ToNumber(realm, Argument(arguments, 0)) is var rate && double.IsFinite(rate)
            ? rate
            : throw JsException.Type("The provided double value is non-finite.");

    private static DomAnimation AnimationThis(JsValue self) =>
        self.ObjectOrNull as DomAnimation ?? throw JsException.Type("Illegal invocation");

    private static DomKeyframeEffect EffectThis(JsValue self) =>
        self.ObjectOrNull as DomKeyframeEffect ?? throw JsException.Type("Illegal invocation");

    private void AddEffects()
    {
        var effects = new JsObject(Realm.ObjectPrototype);
        NativeFunction effect = Interface("AnimationEffect", effects, null, null);
        Method(effects, "getTiming", 0, static (realm, self, _) => Of(realm).TimingOf(EffectThis(self)).AsValue());
        Method(
            effects,
            "getComputedTiming",
            0,
            static (realm, self, _) =>
            {
                DomKeyframeEffect effect = EffectThis(self);
                JsObject timing = Of(realm).TimingOf(effect);
                double? at = effect.Animation?.Current;
                double? progress = at is { } time ? effect.ProgressAt(time) : null;
                timing.CreateDataProperty("duration", effect.Given.Duration ?? 0);
                if (effect.Given.Fill == "auto")
                    timing.CreateDataProperty("fill", "none");
                timing.Add("activeDuration", effect.Timing.ActiveDuration, PropertyFlags.Default);
                timing.Add(
                    "currentIteration",
                    effect.Timing.At(at ?? 0) is { } place && at is not null ? place.Iteration : JsValue.Null,
                    PropertyFlags.Default
                );
                timing.Add("endTime", effect.End, PropertyFlags.Default);
                timing.Add("localTime", Moment(at), PropertyFlags.Default);
                timing.Add("progress", progress is { } part ? part : JsValue.Null, PropertyFlags.Default);
                return timing.AsValue();
            }
        );
        Method(
            effects,
            "updateTiming",
            0,
            static (realm, self, arguments) =>
            {
                DomKeyframeEffect effect = EffectThis(self);
                Of(realm).ReadTiming(effect, Argument(arguments, 0), "updateTiming", "AnimationEffect");
                effect.Animation?.Changed();
                return JsValue.Undefined;
            }
        );
        JsObject p = _effectPrototype = new JsObject(effects);
        Interface(
            "KeyframeEffect",
            p,
            effect,
            (realm, arguments, newTarget) =>
            {
                RequireArguments(arguments, 1, "KeyframeEffect");
                JsObject prototype = Realm.PrototypeFor(newTarget, p);
                if (arguments[0].ObjectOrNull is DomKeyframeEffect source)
                    return new DomKeyframeEffect(prototype, source).AsValue();
                HtmlElement? target = (arguments[0].ObjectOrNull as DomNode)?.Node as HtmlElement;
                if (target is null && !arguments[0].IsNullish)
                    throw JsException.Type("Failed to construct 'KeyframeEffect': parameter 1 is not of type 'Element'.");
                return MakeEffect(prototype, target, Argument(arguments, 1), Argument(arguments, 2), null).AsValue();
            },
            1
        );
        Getter(
            p,
            "target",
            static (realm, self, _) => Of(realm).Wrap(EffectThis(self).Target),
            static (_, self, arguments) =>
            {
                JsValue given = Argument(arguments, 0);
                HtmlElement? target = (given.ObjectOrNull as DomNode)?.Node as HtmlElement;
                if (target is null && !given.IsNullish)
                    throw JsException.Type(
                        "Failed to set the 'target' property on 'KeyframeEffect': Failed to convert value to 'Element'."
                    );
                DomKeyframeEffect effect = EffectThis(self);
                effect.Animation?.TakeOff();
                effect.Target = target;
                effect.Animation?.Changed();
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "pseudoElement",
            static (_, self, _) =>
                EffectThis(self).Pseudo is var pseudo and not CssPseudoElement.None ? PseudoName(pseudo) : JsValue.Null
        );
        Getter(
            p,
            "composite",
            static (_, self, _) => NameOf(EffectThis(self).Composite),
            static (realm, self, arguments) =>
            {
                DomKeyframeEffect effect = EffectThis(self);
                if (CompositeOf(Text(realm, Argument(arguments, 0))) is { } composite)
                {
                    effect.Composite = composite;
                    effect.Animation?.Changed();
                }
                return JsValue.Undefined;
            }
        );
        Method(p, "getKeyframes", 0, static (realm, self, _) => Of(realm).KeyframesOf(EffectThis(self)));
        Method(
            p,
            "setKeyframes",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "setKeyframes", "KeyframeEffect");
                DomKeyframeEffect effect = EffectThis(self);
                effect.SetFrames(Of(realm).ReadFrames(arguments[0], "Failed to execute 'setKeyframes' on 'KeyframeEffect': "));
                effect.Animation?.Changed();
                return JsValue.Undefined;
            }
        );
    }

    private static MotionComposite? CompositeOf(string name) =>
        name switch
        {
            "replace" => MotionComposite.Replace,
            "add" => MotionComposite.Add,
            "accumulate" => MotionComposite.Accumulate,
            _ => null,
        };

    private static string NameOf(MotionComposite? composite) =>
        composite switch
        {
            MotionComposite.Replace => "replace",
            MotionComposite.Add => "add",
            MotionComposite.Accumulate => "accumulate",
            _ => "auto",
        };

    private MotionComposite? ReadComposite(JsValue given, string type, string refusal) =>
        Text(Realm, given) is var name && name == "auto"
            ? null
            : CompositeOf(name)
                ?? throw JsException.Type(
                    $"{refusal}Failed to read the 'composite' property from '{type}': The provided value '{RuntimeIssues.Cut(name)}' is not a valid enum value of type CompositeOperationOrAuto."
                );

    private static string PseudoName(CssPseudoElement pseudo) => WebPage.NameOf(pseudo);

    private DomKeyframeEffect MakeEffect(
        JsObject prototype,
        HtmlElement? target,
        JsValue keyframes,
        JsValue options,
        string? method
    )
    {
        string refusal = method is null
            ? "Failed to construct 'KeyframeEffect': "
            : $"Failed to execute '{method}' on 'Element': ";
        var effect = new DomKeyframeEffect(prototype) { Target = target };
        effect.SetFrames(ReadFrames(keyframes, refusal));
        ReadTiming(effect, options, method, "Element");
        if (options.ObjectOrNull is not { } given)
            return effect;
        if (given.Get("composite") is { IsUndefined: false } composite)
            effect.Composite =
                CompositeOf(Text(Realm, composite))
                ?? throw JsException.Type(
                    $"{refusal}Failed to read the 'composite' property from 'KeyframeEffectOptions': The provided value '{RuntimeIssues.Cut(Text(Realm, composite))}' is not a valid enum value of type CompositeOperation."
                );
        if (given.Get("pseudoElement") is { IsNullish: false } pseudo)
            effect.Pseudo = Text(Realm, pseudo) switch
            {
                "::before" or ":before" => CssPseudoElement.Before,
                "::after" or ":after" => CssPseudoElement.After,
                "::marker" => CssPseudoElement.Marker,
                "::placeholder" => CssPseudoElement.Placeholder,
                "::backdrop" => CssPseudoElement.Backdrop,
                var other => throw Realm.DomException(
                    "SyntaxError",
                    $"{refusal}'{RuntimeIssues.Cut(other)}' is an invalid pseudo-element."
                ),
            };
        return effect;
    }

    private void ReadTiming(DomKeyframeEffect effect, JsValue options, string? method, string type)
    {
        string refusal = method is null
            ? "Failed to construct 'KeyframeEffect': "
            : $"Failed to execute '{method}' on '{type}': ";
        if (options.IsNullish)
            return;
        if (options.ObjectOrNull is not { } given)
        {
            effect.Set(effect.Given with { Duration = Duration(Operations.ToNumber(Realm, options)) });
            return;
        }
        EffectTiming timing = effect.Given;
        if (Of("delay") is { } delay)
            timing = timing with { Delay = Finite(delay) };
        if (Of("endDelay") is { } endDelay)
            timing = timing with { EndDelay = Finite(endDelay) };
        if (Of("duration") is { } duration)
            timing = timing with { Duration = Duration(duration) };
        if (Of("iterationStart") is { } start)
            timing = Finite(start) is >= 0 and var first
                ? timing with
                {
                    IterationStart = first,
                }
                : throw JsException.Type($"{refusal}iterationStart must be non-negative.");
        if (Of("iterations") is { } iterations)
            timing = Operations.ToNumber(Realm, iterations) is >= 0 and var count
                ? timing with
                {
                    Iterations = count,
                }
                : throw JsException.Type($"{refusal}iterationCount must be non-negative.");
        if (Of("direction") is { } direction)
            timing = timing with
            {
                Direction = OneOf(
                    direction,
                    "direction",
                    "PlaybackDirection",
                    "normal",
                    "reverse",
                    "alternate",
                    "alternate-reverse"
                ),
            };
        if (Of("fill") is { } fill)
            timing = timing with { Fill = OneOf(fill, "fill", "FillMode", "auto", "none", "forwards", "backwards", "both") };
        if (Of("easing") is { } easing)
            timing = ReadEasing(easing, refusal) is var (text, value) ? timing with { Easing = text, Curve = value } : timing;
        effect.Set(timing);

        JsValue? Of(string name) => given.Get(name) is { IsUndefined: false } value ? value : default(JsValue?);

        double Finite(JsValue value) =>
            Operations.ToNumber(Realm, value) is var number && double.IsFinite(number)
                ? number
                : throw JsException.Type($"{refusal}The provided double value is non-finite.");

        double? Duration(JsValue value)
        {
            if (value.IsString)
                return Text(Realm, value) == "auto"
                    ? null
                    : throw JsException.Type($"{refusal}duration must be non-negative or auto");
            return Operations.ToNumber(Realm, value) is >= 0 and var length
                ? length
                : throw JsException.Type($"{refusal}duration must be non-negative or auto");
        }

        string OneOf(JsValue value, string name, string kind, params ReadOnlySpan<string> known)
        {
            string text = Text(Realm, value);
            return known.Contains(text)
                ? text
                : throw JsException.Type(
                    $"{refusal}Failed to read the '{name}' property from 'EffectTiming': The provided value '{text}' is not a valid enum value of type {kind}."
                );
        }
    }

    private (string Text, CssValue Value) ReadEasing(JsValue given, string refusal)
    {
        string text = Text(Realm, given).Trim();
        ChargeCss(text);
        return EasingOf(text) is { } easing
            ? (text, easing)
            : throw JsException.Type($"{refusal}'{text}' is not a valid value for easing");
    }

    private static CssValue? EasingOf(string text)
    {
        var reader = new CssValueReader(CssDeclarationParser.Components(text));
        return CssPropertyGrammars.Easing(reader) is { } easing && reader.AtEnd ? easing : null;
    }

    private JsObject TimingOf(DomKeyframeEffect effect)
    {
        EffectTiming given = effect.Given;
        var timing = new JsObject(Realm.ObjectPrototype);
        timing.Add("delay", given.Delay, PropertyFlags.Default);
        timing.Add("direction", given.Direction, PropertyFlags.Default);
        timing.Add("duration", given.Duration is { } length ? length : "auto", PropertyFlags.Default);
        timing.Add("easing", given.Easing, PropertyFlags.Default);
        timing.Add("endDelay", given.EndDelay, PropertyFlags.Default);
        timing.Add("fill", given.Fill, PropertyFlags.Default);
        timing.Add("iterationStart", given.IterationStart, PropertyFlags.Default);
        timing.Add("iterations", given.Iterations, PropertyFlags.Default);
        return timing;
    }

    // Web Animations §6.5: an array of frames, or an object with a list of values for each property.
    private List<AnimationFrame> ReadFrames(JsValue given, string refusal)
    {
        var frames = new List<AnimationFrame>();
        if (given.IsNullish)
            return frames;
        if (given.ObjectOrNull is not { } list)
            throw JsException.Type($"{refusal}parameter 1 is not of type 'object'.");
        if (list.Get(Realm.SymbolIterator).ObjectOrNull is JsFunction iterate)
            IteratorRecord
                .From(Realm, given, iterate)
                .ForEach(value =>
                {
                    if (value.ObjectOrNull is not { } frame)
                        throw JsException.Type($"{refusal}Keyframes must be objects, or null or undefined");
                    Heap.Allocate(Heap.ObjectBytes);
                    var read = new AnimationFrame { Offset = OffsetOf(frame.Get("offset")) };
                    if (frame.Get("easing") is { IsUndefined: false } easing)
                        (read.EasingText, read.Easing) = ReadEasing(easing, refusal);
                    if (frame.Get("composite") is { IsUndefined: false } composite)
                        read.Composite = ReadComposite(composite, "BaseKeyframe", refusal);
                    foreach ((PropertyKey key, string name) in AnimatedNames(frame))
                        Take(read, key, name, Text(Realm, frame.Get(key)));
                    frames.Add(read);
                });
        else
            ReadColumns(list, frames, refusal);
        for (int i = 1, last = -1; i <= frames.Count; i++)
        {
            if (frames[i - 1].Offset is not { } offset)
                continue;
            if (offset is not (>= 0 and <= 1))
                throw JsException.Type($"{refusal}Offsets must be null or in the range [0,1].");
            if (last >= 0 && frames[last].Offset > offset)
                throw JsException.Type($"{refusal}Offsets must be monotonically non-decreasing.");
            last = i - 1;
        }
        Space(frames);
        return frames;
    }

    private double? OffsetOf(JsValue given) => given.IsNullish ? null : Operations.ToNumber(Realm, given);

    private void ReadColumns(JsObject given, List<AnimationFrame> frames, string refusal)
    {
        var byPlace = new SortedDictionary<double, AnimationFrame>();
        foreach ((PropertyKey key, string name) in AnimatedNames(given))
        {
            List<JsValue> values = ListOf(given.Get(key));
            for (int i = 0; i < values.Count; i++)
            {
                Heap.Step();
                double place = values.Count == 1 ? 1 : (double)i / (values.Count - 1);
                if (!byPlace.TryGetValue(place, out AnimationFrame? frame))
                {
                    Heap.Allocate(Heap.ObjectBytes);
                    byPlace[place] = frame = new AnimationFrame { Computed = place };
                }
                Take(frame, key, name, Text(Realm, values[i]));
            }
        }
        frames.AddRange(byPlace.Values);
        List<JsValue> offsets = ListOf(given.Get("offset"));
        for (int i = 0; i < Math.Min(offsets.Count, frames.Count); i++)
            frames[i].Offset = OffsetOf(offsets[i]);
        List<JsValue> easings = ListOf(given.Get("easing"));
        for (int i = 0; easings.Count > 0 && i < frames.Count; i++)
            (frames[i].EasingText, frames[i].Easing) = ReadEasing(easings[i % easings.Count], refusal);
        MotionComposite?[] composites =
        [
            .. ListOf(given.Get("composite")).Select(item => ReadComposite(item, "BasePropertyIndexedKeyframe", refusal)),
        ];
        for (int i = 0; composites.Length > 0 && i < frames.Count; i++)
            frames[i].Composite = composites[i % composites.Length];
    }

    private List<JsValue> ListOf(JsValue given)
    {
        var values = new List<JsValue>();
        if (given.IsUndefined)
            return values;
        if (given.ObjectOrNull is { } list && list.Get(Realm.SymbolIterator).ObjectOrNull is JsFunction iterate)
            IteratorRecord
                .From(Realm, given, iterate)
                .ForEach(value =>
                {
                    Heap.Allocate(Heap.ValueBytes);
                    values.Add(value);
                });
        else
            values.Add(given);
        return values;
    }

    // The properties a frame names as scripts write them, those of a shorthand before the longhands that stand for themselves.
    private static List<(PropertyKey Key, string Name)> AnimatedNames(JsObject frame)
    {
        var keys = new List<PropertyKey>();
        frame.CollectOwnKeys(keys);
        Heap.Step(keys.Count);
        var names = new List<(PropertyKey Key, string Name)>();
        foreach (PropertyKey key in keys)
        {
            if (key.IsSymbol || key.Name is "offset" or "easing" or "composite")
                continue;
            string? name = key.Name == "cssOffset" ? "offset" : DomStyleObject.CssNameOf(key.Name);
            if (
                name is not null
                && CssProperties.Find(name) is not null
                && !name.StartsWith("animation", StringComparison.Ordinal)
            )
                names.Add((key, name));
        }
        return [.. names.OrderByDescending(pair => CssProperties.Find(pair.Name)!.Longhands.Count)];
    }

    private static void Take(AnimationFrame frame, PropertyKey key, string name, string text)
    {
        ChargeCss(text);
        List<CssComponentValue> value = CssDeclarationParser.Components(text);
        CssParsedDeclaration parsed = CssDeclarationParser.Parse(name, value);
        if (parsed.Status is not (CssDeclarationStatus.Valid or CssDeclarationStatus.NeedsSubstitution))
            return;
        frame.Declarations.Add(new CascadeDeclaration(name, parsed, value, important: false, default));
        string written = parsed is { Status: CssDeclarationStatus.Valid, Values.Count: 1 }
            ? CssValueWriter.Write(parsed.Values[0].Property, parsed.Values[0].Value, null)
            : text.Trim();
        frame.Written.Add((key, written));
        // What was read from the text is about as large as the text in parts.
        long bytes =
            3 * Heap.ObjectBytes
            + (long)parsed.Values.Count * 2 * IntPtr.Size
            + 2 * CssMemory.Of(value)
            + Heap.StringBytes(written.Length);
        Heap.Allocate(bytes);
        frame.Bytes += bytes;
    }

    // §5.3.2: those without an offset stand evenly between those around them.
    private static void Space(List<AnimationFrame> frames)
    {
        if (frames.Count == 0)
            return;
        foreach (AnimationFrame frame in frames)
            frame.Computed = frame.Offset ?? frame.Computed;
        if (double.IsNaN(frames[^1].Computed))
            frames[^1].Computed = 1;
        if (double.IsNaN(frames[0].Computed))
            frames[0].Computed = 0;
        for (int i = 1, from = 0; i < frames.Count; i++)
        {
            if (double.IsNaN(frames[i].Computed))
                continue;
            for (int j = from + 1; j < i; j++)
                frames[j].Computed =
                    frames[from].Computed + (frames[i].Computed - frames[from].Computed) * (j - from) / (i - from);
            from = i;
        }
    }

    private JsValue KeyframesOf(DomKeyframeEffect effect)
    {
        var frames = new List<JsValue>();
        foreach (AnimationFrame frame in effect.Frames)
        {
            var shown = new JsObject(Realm.ObjectPrototype);
            shown.Add("offset", frame.Offset is { } offset ? offset : JsValue.Null, PropertyFlags.Default);
            shown.Add("easing", frame.EasingText, PropertyFlags.Default);
            shown.Add("composite", NameOf(frame.Composite), PropertyFlags.Default);
            foreach ((PropertyKey key, string text) in frame.Written)
            {
                Heap.Allocate(Heap.StringBytes(text.Length));
                shown.Add(key, text, PropertyFlags.Default);
            }
            shown.Add("computedOffset", frame.Computed, PropertyFlags.Default);
            frames.Add(shown.AsValue());
        }
        return new JsArray(Realm.ArrayPrototype, [.. frames]).AsValue();
    }

    // The frame's time has come: what waited for it starts, and what is at its end says so.
    private void MoveAnimations(TimeSpan now)
    {
        AnimationTime = now.TotalMilliseconds;
        if (_animations.Count == 0 || !IsRunnable)
            return;
        ScriptResult result = Engine.RunTask(() =>
        {
            foreach (DomAnimation animation in _animations.ToArray())
            {
                Heap.Step();
                animation.Move();
            }
            return JsValue.Undefined;
        });
        if (result.Error is { } error)
            Failed(error);
        Checkpoint();
    }

    // When an animation starts or ends next, on the page's clock.
    private TimeSpan? AnimationsDue()
    {
        double due = double.PositiveInfinity;
        foreach (DomAnimation animation in _animations)
            due = Math.Min(due, animation.Due);
        return double.IsInfinity(due) ? null : TimeSpan.FromTicks((long)Math.Ceiling(due * TimeSpan.TicksPerMillisecond));
    }

    internal void Keep(DomAnimation animation, bool isKept)
    {
        if (animation.IsKept == isKept)
            return;
        animation.IsKept = isKept;
        if (isKept)
        {
            Heap.Allocate(IntPtr.Size);
            _animations.Add(animation);
            return;
        }
        Heap.Step(_animations.Count);
        _animations.Remove(animation);
    }

    // Each that a later one of the same element covers in all it sets is let go, or a page that makes one for each move of
    // the pointer would keep them all (§5.5).
    internal void Replace(DomAnimation by)
    {
        foreach (DomAnimation animation in _animations.ToArray())
        {
            Heap.Step();
            if (!ReferenceEquals(animation, by) && animation.IsCoveredBy(by))
                animation.Remove();
        }
    }

    internal void TellAnimation(DomAnimation animation, string type, double? current)
    {
        if (animation.Listeners.Of(type) is not null)
            _events.Enqueue(
                new QueuedEvent(
                    null,
                    Make(
                        EventInterface.AnimationPlayback,
                        type,
                        bubbles: false,
                        cancelable: false,
                        trusted: true,
                        ("currentTime", Moment(current)),
                        ("timelineTime", AnimationTime - AnimationOrigin)
                    ),
                    Other: animation
                )
            );
    }

    private void TraceAnimations(HeapTracer tracer)
    {
        foreach (DomAnimation animation in _animations)
            tracer.Visit(animation);
    }

    // What the element's style shows of the animation now, written into its style attribute.
    internal void Commit(HtmlElement element, IEnumerable<CssProperty> properties)
    {
        if (!IsInPage(element))
            throw Realm.DomException(
                "InvalidStateError",
                "Failed to execute 'commitStyles' on 'Animation': Target element is not rendered."
            );
        var computed = new DomComputedStyle(_stylePrototype, this, element, null);
        List<(string Name, string Text)> values =
        [
            .. properties.Select(property => (property.Name, computed.Get(property.Name))),
        ];
        DomStyle style = StyleOf((DomNode)Wrap(element).AsObject);
        foreach ((string name, string text) in values)
            style.Set(name, text, important: false);
    }
}
