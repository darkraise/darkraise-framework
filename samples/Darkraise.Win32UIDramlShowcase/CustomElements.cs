namespace Darkraise.Win32UIDramlShowcase;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UIDramlShowcase.Elements;
using Darkraise.Win32UIShowcase.DataManager.Controls;
using Darkraise.Win32UIShowcase.Settings.Controls;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// Registers the app-local draml elements that wrap the <c>Darkraise.Win32UIShowcase.Core</c>
/// bespoke controls, so the screen <c>.draml</c> files can name them. Called once at startup
/// (from <see cref="App.ConfigureServices"/>) before any screen loads.
/// </summary>
/// <remarks>
/// App-registered elements can only carry static setters (String/Int/Bool/Enum/Color) — the
/// <c>Bindable*</c> setter factories are internal to the framework. Two-way state for the
/// interactive controls (<see cref="ThemeModeTile"/>, <see cref="AccentSwatchRow"/>,
/// <see cref="SelectionBar"/>) is therefore wired imperatively in each screen's shim via
/// <c>DramlView.Find&lt;T&gt;(name)</c> and the control's own events, exactly as the fluent views do.
///
/// <see cref="ThemeModeTile"/> is NOT registered as an element: it has no parameterless constructor
/// and a read-only <c>Mode</c>, so the Settings shim builds the three tiles and adds them to a named
/// host in the markup. The status bar (a static <c>.Core</c> helper, not a control) is likewise
/// composed in the shims.
/// </remarks>
public static class CustomElements
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered)
            return;
        _registered = true;

        DramlRegistry.RegisterElement(
            "SettingRow",
            () => new SettingRowElement(),
            new Dictionary<string, DramlSetter>
            {
                ["Title"] = DramlSetter.String((c, v) => ((SettingRowElement)c).RowTitle = v),
                ["Description"] = DramlSetter.String((c, v) => ((SettingRowElement)c).RowDescription = v),
                ["Stacked"] = DramlSetter.Bool((c, v) => ((SettingRowElement)c).Stacked = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((SettingRowElement)c).SetContent(content);
                    }
                ),
            }
        );

        DramlRegistry.RegisterElement(
            "CardHead",
            () => new CardHeadElement(),
            new Dictionary<string, DramlSetter>
            {
                ["Icon"] = DramlSetter.Enum<IconKind>((c, v) => ((CardHeadElement)c).HeadIcon = v),
                ["Title"] = DramlSetter.String((c, v) => ((CardHeadElement)c).HeadTitle = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } trailing)
                            ((CardHeadElement)c).SetTrailing(trailing);
                    }
                ),
            }
        );

        // Real .Core controls with parameterless constructors — placed by the markup with a Name;
        // the shim wires their events and two-way selection sync.
        DramlRegistry.RegisterElement("AccentSwatchRow", () => new AccentSwatchRow(), new Dictionary<string, DramlSetter>());
        DramlRegistry.RegisterElement("SelectionBar", () => new SelectionBar(), new Dictionary<string, DramlSetter>());
        DramlRegistry.RegisterElement(
            "AppMark",
            () => new AppMark(),
            new Dictionary<string, DramlSetter>
            {
                ["Letter"] = DramlSetter.String((c, v) => ((AppMark)c).Letter = v),
                ["TileSize"] = DramlSetter.Int((c, v) => ((AppMark)c).TileSize = v),
            }
        );
    }
}
