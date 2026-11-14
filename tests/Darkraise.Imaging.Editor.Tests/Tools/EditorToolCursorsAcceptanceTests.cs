using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;
using PointF = System.Drawing.PointF;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// Acceptance tests for the editor tool cursors spec (A1 to A10 and A12, the editor half). Every expected
/// value is written out here as a literal from the spec's table, not read from <see cref="ToolCursors"/>.
/// </summary>
[Collection("ThemeManager")]
public sealed class EditorToolCursorsAcceptanceTests
{
    public EditorToolCursorsAcceptanceTests()
    {
        ThemeManager.Initialize();
    }

    // ---- expectations, from the spec's table --------------------------------------------------------------

    private static readonly CanvasViewState View = new(1.0, new PointD(0, 0));

    private static readonly KeyModifiers[] Chords =
    [
        KeyModifiers.None,
        KeyModifiers.Shift,
        KeyModifiers.Alt,
        KeyModifiers.Shift | KeyModifiers.Alt,
    ];

    private static ToolCursor Icon(IconKind kind, float x, float y, IconKind? badge = null) =>
        new(CursorGlyph.Icon(kind), new PointF(x, y), badge is { } b ? CursorGlyph.Icon(b) : null);

    private static ToolCursor Cross(IconKind? badge = null) =>
        new(CursorGlyph.Painted(EditorGlyphs.PreciseCross), new PointF(12, 12), badge is { } b ? CursorGlyph.Icon(b) : null);

    private static IconKind? BadgeFor(SelectionCombineMode mode) =>
        mode switch
        {
            SelectionCombineMode.Add => IconKind.Plus,
            SelectionCombineMode.Subtract => IconKind.Minus,
            SelectionCombineMode.Intersect => IconKind.X,
            _ => null,
        };

    private static IconKind? SelectionBadgeAtRest(KeyModifiers held) =>
        ((held & KeyModifiers.Shift) != 0, (held & KeyModifiers.Alt) != 0) switch
        {
            (true, true) => IconKind.X,
            (true, false) => IconKind.Plus,
            (false, true) => IconKind.Minus,
            _ => null,
        };

    private static ToolCursor? Expected(ToolId id, KeyModifiers held)
    {
        bool alt = (held & KeyModifiers.Alt) != 0;
        var badge = SelectionBadgeAtRest(held);
        return id switch
        {
            ToolId.Move => Icon(IconKind.MousePointer2, 4, 4.7f, alt ? IconKind.Copy : null),
            ToolId.MarqueeRect or ToolId.MarqueeRoundedRect or ToolId.MarqueeEllipse => Cross(badge),
            ToolId.Lasso => Icon(IconKind.Lasso, 7, 22, badge),
            ToolId.PolygonLasso => Icon(IconKind.Spline, 5, 19, badge),
            ToolId.Wand => Icon(IconKind.Wand, 15, 9, badge),
            ToolId.Crop => Icon(IconKind.Crop, 6, 6),
            ToolId.Brush
            or ToolId.Pencil
            or ToolId.Eraser
            or ToolId.SpotHeal
            or ToolId.Gradient
            or ToolId.Shapes
            or ToolId.Slice => Cross(),
            ToolId.Clone or ToolId.HealingBrush => alt ? Icon(IconKind.Crosshair, 12, 12) : Cross(),
            ToolId.PaintBucket => Icon(IconKind.PaintBucket, 20, 22),
            ToolId.Eyedropper => Icon(IconKind.Pipette, 2, 22),
            ToolId.Hand => Icon(IconKind.Hand, 12, 12),
            ToolId.Zoom => Icon(alt ? IconKind.ZoomOut : IconKind.ZoomIn, 11, 11),
            _ => null,
        };
    }

    // ---- scaffolding ---------------------------------------------------------------------------------------

