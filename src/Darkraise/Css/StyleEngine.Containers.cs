using Darkraise.Css.Cascade;
using Darkraise.Css.Motion;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

// Container queries (CSS Conditional 5): a rule inside @container and a container unit ask for the size of a container, which
// the layout gives after the styles were made. The styles take the sizes of the last one, and the layout tells of those it
// finds; where they answer otherwise the styles below are made again, until a layout finds what its styles were made for.
public sealed partial class StyleEngine
{
    private readonly Dictionary<HtmlElement, ContainerState> _containers = new(ReferenceEqualityComparer.Instance);
    private readonly ContainerUnitUse _unitUse = new();

    // Grows with each change of a container's size.
    private int _containerSizes;

    // The container units of the element whose style is being made.
    private ContainerUnits? _units;

    // The last element asked for, and the nearest container at or around it.
    private (HtmlElement? Element, ContainerState? State) _nearest;

    // What each element restyled since the last layout showed before it: its transitions start from there, however many times
    // its styles are made for one layout.
    private readonly Dictionary<HtmlElement, ShownStyle> _shown = new(ReferenceEqualityComparer.Instance);

    private readonly record struct ShownStyle(ElementStyle? Style, HeldMotion? Motion);

    // Whether the styles can depend on a layout.
    internal bool HasContainers => _containers.Count > 0;

    // Whether the style of an element, or that of a pseudo-element of it, does.
    internal bool FollowsContainer(HtmlElement element, bool isPseudo)
    {
        if (_containers.Count == 0 || _rules is null || !_unitUse.IsUsed && !ConditionsOfAll().Any())
            return false;
        for (HtmlElement? e = isPseudo ? element : Around(element); e is not null; e = Around(e))
            if (_containers.ContainsKey(e))
                return true;
        return false;
    }

    internal IReadOnlyCollection<HtmlElement> Containers => _containers.Keys;

    private ContainerState? ContainerAt(HtmlElement? element)
    {
        if (_containers.Count == 0 || element is null)
            return null;
        if (ReferenceEquals(_nearest.Element, element))
            return _nearest.State;
        ContainerState? found = null;
        for (HtmlElement? e = element; e is not null; e = Around(e))
        {
            Context.Meter?.Step(1);
            if (_containers.TryGetValue(e, out found))
                break;
        }
        _nearest = (element, found);
        return found;
    }

    private ContainerUnits? UnitsAt(HtmlElement? element) =>
        ContainerAt(element)?.UnitsAt(_containerSizes, _unitUse, Context.Meter);

    private bool HoldsIn(CascadeRule rule, HtmlElement? from, ComputedStyle? around) =>
        rule.Container is not { } query || query.Matches(ContainerAt(from), around, Context.Meter);

    // Whether the element is a container as it was, which those inside it know already.
    private bool KeepContainer(HtmlElement element, ComputedStyle style)
    {
        bool isKnown = _containers.TryGetValue(element, out ContainerState? known);
        if (!ContainerState.IsContainer(style))
        {
            ForgetContainer(element);
            return !isKnown;
        }
        _nearest = default;
        ContainerState? outer = ContainerAt(Around(element));
        _nearest = default;
        if (known?.Take(style, outer) == true)
            return true;
        _containers[element] = new ContainerState(style, outer) { Size = known?.Size ?? default };
        _containerSizes++;
        return false;
    }

    private void ForgetContainer(HtmlElement element)
    {
        if (_containers.Count > 0 && _containers.Remove(element))
            _nearest = default;
    }

    // Takes the sizes a layout gave the containers. True where one of them answers its descendants otherwise now: the next
    // Update makes their styles again. The last layout of a page only asks, and leaves the difference to the next.
    internal bool Measured(Func<HtmlElement, ContainerSize> sizeOf, bool isLast)
    {
        if (_halted)
            return false;
        bool differ = false;
        foreach ((HtmlElement element, ContainerState container) in _containers)
        {
            Context.Meter?.Step(1);
            ContainerSize size = sizeOf(element);
            if (size == container.Size)
                continue;
            bool answers = _unitUse.IsUsed;
            foreach (ContainerCondition condition in ConditionsOfAll())
            {
                if (answers)
                    break;
                Context.Meter?.Step(1);
                answers = condition.TellsApart(container, size, Context.Meter);
            }
            if (answers && isLast)
                return true;
            container.Size = size;
            _containerSizes++;
            if (answers)
                _forced.Add(element);
            differ |= answers;
        }
        return differ;
    }

    private IEnumerable<ContainerCondition> ConditionsOfAll() =>
        _treeRules.Count == 0
            ? _rules!.ContainerConditions
            : _rules!.ContainerConditions.Concat(_treeRules.SelectMany(rules => rules.ContainerConditions));

    // The styles are those the layout was made with: what they change from now on is a change to the reader.
    internal void Settled() => _shown.Clear();

    // What the element showed at the last layout; the motions a restyle since gave it are taken back.
    private ElementStyle? ShownBefore(HtmlElement element, ElementStyle? old)
    {
        if (_containers.Count == 0)
            return old;
        if (_shown.TryGetValue(element, out ShownStyle shown))
        {
            _motion!.Return(element, shown.Motion);
            return shown.Style;
        }
        if (_shown.Count == 0)
            _motion!.HoldEvents();
        _shown[element] = new ShownStyle(old, _motion!.Hold(element));
        return old;
    }
}
