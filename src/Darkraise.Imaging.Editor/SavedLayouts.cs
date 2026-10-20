using System.Collections.Immutable;
using System.Globalization;

namespace Darkraise.Imaging.Editor;

/// <summary>A named panel arrangement (spec §5.4): the column's saved state, and whether it is folded into icons.</summary>
public sealed record SavedLayout
{
    private readonly PanelLayoutSettings _panels = new();

    public PanelLayoutSettings Panels
    {
        get => _panels;
        init => _panels = value ?? new();
    }

    public bool IconStrip { get; init; }
}

/// <summary>
/// The saved panel layouts (spec §5.4) over the editor settings: four built-ins that cannot be deleted and can be reset,
/// the person's own, which one is active, and the capture that keeps the active one in step with the column. It only
/// writes settings; the workspace puts a layout on screen.
/// </summary>
public sealed class LayoutLibrary
{
    public const string Painting = "Painting";
    public const string Retouch = "Retouch";
    public const string Develop = "Develop";
    public const string Compact = "Compact";

    /// <summary>Long enough for a description, short enough to fit a menu row.</summary>
    public const int MaxNameLength = 40;

    // Names are unique ignoring case (NameError), so every lookup ignores case too and resolves to the spelling the
    // name is stored under.
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    private readonly IEditorSettingsStore _settings;

    public LayoutLibrary(IEditorSettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
    }

    /// <summary>The built-ins, in their Alt+1 to Alt+4 order.</summary>
    public static ImmutableArray<string> BuiltInNames { get; } = [Painting, Retouch, Develop, Compact];

    public static bool IsBuiltIn(string name) => BuiltInNames.Contains(name, NameComparer);

    /// <summary>A built-in's arrangement as it ships, before any change the person made to it.</summary>
    public static SavedLayout BuiltIn(string name) =>
        name switch
        {
            // The default column: what a first launch shows, so the default ActiveLayout describes it.
            Painting => new SavedLayout(),
            // Layer by layer: the histogram, then Layers and Properties first, the colours out of the way.
            Retouch => new SavedLayout
            {
                Panels = new PanelLayoutSettings
                {
                    Order =
                    [
                        PanelRegionView.HistogramPanelId,
                        PanelRegionView.LayersPanelId,
                        PanelRegionView.PropertiesPanelId,
                        PanelRegionView.AdjustmentsPanelId,
                        PanelRegionView.ColorPanelId,
                    ],
                    Collapsed = ImmutableDictionary<string, bool>.Empty.Add(PanelRegionView.ColorPanelId, true),
                },
            },
            // Raw work: the histogram and the Develop group first, the layer tools folded.
            Develop => new SavedLayout
            {
                Panels = new PanelLayoutSettings
                {
                    Order =
                    [
                        PanelRegionView.HistogramPanelId,
                        PanelRegionView.DevelopPanelId,
                        PanelRegionView.LayersPanelId,
                        PanelRegionView.ColorPanelId,
                    ],
                    Collapsed = ImmutableDictionary<string, bool>
                        .Empty.Add(PanelRegionView.PropertiesPanelId, true)
                        .Add(PanelRegionView.AdjustmentsPanelId, true),
                },
            },
            // The default column folded into icons, for the most canvas.
            Compact => new SavedLayout { IconStrip = true },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a built-in layout."),
        };

    /// <summary>
    /// The layout the column follows, as the settings hold it. A name that names no layout, which only a hand-edited or
    /// host-written settings record can hold, is returned as it is: no menu row is checked and
    /// <see cref="CaptureActive"/> records nothing under it.
    /// </summary>
    public string Active => _settings.Current.ActiveLayout;

