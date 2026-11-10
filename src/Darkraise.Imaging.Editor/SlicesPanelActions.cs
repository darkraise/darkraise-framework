using Darkraise.Imaging.Editor.Panels;

namespace Darkraise.Imaging.Editor;

/// <summary>An action the Slices panel offers, in its toolbar, its row menu or both.</summary>
/// <param name="Label">The button and menu text. A host action with a built-in's label replaces that built-in.</param>
/// <param name="Shortcut">
/// The key text shown beside the menu row. A bare key such as "F2" or "Delete" also runs the action while the list
/// has focus; a chord with modifiers is shown only, and left to the host's own command system.
/// </param>
/// <param name="InToolbar">Whether the toolbar has a button for it.</param>
/// <param name="InRowMenu">Whether the row menu has an item for it.</param>
/// <param name="IsEnabled">Read again whenever the selection, the slices or the action list change.</param>
/// <param name="Invoke">Runs the action.</param>
public sealed record SliceAction(
    string Label,
    string? Shortcut,
    bool InToolbar,
    bool InRowMenu,
    Func<bool> IsEnabled,
    Action Invoke
);

/// <summary>
/// The Slices panel's actions as a host sees them: the host's own, added once and kept across document switches, and
/// the text seams that read whichever panel is attached at the moment.
/// </summary>
public sealed class SlicesPanelActions
{
    private readonly List<SliceAction> _host = [];
    private SlicesPanelViewModel? _model;
    private Action? _rename;

    /// <summary>The host's actions in registration order.</summary>
    public IReadOnlyList<SliceAction> HostActions => _host;

    /// <summary>Raised on every <see cref="AddAction"/>.</summary>
    public event Action? Changed;

    /// <summary>The attached panel's count header; "" while no panel is attached.</summary>
    public string CountHeaderText => _model?.CountText ?? "";

    /// <summary>The full names of the rows the filter keeps, in list order; empty while no panel is attached.</summary>
    public IReadOnlyList<string> RowTexts => _model is { } model ? [.. model.Rows.Select(r => r.Name)] : [];

    /// <summary>The empty-state text while the document has no slices; null otherwise or while no panel is attached.</summary>
    public string? EmptyStateText => _model is { IsEmpty: true } ? SlicesPanelViewModel.EmptyText : null;

    /// <summary>The attached panel's filter; "" and ignored while no panel is attached.</summary>
    public string FilterText
    {
        get => _model?.Filter ?? "";
        set
        {
            if (_model is { } model)
                model.Filter = value;
        }
    }

    /// <summary>Adds <paramref name="action"/>, or replaces in place the host action with its label (ordinal, ignoring case).</summary>
    public void AddAction(SliceAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        int index = _host.FindIndex(a => string.Equals(a.Label, action.Label, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
            _host[index] = action;
        else
            _host.Add(action);
        Changed?.Invoke();
    }

    /// <summary>Starts the inline rename of the one selected row; does nothing while no panel is attached.</summary>
    public void BeginRename() => _rename?.Invoke();

    /// <summary>
    /// The host's actions in registration order, then the built-ins whose label (ordinal, ignoring case) no host
    /// action uses.
    /// </summary>
    public static IReadOnlyList<SliceAction> Merge(IReadOnlyList<SliceAction> builtIns, IReadOnlyList<SliceAction> host)
    {
        ArgumentNullException.ThrowIfNull(builtIns);
        ArgumentNullException.ThrowIfNull(host);
        var merged = new List<SliceAction>(host.Count + builtIns.Count);
        merged.AddRange(host);
        foreach (var builtIn in builtIns)
            if (!host.Any(a => string.Equals(a.Label, builtIn.Label, StringComparison.OrdinalIgnoreCase)))
                merged.Add(builtIn);
        return merged;
    }

    internal void Bind(SlicesPanelViewModel model, Action rename)
    {
        _model = model;
        _rename = rename;
    }

    /// <summary>Unbinds only when <paramref name="model"/> is still the bound one, so a late teardown cannot unbind its successor.</summary>
    internal void Unbind(SlicesPanelViewModel model)
    {
        if (!ReferenceEquals(_model, model))
            return;
        _model = null;
        _rename = null;
    }
}
