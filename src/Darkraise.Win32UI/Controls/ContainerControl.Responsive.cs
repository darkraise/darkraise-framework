namespace Darkraise.Win32UI.Controls;

public partial class ContainerControl
{
    private bool _resolvesOwnSubtree;

    /// <summary>
    /// Whether this container is a container-query subject — that is, whether its descendants'
    /// responsive rules resolve against ITS content width.
    /// </summary>
    /// <remarks>
    /// This is EARNED, not declared: it becomes true only once this container has actually resolved
    /// its own subtree via <see cref="ResolveResponsive(int, bool)"/>. A declared flag was tried and
    /// rejected — around a dozen <c>Panel</c> subclasses (Card, Banner, ButtonGroup, FindReplaceBar,
    /// TagsInput, …) re-implement <c>PerformLayout</c> without calling base, so each would have
    /// inherited a promise it never keeps and silently disabled every rule beneath it. Earning the
    /// flag makes that failure mode unrepresentable: a container that never resolves never claims to.
    ///
    /// The fallback is safe. Until a container earns the flag, its ancestor descends through it and
    /// resolves the subtree against the ancestor's width. If the container later resolves for itself
    /// (its own layout runs after the ancestor's arrange), it overwrites with its own width — so the
    /// nearest real container always wins, which is exactly CSS's rule.
    /// </remarks>
    protected internal virtual bool IsQueryContainer => _resolvesOwnSubtree;

    /// <summary>
    /// Opts this container in as a container-query subject — the analogue of CSS
    /// <c>container-type: inline-size</c>. Set it on any container that assigns its children a width
    /// not derived from its own inherited content width.
    /// </summary>
    /// <remarks>
    /// The containment rule still applies: opting in a hug-width control yields the diagnostic rather
    /// than a silent no-op. Most containers never need this — a <c>Panel</c> earns the flag by
    /// resolving, and a drag-partitioned <c>Resizable</c> panel does too as soon as its content is a
    /// panel arranged at the dragged width.
    /// </remarks>
    public bool IsExplicitQueryContainer { get; set; }

    /// <summary>
    /// Resolves the responsive rules of this container's whole subtree against
    /// <paramref name="contentWidth"/>, its own content-box width in LOGICAL pixels.
    /// </summary>
    /// <remarks>
    /// Descends through descendants that are not themselves query containers, so a rule declared on
    /// a control nested inside plain wrappers still resolves — CSS resolves a container query
    /// against the nearest ancestor CONTAINER, not the nearest ancestor box.
    /// </remarks>
    protected void ResolveResponsive(int contentWidth) => ResolveResponsive(contentWidth, widthIsImposed: true);

    /// <summary>Unbounded measure offers use this sentinel, matching the layout managers' own guard.</summary>
    private const int UnboundedThreshold = int.MaxValue / 2;

    /// <summary>
    /// Resolves this container's subtree against <paramref name="contentWidth"/> when that width is
    /// externally imposed.
    /// </summary>
    /// <param name="contentWidth">This container's content-box width in logical pixels.</param>
    /// <param name="widthIsImposed">
    /// True when this container's width comes from outside it — an explicit size, a stretch, or a
    /// fill — rather than from its own children.
    /// </param>
    /// <remarks>
    /// A container whose width is decided by its children cannot be a width-query subject: that width
    /// derives from children measured under the previous rule state, so a rule changing a child's
    /// contribution flip-flops on every pass and never settles. CSS refuses the same case through
    /// size containment.
    /// </remarks>
    protected void ResolveResponsive(int contentWidth, bool widthIsImposed)
    {
        if (contentWidth <= 0 || contentWidth >= UnboundedThreshold)
            return;

        if (!widthIsImposed)
        {
            WarnUnresolvable();
            return;
        }

        // Earned here, on the successful path only. A container refused by the containment rule above
        // does NOT claim the flag, so its ancestor keeps resolving the subtree — a usable answer from
        // the ancestor's width beats no answer at all.
        _resolvesOwnSubtree = true;

        bool changed;
        Control.BeginResponsiveResolve();
        try
        {
            changed = ResolveSubtree(this, contentWidth);
        }
        finally
        {
            Control.EndResponsiveResolve();
        }

        // A change on any pass after the first means an earlier pass in this layout measured the
        // subtree from stale desired sizes — a rule fired only now. One deferred relayout fixes it.
        if (!_hasResolvedOnce)
            _hasResolvedOnce = true;
        else if (changed)
            OnResponsiveStateChangedLate();
    }

    private bool _hasResolvedOnce;
    private bool _reconcileScheduled;

    /// <summary>
    /// Called when responsive state changed on a pass after the first, meaning an earlier measure in
    /// this layout used stale desired sizes. Schedules exactly one deferred relayout.
    /// </summary>
    /// <remarks>
    /// Capped at one outstanding retry, and the retry is not itself allowed to schedule another.
    /// That bounds the worst case at two passes and makes oscillation impossible.
    /// </remarks>
    protected virtual void OnResponsiveStateChangedLate()
    {
        if (_reconcileScheduled)
            return;
        _reconcileScheduled = true;

        Core.MessageLoop.BeginInvoke(() =>
        {
            _reconcileScheduled = false;
            PerformLayout();
        });
    }

    /// <summary>
    /// Reports rules that were declared but can never resolve here. Silence would be worse than the
    /// limitation: an author would see nothing happen and have no way to learn why.
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private void WarnUnresolvable()
    {
        if (!SubtreeHasRules(this))
            return;

        System.Diagnostics.Debug.WriteLine(
            $"[Darkraise.Win32UI] Responsive rules under {GetType().Name} (Name='{Name}') cannot "
                + "resolve: this container's width is determined by its own content, so it is not a "
                + "container-query subject. Give it an explicit width, let a parent stretch it, or move "
                + "the rules to a container whose width is imposed."
        );
    }

    private static bool SubtreeHasRules(ContainerControl container)
    {
        var children = container.Children;
        for (int i = 0; i < children.Count; i++)
        {
            if (children[i].HasResponsiveRules)
                return true;
            if (children[i] is ContainerControl nested && !nested.IsQueryContainer && SubtreeHasRules(nested))
                return true;
        }
        return false;
    }

    internal bool IsQueryContainerForTest() => IsQueryContainer;

    /// <returns>True when any descendant actually had a property written.</returns>
    private static bool ResolveSubtree(ContainerControl container, int contentWidth)
    {
        bool changed = false;
        var children = container.Children;

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];

            // Invisible children are resolved too — a rule that hides a control must be able to bring
            // it back, and every layout manager skips invisible children before Measure.
            changed |= child.ApplyResponsive(contentWidth);

            if (child is ContainerControl nested && !nested.IsQueryContainer)
                changed |= ResolveSubtree(nested, contentWidth);
        }

        return changed;
    }
}