    /// <summary>The person's own layouts, by name.</summary>
    public ImmutableArray<string> UserNames =>
        [.. _settings.Current.Layouts.Keys.Where(name => !IsBuiltIn(name)).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Every layout, as a menu lists them: the built-ins, then the person's own.</summary>
    public ImmutableArray<string> Names => [.. BuiltInNames, .. UserNames];

    public bool Exists(string name) => StoredName(name) is not null;

    /// <summary>The layout as it stands: the stored one, else a built-in's shipped arrangement.</summary>
    public SavedLayout Get(string name) =>
        StoredName(name) is not { } stored
            ? throw new ArgumentOutOfRangeException(nameof(name), name, "There is no layout of that name.")
        : _settings.Current.Layouts.TryGetValue(stored, out var layout) ? layout
        : BuiltIn(stored);

    /// <summary>
    /// The spelling <paramref name="name"/> is kept under, ignoring case: a built-in's own, or the key the person's
    /// layout is saved under (an exact key first, for a hand-edited file holding two spellings). Null for no layout.
    /// </summary>
    private string? StoredName(string name)
    {
        foreach (string builtIn in BuiltInNames)
            if (NameComparer.Equals(builtIn, name))
                return builtIn;
        var layouts = _settings.Current.Layouts;
        return layouts.ContainsKey(name) ? name : layouts.Keys.FirstOrDefault(key => NameComparer.Equals(key, name));
    }

    /// <summary>
    /// Makes <paramref name="name"/> the active layout and writes its arrangement over the column's own, whole: order,
    /// collapse states, tab, visibility and width. Returns the layout, whose <see cref="SavedLayout.IconStrip"/> the
    /// caller applies.
    /// </summary>
    public SavedLayout Activate(string name)
    {
        var layout = Get(name);
        string stored = StoredName(name)!;
        _settings.Update(s => s with { PanelLayout = layout.Panels, ActiveLayout = stored });
        return layout;
    }

    /// <summary>Why <paramref name="name"/> cannot name a new layout, or null when it can.</summary>
    public string? NameError(string name) => NameError(name, renaming: null);

    /// <summary>
    /// Why <paramref name="name"/> cannot be the new name of the layout <paramref name="renaming"/>, or null when it
    /// can. The layout being renamed is no duplicate of itself, so its own name in another letter case is allowed.
    /// </summary>
    public string? NameError(string name, string? renaming)
    {
        string trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0)
            return "Enter a name.";
        if (trimmed.Length > MaxNameLength)
            return string.Create(CultureInfo.InvariantCulture, $"Use at most {MaxNameLength} characters.");
        string? renamed = renaming is null ? null : StoredName(renaming);
        if (
            Names.Any(existing =>
                NameComparer.Equals(existing, trimmed) && !string.Equals(existing, renamed, StringComparison.Ordinal)
            )
        )
            return "A layout of that name already exists.";
        return null;
    }

    /// <summary>Saves the column as it is now under a new name, trimmed, and makes that the active layout.</summary>
    public void SaveCurrentAs(string name, bool iconStrip)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (NameError(name) is { } error)
            throw new ArgumentException(error, nameof(name));
        string trimmed = name.Trim();
        _settings.Update(s =>
            s with
            {
                Layouts = s.Layouts.SetItem(trimmed, new SavedLayout { Panels = s.PanelLayout, IconStrip = iconStrip }),
                ActiveLayout = trimmed,
            }
        );
    }

    /// <summary>
    /// Spec §5.4: changing the panels while a layout is active updates that layout. Writes nothing when the stored
    /// layout already holds this very column record and icon state, so calling it from the settings store's own change
    /// event cannot loop.
    /// </summary>
    public void CaptureActive(bool iconStrip)
    {
        var current = _settings.Current;
        if (StoredName(current.ActiveLayout) is not { } name)
            return;
        if (
            current.Layouts.TryGetValue(name, out var stored)
            && ReferenceEquals(stored.Panels, current.PanelLayout)
            && stored.IconStrip == iconStrip
        )
            return;
        _settings.Update(s =>
            s with
            {
                Layouts = s.Layouts.SetItem(name, new SavedLayout { Panels = s.PanelLayout, IconStrip = iconStrip }),
            }
        );
    }

    /// <summary>Puts a built-in back as it shipped ("Reset name", spec §5.4).</summary>
    public void Reset(string name)
    {
        if (!IsBuiltIn(name))
            throw new ArgumentOutOfRangeException(nameof(name), name, "Only a built-in layout can be reset.");
        string stored = StoredName(name)!;
        _settings.Update(s => s with { Layouts = s.Layouts.Remove(stored) });
    }

    /// <summary>Renames one of the person's own layouts; the active one follows its new name.</summary>
    public void Rename(string name, string newName)
    {
        ArgumentNullException.ThrowIfNull(newName);
        if (
            IsBuiltIn(name)
            || StoredName(name) is not { } stored
            || !_settings.Current.Layouts.TryGetValue(stored, out var layout)
        )
            throw new ArgumentOutOfRangeException(nameof(name), name, "Only a layout of your own can be renamed.");
        if (NameError(newName, renaming: stored) is { } error)
            throw new ArgumentException(error, nameof(newName));
        string trimmed = newName.Trim();
        _settings.Update(s =>
            s with
            {
                Layouts = s.Layouts.Remove(stored).SetItem(trimmed, layout),
                ActiveLayout = NameComparer.Equals(s.ActiveLayout, stored) ? trimmed : s.ActiveLayout,
            }
        );
    }

    /// <summary>
    /// Deletes one of the person's own layouts. When it was the active one, Painting becomes active; the return says
    /// whether that happened, so the caller can put Painting on screen.
    /// </summary>
    public bool Delete(string name)
    {
        if (IsBuiltIn(name) || StoredName(name) is not { } stored)
            throw new ArgumentOutOfRangeException(nameof(name), name, "Only a layout of your own can be deleted.");
        bool wasActive = NameComparer.Equals(Active, stored);
        _settings.Update(s =>
            s with
            {
                Layouts = s.Layouts.Remove(stored),
                ActiveLayout = NameComparer.Equals(s.ActiveLayout, stored) ? Painting : s.ActiveLayout,
            }
        );
        return wasActive;
    }
}
