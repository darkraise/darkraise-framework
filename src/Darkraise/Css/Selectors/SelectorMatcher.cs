using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

internal static class SelectorMatcher
{
    // Beyond a plain failure, a result says no other candidate further up can match either, which keeps a descendant
    // or subsequent-sibling walk from trying every ancestor again for each one tried below it (WebKit's
    // SelectorChecker does the same).
    private enum Result
    {
        Matches,
        FailsLocally,
        FailsAllSiblings,
        FailsCompletely,
    }

    internal static bool Matches(
        ComplexSelector selector,
        HtmlElement element,
        SelectorContext context,
        HtmlElement? anchor = null
    ) => Match(selector, selector.Compounds.Length - 1, element, context, anchor) == Result.Matches;

    // An argument list's result for an element, kept while an outer list is evaluated: a list inside a list is then
    // evaluated once per element, where a nest of :is() with descendant combinators would otherwise try every chain of
    // ancestors. Within one evaluation the document and the context do not change, and no list reads the anchor
    // (only a :has() argument's first compound does, and that list is never matched as a whole).
    [ThreadStatic]
    private static int t_listDepth;

    [ThreadStatic]
    private static ListMemo? t_known;

    // Whether the element matches one selector of an argument list (:is(), :where(), :not(), &, of).
    internal static bool MatchesAny(
        ComplexSelector[] selectors,
        HtmlElement element,
        SelectorContext context,
        HtmlElement? anchor
    )
    {
        // The host of a tree is another to the sheets in it than to those around it.
        bool isHost = element == context.ShadowHost;
        if (!isHost && TryRecall(selectors, element, out bool known))
            return known;
        bool result = false;
        t_listDepth++;
        try
        {
            foreach (ComplexSelector selector in selectors)
                if (Matches(selector, element, context, anchor))
                {
                    result = true;
                    break;
                }
        }
        finally
        {
            Leave();
        }
        if (!isHost)
            Remember(selectors, element, context, result);
        return result;
    }

    // Matches made between Enter and Exit share the per-element memo of argument lists: the cascade matches every
    // candidate rule of one element in one such scope, while the document and the context stay as they are.
    internal static void Enter() => t_listDepth++;

    internal static void Exit() => Leave();

    private static bool TryRecall(ComplexSelector[] list, HtmlElement element, out bool known)
    {
        known = false;
        return t_listDepth > 0 && t_known is not null && t_known.TryGet(list, element, out known);
    }

    private static void Leave()
    {
        if (--t_listDepth == 0)
            t_known?.Clear();
    }

    // What an entry of the memo takes, about.
    private const int KnownBytes = 48;

    private static void Remember(ComplexSelector[] list, HtmlElement element, SelectorContext context, bool result)
    {
        if (t_listDepth == 0)
            return;
        context.Meter?.Allocate(KnownBytes);
        (t_known ??= new ListMemo()).Set(list, element, result);
    }

    private static Result Match(
        ComplexSelector selector,
        int index,
        HtmlElement element,
        SelectorContext context,
        HtmlElement? anchor
    )
    {
        context.Meter?.Step(1 + selector.Compounds[index].Length);
        bool isHost = element == context.ShadowHost;
        // A compound of a pseudo-element alone is any element's, which the host is not.
        if (isHost && selector.Compounds[index].Length == 0)
            return Result.FailsLocally;
        foreach (SimpleSelector simple in selector.Compounds[index])
            if (!(isHost ? simple.MatchesHost(element, context, anchor) : simple.Matches(element, context, anchor)))
                return Result.FailsLocally;
        if (index == 0)
            return Result.Matches;

        switch (selector.Combinators[index - 1])
        {
            case Combinator.Descendant:
                for (
                    HtmlElement? ancestor = context.ParentOf(element);
                    ancestor is not null;
                    ancestor = context.ParentOf(ancestor)
                )
                {
                    Result result = Match(selector, index - 1, ancestor, context, anchor);
                    if (result is Result.Matches or Result.FailsCompletely)
                        return result;
                }
                return Result.FailsCompletely;
            case Combinator.Child:
                return context.ParentOf(element) is { } parent
                    ? Match(selector, index - 1, parent, context, anchor)
                    : Result.FailsCompletely;
            case Combinator.Slotted:
                return SlotIn(element, context) is { } slot
                    ? Match(selector, index - 1, slot, context, anchor)
                    : Result.FailsCompletely;
            case Combinator.Part:
                return PartSelector.HostOf(element, context, out _) is { } host
                    ? Match(selector, index - 1, host, context, anchor)
                    : Result.FailsCompletely;
            case Combinator.NextSibling:
                return context.PreviousOf(element) is { } previous
                    ? Match(selector, index - 1, previous, context, anchor)
                    : Result.FailsAllSiblings;
            default:
                for (
                    HtmlElement? sibling = context.PreviousOf(element);
                    sibling is not null;
                    sibling = context.PreviousOf(sibling)
                )
                {
                    Result result = Match(selector, index - 1, sibling, context, anchor);
                    if (result != Result.FailsLocally)
                        return result;
                }
                return Result.FailsAllSiblings;
        }
    }