    private static CanvasPointerEvent At(double x, double y, KeyModifiers modifiers = KeyModifiers.None) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, 1);

    private static CanvasPointerEvent Hover(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.None, KeyModifiers.None, 0);

    private static ToolManager NewManager(CommandDispatcher? dispatcher = null) =>
        new(
            dispatcher ?? new CommandDispatcher(),
            new ToolContext(() => View, _ => { }, new ToolColorState(), () => null, () => null)
        );

    private static ToolContext SelectionContext() =>
        new(() => View, _ => { }, new ToolColorState(), () => null, () => null, () => new FakeSelectionPort());

    private static CustomCursor Tiny() => CustomCursor.FromBgra(new byte[] { 0, 0, 0, 255 }, 1, 1, 0, 0);

    private sealed class Rig : IDisposable
    {
        public Rig(Func<KeyModifiers>? modifiers = null, Func<bool>? space = null)
        {
            Cache = new ToolCursorCache(
                (cursor, _) =>
                {
                    Built.Add(cursor);
                    return Tiny();
                }
            );
            Canvas = new CanvasControl(post: _ => { })
            {
                Width = 400,
                Height = 300,
                SpaceKeyProbe = space ?? (() => false),
                ModifierProbe = modifiers ?? (() => KeyModifiers.None),
                CursorCache = Cache,
                ApplyCursorNowForTest = () => Applied.Add(1),
            };
        }

        public List<ToolCursor> Built { get; } = [];

        public List<int> Applied { get; } = [];

        public ToolCursorCache Cache { get; }

        public CanvasControl Canvas { get; }

        public void Dispose() => Canvas.Dispose();
    }

    // ---- A1 ------------------------------------------------------------------------------------------------

    public static TheoryData<ToolId> EveryToolButType => new(Enum.GetValues<ToolId>().Where(id => id is not ToolId.Type));

    [EditorTheory]
    [MemberData(nameof(EveryToolButType))]
    public void A1_every_tool_returns_its_table_cursor_for_every_chord(ToolId id)
    {
        using var manager = NewManager();
        manager.Select(id);
        if (manager.Active.Options is BrushOptionsViewModel brush)
            brush.Size = 20;

        foreach (var held in Chords)
            Assert.Equal(Expected(id, held), manager.Active.CursorFor(held, View, 1.0));
    }

    [EditorFact]
    public void A1_the_type_tool_keeps_the_stock_i_beam()
    {
        using var manager = NewManager();
        manager.Select(ToolId.Type);

        foreach (var held in Chords)
            Assert.Null(manager.Active.CursorFor(held, View, 1.0));
        Assert.Null(manager.Active.Cursor);
        Assert.Equal(CursorType.IBeam, manager.Active.SystemCursor);
    }

    // ---- A2 ------------------------------------------------------------------------------------------------

    public static TheoryData<SelectionCombineMode> StripModes =>
        new(
            SelectionCombineMode.Replace,
            SelectionCombineMode.Add,
            SelectionCombineMode.Subtract,
            SelectionCombineMode.Intersect
        );

    [EditorTheory]
    [MemberData(nameof(StripModes))]
    public void A2_a_selection_tools_badge_is_the_resolved_combine_mode_and_agrees_with_the_hint(SelectionCombineMode strip)
    {
        var modes = new SelectionModeState { Mode = strip };
        IToolController[] tools =
        [
            new MarqueeToolController(ToolId.MarqueeRect, false, modes),
            new LassoToolController(ToolId.Lasso, false, modes),
            new LassoToolController(ToolId.PolygonLasso, true, modes),
            new WandToolController(ToolId.Wand, new WandOptionsViewModel(), modes),
        ];

        foreach (var tool in tools)
        foreach (var held in Chords)
        {
            var resolved = SelectionModeState.Resolve(strip, held);
            var cursor = tool.CursorFor(held, View, 1.0);

            Assert.NotNull(cursor);
            Assert.Equal(BadgeFor(resolved) is { } icon ? CursorGlyph.Icon(icon) : (CursorGlyph?)null, cursor.Value.Badge);

            var hint = tool.HintFor(held);
            switch (resolved)
            {
                case SelectionCombineMode.Add:
                    Assert.Contains("add to the selection", hint);
                    break;
                case SelectionCombineMode.Subtract:
                    Assert.Contains("subtract from the selection", hint);
                    break;
                case SelectionCombineMode.Intersect:
                    Assert.Contains("intersect with the selection", hint);
                    break;
                default:
                    Assert.Contains("make a selection", hint);
                    break;
            }
        }
    }

    // ---- A3 (neg) ------------------------------------------------------------------------------------------

    [EditorFact]
    public void A3_shift_pressed_during_a_replace_marquee_drag_shows_no_badge()
    {
        var tool = new MarqueeToolController(ToolId.MarqueeRect, false, new SelectionModeState());
        tool.Activate(SelectionContext());
        tool.PointerDown(At(10, 10));

        foreach (var held in Chords)
            Assert.Equal(Cross(), tool.CursorFor(held, View, 1.0));
    }

    [EditorFact]
    public void A3_a_badge_latched_at_press_survives_the_key_being_released()
    {
        var tool = new MarqueeToolController(ToolId.MarqueeRect, false, new SelectionModeState());
        tool.Activate(SelectionContext());
        tool.PointerDown(At(10, 10, KeyModifiers.Shift));

        Assert.Equal(Cross(IconKind.Plus), tool.CursorFor(KeyModifiers.None, View, 1.0));
    }

    private static MoveToolController ActiveMove()
    {
        var tool = new MoveToolController(ToolId.Move, new MoveOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => View,
                _ => { },
                new ToolColorState(),
                () => null,
                () => new LayerId(1),
                () => new FakeSelectionPort(),
                () => new FakeTransformPort()
            )
        );
        return tool;
    }

    [EditorFact]
    public void A3_alt_released_during_a_move_duplicate_drag_keeps_the_copy_badge()
    {
        var tool = ActiveMove();
        tool.PointerDown(At(10, 10, KeyModifiers.Alt));

        var copy = Icon(IconKind.MousePointer2, 4, 4.7f, IconKind.Copy);
        foreach (var held in Chords)
            Assert.Equal(copy, tool.CursorFor(held, View, 1.0));
    }

    [EditorFact]
    public void A3_alt_pressed_during_a_plain_move_drag_shows_no_badge()
    {
        var tool = ActiveMove();
        tool.PointerDown(At(10, 10));

        foreach (var held in Chords)
            Assert.Equal(Icon(IconKind.MousePointer2, 4, 4.7f), tool.CursorFor(held, View, 1.0));
    }

    [EditorFact]
    public void A3_on_the_canvas_a_shift_press_mid_drag_neither_rebuilds_nor_reapplies_the_cursor()
    {
        var held = KeyModifiers.None;
        using var rig = new Rig(() => held);
        var tool = new MarqueeToolController(ToolId.MarqueeRect, false, new SelectionModeState());
        tool.Activate(SelectionContext());
        rig.Canvas.ActiveTool = tool;
        rig.Canvas.HandleMouseMove(50, 50);
        rig.Canvas.HandleMouseDown(MouseButton.Left, 50, 50);
        var cursorAtPress = rig.Canvas.CustomCursor;
        int built = rig.Built.Count,
            applied = rig.Applied.Count;

        held = KeyModifiers.Shift;
        rig.Canvas.HandleModifierKeysChanged();

        Assert.Same(cursorAtPress, rig.Canvas.CustomCursor);
        Assert.Equal(built, rig.Built.Count);
        Assert.Equal(applied, rig.Applied.Count);
        Assert.Equal(Cross(), rig.Built[^1]);
    }

    // ---- A4 ------------------------------------------------------------------------------------------------

    // At scale 1 a 20 px tip has a 10 DIP radius. At scale 0.1 it has 1 DIP, below the 3 DIP minimum.
    private static readonly CanvasViewState Far = new(0.1, new PointD(0, 0));

    public static TheoryData<ToolId> BrushLikeTools =>
        new(ToolId.Brush, ToolId.Pencil, ToolId.Eraser, ToolId.Clone, ToolId.HealingBrush);

    private static ToolCursor ExpectedTip(ToolId id) =>
        id switch
        {
            ToolId.Brush => Icon(IconKind.Brush, 3, 21),
            ToolId.Pencil => Icon(IconKind.Pencil, 2, 22),
            ToolId.Eraser => Icon(IconKind.Eraser, 5, 19),
            ToolId.Clone => new ToolCursor(CursorGlyph.Painted(EditorGlyphs.CloneStamp), new PointF(12, 21)),
            _ => new ToolCursor(CursorGlyph.Painted(EditorGlyphs.Healing), new PointF(12, 12)),
        };

    private static int OutlinesDrawn(IToolController tool, CanvasViewState view, double dpi)
    {
        var dc = new RecordingDrawingContext();
        tool.PaintOverlay(dc, view, dpi);
        return dc.Calls.OfType<RecordingDrawingContext.Ellipse>().Count();
    }

    [EditorTheory]
    [MemberData(nameof(BrushLikeTools))]
    public void A4_a_painting_tool_shows_outline_plus_cross_unclamped_and_only_its_glyph_clamped(ToolId id)
    {
        using var manager = NewManager();
        manager.Select(id);
        var tool = manager.Active;
        ((BrushOptionsViewModel)tool.Options!).Size = 20;
        tool.PointerMove(Hover(50, 50));

        Assert.Equal(Cross(), tool.CursorFor(KeyModifiers.None, View, 1.0));
        Assert.Equal(1, OutlinesDrawn(tool, View, 1.0));

        Assert.Equal(ExpectedTip(id), tool.CursorFor(KeyModifiers.None, Far, 1.0));
        Assert.Equal(0, OutlinesDrawn(tool, Far, 1.0));
    }

    [EditorTheory]
    [MemberData(nameof(BrushLikeTools))]
    public void A4_the_clamp_boundary_is_a_three_dip_radius_after_dividing_by_dpi(ToolId id)
    {
        using var manager = NewManager();
        manager.Select(id);
        var tool = manager.Active;
        var options = (BrushOptionsViewModel)tool.Options!;

        options.Size = 6; // radius 3 DIP: not below the minimum
        Assert.Equal(Cross(), tool.CursorFor(KeyModifiers.None, View, 1.0));
        options.Size = 5.9;
        Assert.Equal(ExpectedTip(id), tool.CursorFor(KeyModifiers.None, View, 1.0));

        options.Size = 20; // radius 10 physical px is 2.5 DIP at a 4x display
        Assert.Equal(ExpectedTip(id), tool.CursorFor(KeyModifiers.None, View, 4.0));
        Assert.Equal(Cross(), tool.CursorFor(KeyModifiers.None, View, 3.0));
    }

    [EditorFact]
    public void A4_spot_heal_decides_on_its_heal_radius_not_its_brush_radius()
    {
        using var manager = NewManager();
        manager.Select(ToolId.SpotHeal);
        var tool = manager.Active;
        var options = (SpotHealOptionsViewModel)tool.Options!;
        options.Size = 8;
        options.Hardness = 0;
        double brushRadius = options.Size / 2.0;
        double healRadius = SpotHeal.HealRadius(brushRadius, 0f);
        Assert.True(healRadius > brushRadius * 1.01, "a soft spot heal must reach beyond its brush radius");
        tool.PointerMove(Hover(50, 50));

        // The brush radius is below 3 DIP here but the heal radius is not: the outline and cross show.
        var between = new CanvasViewState(3.01 / healRadius, new PointD(0, 0));
        Assert.True(brushRadius * between.Scale < 3.0);
        Assert.Equal(Cross(), tool.CursorFor(KeyModifiers.None, between, 1.0));
        Assert.Equal(1, OutlinesDrawn(tool, between, 1.0));

        var below = new CanvasViewState(2.9 / healRadius, new PointD(0, 0));
        var healing = new ToolCursor(CursorGlyph.Painted(EditorGlyphs.Healing), new PointF(12, 12));
        Assert.Equal(healing, tool.CursorFor(KeyModifiers.None, below, 1.0));
        Assert.Equal(0, OutlinesDrawn(tool, below, 1.0));
    }

    // ---- A6 ------------------------------------------------------------------------------------------------

    [EditorTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A6_a_shift_press_with_the_pointer_still_shows_the_add_badge_and_applies_it(bool canvasHasFocus)
    {
        var held = KeyModifiers.None;
        using var rig = new Rig(() => held);
        using var manager = NewManager();
        manager.Select(ToolId.MarqueeRect);
        rig.Canvas.ActiveTool = manager.Active;
        rig.Canvas.SelectionModes = manager.SelectionModes;
        if (canvasHasFocus)
            rig.Canvas.HandleGotFocus();
        else
            rig.Canvas.HandleLostFocus();
        rig.Canvas.HandleMouseMove(50, 50);
        var atRest = rig.Canvas.CustomCursor;
        int applied = rig.Applied.Count;

        held = KeyModifiers.Shift;
        rig.Canvas.HandleModifierKeysChanged();

        Assert.Equal(Cross(IconKind.Plus), rig.Built[^1]);
        Assert.NotNull(rig.Canvas.CustomCursor);
        Assert.NotSame(atRest, rig.Canvas.CustomCursor);
        Assert.Same(rig.Cache.Get(Cross(IconKind.Plus), CustomCursor.SystemSize(1.0)), rig.Canvas.CustomCursor);
        Assert.Equal(applied + 1, rig.Applied.Count);
    }

    // ---- A7 (the canvas half; the window half is in the Win32UI acceptance file) ----------------------------

    [EditorFact]
    public void A7_an_alt_press_swaps_zoom_in_for_zoom_out_with_no_pointer_move_and_the_release_swaps_back()
    {
        var held = KeyModifiers.None;
        using var rig = new Rig(() => held);
        using var manager = NewManager();
        manager.Select(ToolId.Zoom);
        rig.Canvas.ActiveTool = manager.Active;
        rig.Canvas.HandleMouseMove(50, 50);
        var zoomIn = rig.Canvas.CustomCursor;
        Assert.Same(rig.Cache.Get(Icon(IconKind.ZoomIn, 11, 11), CustomCursor.SystemSize(1.0)), zoomIn);
        int applied = rig.Applied.Count;

        held = KeyModifiers.Alt;
        rig.Canvas.HandleModifierKeysChanged();
        var zoomOut = rig.Canvas.CustomCursor;

        Assert.Equal(Icon(IconKind.ZoomOut, 11, 11), rig.Built[^1]);
        Assert.NotSame(zoomIn, zoomOut);
        Assert.Equal(applied + 1, rig.Applied.Count);

        held = KeyModifiers.None;
        rig.Canvas.HandleModifierKeysChanged();

        Assert.Same(zoomIn, rig.Canvas.CustomCursor);
        Assert.Equal(applied + 2, rig.Applied.Count);
    }

    // ---- A8 ------------------------------------------------------------------------------------------------

    [EditorFact]
    public async Task A8_the_bracket_keys_re_resolve_the_cursor_without_a_pointer_move()
    {
        var dispatcher = new CommandDispatcher();
        using var rig = new Rig();
        using var manager = NewManager(dispatcher);
        manager.Attach();
        manager.Select(ToolId.Brush);
        ((BrushOptionsViewModel)manager.Active.Options!).Size = 7; // radius 3.5 DIP at scale 1
        rig.Canvas.ActiveTool = manager.Active;
        rig.Canvas.RefreshCursor();
        Assert.Equal(Cross(), rig.Built[^1]);
        int applied = rig.Applied.Count;

        await dispatcher.InvokeAsync(CommandId.BrushSmaller); // 5.6 px: radius 2.8 DIP

        Assert.Equal(Icon(IconKind.Brush, 3, 21), rig.Built[^1]);
        Assert.Equal(applied + 1, rig.Applied.Count);

        await dispatcher.InvokeAsync(CommandId.BrushLarger); // 7 px again

        Assert.Same(rig.Cache.Get(Cross(), CustomCursor.SystemSize(1.0)), rig.Canvas.CustomCursor);
        Assert.Equal(applied + 2, rig.Applied.Count);
    }

    [EditorFact]
    public void A8_changing_the_selection_strip_mode_re_resolves_the_cursor_without_a_pointer_move()
    {
        using var rig = new Rig();
        using var manager = NewManager();
        manager.Select(ToolId.MarqueeRect);
        rig.Canvas.ActiveTool = manager.Active;
        rig.Canvas.SelectionModes = manager.SelectionModes;
        rig.Canvas.RefreshCursor();
        Assert.Equal(Cross(), rig.Built[^1]);
        int applied = rig.Applied.Count;

        manager.SelectionModes.Mode = SelectionCombineMode.Subtract;

        Assert.Equal(Cross(IconKind.Minus), rig.Built[^1]);
        Assert.Equal(applied + 1, rig.Applied.Count);
    }

    // ---- A9 (the canvas half; ApplyCursorNow itself is in the Win32UI acceptance file) ------------------------

    private sealed class SilentTool(CustomCursor? custom, CursorType stock) : IToolController
    {
        public ToolId Id => ToolId.Eyedropper;

        public CustomCursor? Cursor => custom;

        public CursorType SystemCursor => stock;

        public ToolOptionsViewModel? Options => null;

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) { }

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e) { }

        public bool HandleKey(in KeyChord chord) => false;

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }

    [EditorFact]
    public void A9_a_tool_that_describes_no_cursor_shows_its_own_custom_cursor_and_stock_type()
    {
        using var rig = new Rig();
        using var own = Tiny();
        rig.Canvas.ActiveTool = new SilentTool(own, CursorType.SizeAll);

        rig.Canvas.RefreshCursor();
        rig.Canvas.HandleMouseMove(50, 50);

        Assert.Same(own, rig.Canvas.CustomCursor);
        Assert.Equal(CursorType.SizeAll, rig.Canvas.Cursor);
        Assert.Empty(rig.Built);
    }

    [EditorFact]
    public void A9_a_tool_with_neither_description_nor_custom_cursor_shows_its_stock_cursor()
    {
        using var rig = new Rig();
        rig.Canvas.ActiveTool = new SilentTool(null, CursorType.Hand);

        rig.Canvas.RefreshCursor();

        Assert.Null(rig.Canvas.CustomCursor);
        Assert.Equal(CursorType.Hand, rig.Canvas.Cursor);
        Assert.Empty(rig.Built);
    }

    [EditorFact]
    public void A9_the_type_tool_and_a_canvas_with_no_tool_keep_todays_cursors()
    {
        using var rig = new Rig();
        using var manager = NewManager();
        manager.Select(ToolId.Type);
        rig.Canvas.ActiveTool = manager.Active;
        rig.Canvas.RefreshCursor();
        Assert.Null(rig.Canvas.CustomCursor);
        Assert.Equal(CursorType.IBeam, rig.Canvas.Cursor);

        rig.Canvas.ActiveTool = null;
        rig.Canvas.RefreshCursor();
        Assert.Null(rig.Canvas.CustomCursor);
        Assert.Equal(CursorType.Arrow, rig.Canvas.Cursor);
        Assert.Empty(rig.Built);
    }

    // ---- A10 (neg) -----------------------------------------------------------------------------------------

    [EditorFact]
    public void A10_repeated_pointer_moves_with_an_unchanged_description_build_nothing_and_apply_nothing()
    {
        var held = KeyModifiers.None;
        using var rig = new Rig(() => held);
        using var manager = NewManager();
        manager.Select(ToolId.Zoom);
        rig.Canvas.ActiveTool = manager.Active;
        rig.Canvas.HandleMouseMove(50, 50);
        var shown = rig.Canvas.CustomCursor;
        Assert.NotNull(shown);
        Assert.Single(rig.Built);
        Assert.Single(rig.Applied);

        for (int i = 1; i <= 20; i++)
            rig.Canvas.HandleMouseMove(50 + i, 50 + i);

        Assert.Single(rig.Built);
        Assert.Single(rig.Applied);
        Assert.Same(shown, rig.Canvas.CustomCursor);
        Assert.Equal(CursorType.Cross, rig.Canvas.Cursor);

        held = KeyModifiers.Alt; // the same rig does notice a real change
        rig.Canvas.HandleMouseMove(80, 80);
        Assert.Equal(2, rig.Built.Count);
        Assert.Equal(2, rig.Applied.Count);
    }

    [EditorFact]
    public void A10_repeated_refreshes_with_an_unchanged_description_build_nothing_and_apply_nothing()
    {
        using var rig = new Rig();
        using var manager = NewManager();
        manager.Select(ToolId.Eyedropper);
        rig.Canvas.ActiveTool = manager.Active;

        for (int i = 0; i < 10; i++)
            rig.Canvas.RefreshCursor();

        Assert.Single(rig.Built);
        Assert.Single(rig.Applied);
    }

    [EditorFact]
    public void A10_the_cache_returns_the_same_instance_for_the_same_key_and_another_for_another_key()
    {
        var cache = new ToolCursorCache((_, _) => Tiny());
        var wand = Icon(IconKind.Wand, 15, 9);

        var first = cache.Get(wand, 32);
        var second = cache.Get(wand, 32);

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal(1, cache.BuildCountForTest);
        Assert.NotSame(first, cache.Get(wand, 48));
        Assert.NotSame(first, cache.Get(Icon(IconKind.Wand, 15, 9, IconKind.Plus), 32));
        Assert.Equal(3, cache.BuildCountForTest);
    }

    [EditorFact]
    public void A10_the_real_cache_builds_a_cursor_once_per_key()
    {
        var cache = new ToolCursorCache();
        var wand = Icon(IconKind.Wand, 15, 9);

        var first = cache.Get(wand, 32);
        var second = cache.Get(wand, 32);

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal(1, cache.BuildCountForTest);
    }

    // ---- A12 -----------------------------------------------------------------------------------------------

    [EditorFact]
    public void A12_space_held_pans_with_the_open_hand_glyph_from_the_cache()
    {
        bool space = false;
        using var rig = new Rig(space: () => space);
        using var manager = NewManager();
        manager.Select(ToolId.Wand);
        rig.Canvas.ActiveTool = manager.Active;
        rig.Canvas.HandleMouseMove(50, 50);

        space = true;
        rig.Canvas.HandleMouseMove(51, 50);

        Assert.Equal(Icon(IconKind.Hand, 12, 12), rig.Built[^1]);
        Assert.Same(rig.Cache.Get(Icon(IconKind.Hand, 12, 12), CustomCursor.SystemSize(1.0)), rig.Canvas.CustomCursor);

        space = false;
        rig.Canvas.HandleMouseMove(52, 50);

        Assert.Same(rig.Cache.Get(Icon(IconKind.Wand, 15, 9), CustomCursor.SystemSize(1.0)), rig.Canvas.CustomCursor);
    }

    [EditorFact]
    public void A12_a_middle_button_pan_shows_the_grabbing_hand_glyph_from_the_cache()
    {
        using var rig = new Rig();
        using var manager = NewManager();
        manager.Select(ToolId.Wand);
        rig.Canvas.ActiveTool = manager.Active;
        rig.Canvas.HandleMouseMove(50, 50);

        rig.Canvas.HandleMouseDown(MouseButton.Middle, 50, 50);

        Assert.Equal(Icon(IconKind.HandGrab, 12, 12), rig.Built[^1]);
        Assert.Same(rig.Cache.Get(Icon(IconKind.HandGrab, 12, 12), CustomCursor.SystemSize(1.0)), rig.Canvas.CustomCursor);

        rig.Canvas.HandleMouseUp(MouseButton.Middle, 50, 50);

        Assert.Same(rig.Cache.Get(Icon(IconKind.Wand, 15, 9), CustomCursor.SystemSize(1.0)), rig.Canvas.CustomCursor);
    }

    [EditorFact]
    public void A12_the_hand_tool_grabs_while_dragging()
    {
        var hand = new HandToolController();

        Assert.Equal(Icon(IconKind.Hand, 12, 12), hand.CursorFor(KeyModifiers.None, View, 1.0));
        hand.PointerDown(At(10, 10));
        Assert.Equal(Icon(IconKind.HandGrab, 12, 12), hand.CursorFor(KeyModifiers.None, View, 1.0));
        hand.PointerUp(At(10, 10));
        Assert.Equal(Icon(IconKind.Hand, 12, 12), hand.CursorFor(KeyModifiers.None, View, 1.0));
    }

    // ---- the shipped composition (workspace), for A6 and A8 ---------------------------------------------------

    [EditorFact]
    public async Task A6_in_a_workspace_a_shift_press_over_the_canvas_swaps_to_the_add_badge()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var held = KeyModifiers.None;
        workspace.Canvas.ModifierProbe = () => held;
        workspace.Tools.Select(ToolId.Hand);
        workspace.Tools.Select(ToolId.MarqueeRect);
        workspace.Canvas.HandleLostFocus();
        workspace.Canvas.HandleMouseMove(50, 50);
        var size = CustomCursor.SystemSize(1.0);
        Assert.NotNull(workspace.Canvas.CustomCursor);
        Assert.Same(ToolCursorCache.Shared.Get(Cross(), size), workspace.Canvas.CustomCursor);

        held = KeyModifiers.Shift;
        workspace.Canvas.HandleModifierKeysChanged();

        Assert.NotNull(workspace.Canvas.CustomCursor);
        Assert.Same(ToolCursorCache.Shared.Get(Cross(IconKind.Plus), size), workspace.Canvas.CustomCursor);
    }

    [EditorFact]
    public async Task A8_in_a_workspace_the_strip_mode_re_badges_the_cursor_without_a_pointer_move()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.Tools.Select(ToolId.Hand);
        workspace.Tools.Select(ToolId.MarqueeRect);
        workspace.Canvas.HandleMouseMove(50, 50);
        var size = CustomCursor.SystemSize(1.0);

        workspace.Tools.SelectionModes.Mode = SelectionCombineMode.Intersect;

        Assert.NotNull(workspace.Canvas.CustomCursor);
        Assert.Same(ToolCursorCache.Shared.Get(Cross(IconKind.X), size), workspace.Canvas.CustomCursor);
    }
}
