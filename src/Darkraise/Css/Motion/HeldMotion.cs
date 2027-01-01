using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Motion;

/// <summary>The animations and transitions of an element as they were, for <see cref="StyleMotion"/> to return to.</summary>
internal sealed class HeldMotion
{
    internal readonly record struct Animation(
        RunningAnimation Running,
        CssKeyframes Keyframes,
        MotionTiming Timing,
        Values.CssValue? Easing,
        double Start,
        double Lag,
        double Held
    );

    internal readonly record struct Part(
        CssPseudoElement Pseudo,
        ComputedStyle? Basis,
        CascadeInput Input,
        Animation[] Animations,
        RunningTransition[] Transitions,
        RunningAnimation[] Scripted
    );

    internal required IReadOnlyList<Part> Parts { get; init; }
}

internal sealed partial class StyleMotion
{
    private int _heldEvents;

    internal void HoldEvents() => _heldEvents = _events.Count;

    internal HeldMotion? Hold(HtmlElement element) =>
        !_elements.TryGetValue(element, out List<MovingElement>? list)
            ? null
            : new HeldMotion
            {
                Parts =
                [
                    .. list.Select(moving => new HeldMotion.Part(
                        moving.Pseudo,
                        moving.Basis,
                        moving.Input,
                        [
                            .. moving.Animations.Select(a => new HeldMotion.Animation(
                                a,
                                a.Keyframes,
                                a.Timing,
                                a.Easing,
                                a.Start,
                                a.Lag,
                                a.Held
                            )),
                        ],
                        [.. moving.Transitions],
                        [.. moving.Scripted]
                    )),
                ],
            };

    // The element moves as it did, and nothing since is told of.
    internal void Return(HtmlElement element, HeldMotion? held)
    {
        if (_events.Count > _heldEvents)
        {
            List<MotionEvent> later = _events.GetRange(_heldEvents, _events.Count - _heldEvents);
            later.RemoveAll(raised => ReferenceEquals(raised.Element, element));
            _events.RemoveRange(_heldEvents, _events.Count - _heldEvents);
            _events.AddRange(later);
        }
        if (_elements.Remove(element, out List<MovingElement>? list))
            foreach (MovingElement moving in list)
                _count -= moving.Animations.Count + moving.Transitions.Count + moving.Scripted.Count;
        if (held is null)
            return;
        var parts = new List<MovingElement>();
        foreach (HeldMotion.Part part in held.Parts)
        {
            var moving = new MovingElement(element, part.Pseudo) { Basis = part.Basis, Input = part.Input };
            foreach (HeldMotion.Animation animation in part.Animations)
            {
                RunningAnimation running = animation.Running;
                running.Keyframes = animation.Keyframes;
                running.Timing = animation.Timing;
                running.Easing = animation.Easing;
                (running.Start, running.Lag, running.Held) = (animation.Start, animation.Lag, animation.Held);
                running.FrameStyles.Clear();
                moving.Animations.Add(running);
            }
            moving.Transitions.AddRange(part.Transitions);
            moving.Scripted.AddRange(part.Scripted);
            foreach (RunningAnimation animation in part.Scripted)
                animation.FrameStyles.Clear();
            _count += moving.Animations.Count + moving.Transitions.Count + moving.Scripted.Count;
            parts.Add(moving);
        }
        _elements[element] = parts;
    }
}