    // The slot of the context's tree that shows the element, perhaps through slots of the trees around it.
    private static HtmlElement? SlotIn(HtmlElement element, SelectorContext context)
    {
        HtmlNode? shown = element;
        while (shown?.ParentNode is HtmlElement { ShadowRoot: { } root })
        {
            context.Meter?.Step(1);
            HtmlElement? slot = root.SlotOf(shown);
            if (root.Host == context.ShadowHost)
                return slot;
            shown = slot;
        }
        return null;
    }

    // :has(): some element the relative selector reaches from the anchor matches it. An engine that follows its document keeps
    // the answers, and asks for those a change may have turned (Ask).
    internal static bool HasRelative(ComplexSelector[] selectors, HtmlElement anchor, SelectorContext context)
    {
        if (context.HasAnswers is { } answers)
        {
            if (answers.Find(selectors, anchor, context.ShadowHost) is { } answer)
                return answer.Holds;
            bool holds = Ask(selectors, anchor, context);
            answers.Keep(selectors, anchor, context.ShadowHost, holds);
            return holds;
        }
        bool isHost = anchor == context.ShadowHost;
        if (!isHost && TryRecall(selectors, anchor, out bool known))
            return known;
        bool result = Ask(selectors, anchor, context);
        if (!isHost)
            Remember(selectors, anchor, context, result);
        return result;
    }

    internal static bool Ask(ComplexSelector[] selectors, HtmlElement anchor, SelectorContext context)
    {
        t_listDepth++;
        try
        {
            return HasRelativeOnce(selectors, anchor, context);
        }
        finally
        {
            Leave();
        }
    }

    private static bool HasRelativeOnce(ComplexSelector[] selectors, HtmlElement anchor, SelectorContext context)
    {
        foreach (ComplexSelector selector in selectors)
        {
            bool reachesDown = false;
            foreach (Combinator combinator in selector.Combinators)
                reachesDown |= combinator is Combinator.Descendant or Combinator.Child;

            if (selector.Combinators is [Combinator.Child])
            {
                foreach (HtmlElement child in context.ChildrenOf(anchor))
                    if (Matches(selector, child, context, anchor))
                        return true;
                continue;
            }
            if (selector.Combinators[0] is Combinator.Descendant or Combinator.Child)
            {
                foreach (HtmlElement candidate in context.DescendantsOf(anchor))
                    if (Matches(selector, candidate, context, anchor))
                        return true;
                continue;
            }

            for (HtmlElement? sibling = context.NextOf(anchor); sibling is not null; sibling = context.NextOf(sibling))
            {
                if (Matches(selector, sibling, context, anchor))
                    return true;
                if (reachesDown)
                    foreach (HtmlElement candidate in context.DescendantsOf(sibling))
                        if (Matches(selector, candidate, context, anchor))
                            return true;
                if (selector.Combinators is [Combinator.NextSibling])
                    break;
            }
        }
        return false;
    }
}
