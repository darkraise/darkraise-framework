namespace Darkraise.Win32UIDemo.Demos;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;
using Rect = Darkraise.Win32UI.Layout.Rectangle;

// Live specimens of the design-system.md §3 colour tokens.
//
// Every specimen resolves its colour from Tokens (== ThemeManager.Current) inside OnPaintContent,
// never in a constructor or field. That is load-bearing, not stylistic: AppShell caches one page
// instance per key and reuses it across navigations, so a colour read at build time would survive a
// theme switch and display a stale value. Keep the token reads where they are.
internal static class TokenGalleryDemos
{
    // Row geometry, shared by TokenRow and ConstantRow so the columns line up across sections.
    // Sized to fit the demo shell's content column at the default window width.
    private const int RowW = 596;
    private const int NameX = 82;

    // Wide enough for the longest token name on the page, "AccentBorderFor(Destructive)".
    private const int NameW = 210;
    private const int ValueX = 300;
    private const int ValueW = 110;
    private const int NoteX = 416;

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Token Gallery",
            IconKind.SwatchBook,
            () =>
                Page(
                    "Token Gallery",
                    "Live specimens of every design-system.md §3 colour token. Each swatch resolves from the active "
                        + "ThemeManager tokens as it paints, so switching mode, accent, or radius restyles this page in "
                        + "place — no reload.",
                    Build()
                )
        );
        yield return new Entry(
            "Token Steps",
            IconKind.Layers,
            () =>
                Page(
                    "Token Steps",
                    "The hover and press fill a control takes on each host surface, resolved from the active tokens as "
                        + "it paints. A press is a held state, so this page is where the step is looked at in a capture.",
                    BuildStateSteps()
                )
        );
    }

    private static Control Build()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(BuildSurfaces());
        stack.Add(BuildForeground());
        stack.Add(BuildBorders());
        stack.Add(BuildRamps());
        stack.Add(BuildChartColors());
        stack.Add(BuildDerived());
        stack.Add(BuildScrims());
        stack.Add(BuildConstants());
        return stack;
    }

    // ── §3.1 Surfaces — the raise ladder ──────────────────────────────────────

    private static Control BuildSurfaces() =>
        Section(
            "§3.1 Surfaces — the raise ladder",
            new TokenRow("SurfaceSunken", t => t.SurfaceSunken, Specimen.Fill, "Recessed wells, scroll tracks"),
            new TokenRow("SurfaceBase", t => t.SurfaceBase, Specimen.Fill, "Page / window background"),
            new TokenRow("SurfaceSidebar", t => t.SurfaceSidebar, Specimen.Fill, "Navigation rails"),
            new TokenRow("SurfaceHeader", t => t.SurfaceHeader, Specimen.Fill, "Toolbar, menubar, statusbar"),
            new TokenRow("SurfaceRaised", t => t.SurfaceRaised, Specimen.Fill, "Cards, dialogs, raised popups"),
            new TokenRow("SurfaceOverlay", t => t.SurfaceOverlay, Specimen.Fill, "Menus, dropdowns, popovers"),
            new TokenRow("Surface1", t => t.Surface1, Specimen.Fill, "Step 1 — subtle hover on base"),
            new TokenRow("Surface2", t => t.Surface2, Specimen.Fill, "Step 2 — hover on raised"),
            new TokenRow("Surface3", t => t.Surface3, Specimen.Fill, "Step 3 — overlay hover, pressed"),
            Note("Hover must land at least one visible step above its host — on SurfaceOverlay hosts that means Surface3.")
        );

    // ── §3.1 State steps — hover and press per host ───────────────────────────

    private static Control BuildStateSteps() =>
        Section(
            "§3.1 Hover and press per host",
            new StepRow("Base", SurfaceLevel.Base, t => t.SurfaceBase, captions: true),
            new StepRow("Header", SurfaceLevel.Header, t => t.SurfaceHeader),
            new StepRow("Sunken", SurfaceLevel.Sunken, t => t.SurfaceSunken),
            new StepRow("Sidebar", SurfaceLevel.Sidebar, t => t.SurfaceSidebar),
            new StepRow("Raised", SurfaceLevel.Raised, t => t.SurfaceRaised),
            new StepRow("Overlay", SurfaceLevel.Overlay, t => t.SurfaceOverlay),
            new StepRow("Surface2", SurfaceLevel.Surface2, t => t.Surface2),
            new StepRow("Surface3", SurfaceLevel.Surface3, t => t.Surface3),
            Note(
                "HoverStepFor and PressStepFor painted as borderless fills on their host, the way a ghost control paints them. "
                    + "Each ratio is the contrast of a step against the one before it; a step below 1.04:1 does not read as a step."
            )
        );

    // ── §3.2 Foreground ───────────────────────────────────────────────────────

    private static Control BuildForeground() =>
        Section(
            "§3.2 Foreground",
            new TokenRow("Foreground", t => t.Foreground, Specimen.Text, "Primary text and glyphs"),
            new TokenRow("ForegroundMuted", t => t.ForegroundMuted, Specimen.Text, "Secondary text, descriptions"),
            new TokenRow("ForegroundSubtle", t => t.ForegroundSubtle, Specimen.Text, "Placeholders, disabled hints"),
            Note(
                "Anything meant to be seen uses a Foreground* token — never Border* or Surface*, which vanish against a nearby surface."
            )
        );

    // ── §3.3 Borders ──────────────────────────────────────────────────────────

    private static Control BuildBorders() =>
        Section(
            "§3.3 Borders",
            new TokenRow("BorderSubtle", t => t.BorderSubtle, Specimen.Border, "Row dividers, chrome lines"),
            new TokenRow("Border", t => t.Border, Specimen.Border, "Inputs, cards, popovers"),
            new TokenRow("BorderHover", t => t.BorderHover, Specimen.Border, "Hovered bordered interactives"),
            new TokenRow("ControlBorder", t => t.ControlBorder, Specimen.Border, "An input's own outline"),
            new TokenRow("ControlBorderHover", t => t.ControlBorderHover, Specimen.Border, "An input's outline, hovered"),
            new TokenRow("BorderFocus", t => t.BorderFocus, Specimen.Border, "Focused outline — accent"),
            Note(
                "All structural borders are 1px. The only thicker strokes are the 2px active-tab underline and the 3px focus halo."
            )
        );

    // ── §3.4 Accent and semantics ─────────────────────────────────────────────

    private static Control BuildRamps() =>
        Section(
            "§3.4 Accent and semantics",
            new RampRow("Primary", t => t.Primary, captions: true),
            new RampRow("Destructive", t => t.Destructive),
            new RampRow("Warning", t => t.Warning),
            new RampRow("Success", t => t.Success),
            new RampRow("Info", t => t.Info),
            Note(
                "Each chip prints its own hex in that set's on-color foreground, so the §3.4 on-color rule is legible "
                    + "or visibly broken. Hover = base +8% HSL lightness, pressed = base −15%; subtle = base @14% over the host."
            )
        );

    // ── §3.5 Chart colors ─────────────────────────────────────────────────────

    private static Control BuildChartColors() =>
        Section(
            "§3.5 Chart colors",
            new TokenRow("ChartColors[0]", t => t.ChartColors[0], Specimen.Fill, "Tracks the active accent"),
            new TokenRow("ChartColors[1]", t => t.ChartColors[1], Specimen.Fill, "Indigo — offset off Info"),
            new TokenRow("ChartColors[2]", t => t.ChartColors[2], Specimen.Fill, "Violet"),
            new TokenRow("ChartColors[3]", t => t.ChartColors[3], Specimen.Fill, "Gold — offset off Warning"),
            new TokenRow("ChartColors[4]", t => t.ChartColors[4], Specimen.Fill, "Rose"),
            Note("No chart slot may equal a semantic hue. Never use chart colors for UI states.")
        );

    // ── §3.6 Derived state tokens ─────────────────────────────────────────────

    private static Control BuildDerived() =>
        Section(
            "§3.6 Derived state tokens",
            new TokenRow("SelectionFill", t => t.SelectionFill, Specimen.Overlay, "Selected / current / open"),
            new TokenRow("TextSelectionFill", t => t.TextSelectionFill, Specimen.Overlay, "Band behind selected text"),
            new TokenRow("SubtleHoverFill", t => t.SubtleHoverFill, Specimen.Overlay, "Ghost / close-button hover"),
            new TokenRow("HighlightFill", t => t.HighlightFill, Specimen.Overlay, "Highlight, find matches"),
            // The on-color washes composite over a solid accent fill (caption strip, active-tab
            // label), not over a neutral surface — so their host chip is Primary.Base.
            new TokenRow(
                "OnColorHoverOverlay",
                t => t.OnColorHoverOverlay,
                Specimen.Overlay,
                "Hover wash on on-color",
                t => t.Primary.Base
            ),
            new TokenRow(
                "OnColorPressedOverlay",
                t => t.OnColorPressedOverlay,
                Specimen.Overlay,
                "Pressed wash on on-color",
                t => t.Primary.Base
            ),
            new TokenRow(
                "AccentBorderFor(Primary)",
                t => t.AccentBorderFor(t.Primary),
                Specimen.Border,
                "lerp(Border, base, 0.5)"
            ),
            new TokenRow(
                "AccentBorderFor(Destructive)",
                t => t.AccentBorderFor(t.Destructive),
                Specimen.Border,
                "lerp(Border, base, 0.5)"
            ),
            new TokenRow(
                "SelectionFillFor(Primary)",
                t => ThemeTokens.SelectionFillFor(t.Primary),
                Specimen.Overlay,
                "generalizes SelectionFill to any variant"
            ),
            new TokenRow(
                "SelectionFillFor(Destructive)",
                t => ThemeTokens.SelectionFillFor(t.Destructive),
                Specimen.Overlay,
                "generalizes SelectionFill to any variant"
            ),
            Note(
                "Alpha tokens are painted source-over their real host surface — the composite you see is the composite a control paints."
            )
        );

    // ── §3.6 Per-role scrims ──────────────────────────────────────────────────

    private static Control BuildScrims() =>
        Section(
            "§3.6 Per-role scrims",
            new TokenRow("ScrimOwnerDim", _ => ThemeTokens.ScrimOwnerDim, Specimen.Overlay, "Owner blocked by its modal"),
            new TokenRow("ScrimModalBackdrop", _ => ThemeTokens.ScrimModalBackdrop, Specimen.Overlay, "Modal-dialog backdrop"),
            new TokenRow("ScrimMediaHover", _ => ThemeTokens.ScrimMediaHover, Specimen.Overlay, "Over-media plate, hovered"),
            new TokenRow("ScrimMediaRest", _ => ThemeTokens.ScrimMediaRest, Specimen.Overlay, "Over-media plate at rest"),
            Note(
                "Deliberately black in both themes — a scrim darkens regardless of mode — and each role keeps its own "
                    + "alpha: the near-identical values are separate treatments, never unified."
            )
        );

    // ── §3.6 System constants ─────────────────────────────────────────────────

    private static Control BuildConstants() =>
        Section(
            "§3.6 System constants",
            new ConstantRow(
                "DisabledOpacity",
                t => ThemeTokens.DisabledOpacity.ToString("0.00"),
                ConstantSpecimen.Disabled,
                "Dim on content, fills, borders"
            ),
            new ConstantRow(
                "FocusHaloAlpha",
                t => ThemeTokens.FocusHaloAlpha.ToString("0.00"),
                ConstantSpecimen.Halo,
                "Alpha of the §6 focus halo"
            ),
            new ConstantRow(
                "FocusHaloWidth",
                t => $"{ThemeTokens.FocusHaloWidth:0}px",
                ConstantSpecimen.Halo,
                "Width, drawn outside the bounds"
            ),
            Note("Fixed in every theme — they do not vary by accent or mode — but still named so no control writes the literal.")
        );

    private static Label Note(string text) =>
        new()
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            Wrap = true,
            Width = RowW,
        };

    private static string Hex(Color c) =>
        c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.R:X2}{c.G:X2}{c.B:X2} α{c.A}·{c.A / 255f * 100f:0}%";

    // Name, resolved value, and role — the three text columns every row shares.
    private static void PaintLabels(IDrawingContext ctx, Rect area, ThemeTokens t, string name, string value, string note)
    {
        ctx.DrawText(
            name,
            ThemeTokens.FontFamilyMono,
            t.FontSizeSm,
            0,
            t.Foreground,
            area.X + NameX,
            area.Y,
            NameW,
            area.Height,
            0,
            1,
            false,
            true
        );
        ctx.DrawText(
            value,
            ThemeTokens.FontFamilyMono,
            t.FontSizeCaption,
            0,
            t.ForegroundMuted,
            area.X + ValueX,
            area.Y,
            ValueW,
            area.Height,
            0,
            1,
            false,
            true
        );
        ctx.DrawText(
            note,
            t.FontFamily,
            t.FontSizeCaption,
            0,
            t.ForegroundMuted,
            area.X + NoteX,
            area.Y,
            area.Width - NoteX,
            area.Height,
            0,
            1,
            false,
            true
        );
    }

    // ── Specimen controls ─────────────────────────────────────────────────────

    private enum Specimen
    {
        /// <summary>The colour itself, as a filled chip.</summary>
        Fill,

        /// <summary>A text sample set in the colour — the way a foreground token is actually consumed.</summary>
        Text,

        /// <summary>A 1px outline in the colour.</summary>
        Border,

        /// <summary>An alpha colour composited source-over its host surface.</summary>
        Overlay,
    }

    /// <summary>One token: a live specimen chip, the token's name, its resolved hex, and its role.</summary>
    private sealed class TokenRow : Control
    {
        private const int ChipW = 72;
        private const int ChipH = 26;

        private readonly string _name;
        private readonly Func<ThemeTokens, Color> _pick;
        private readonly Specimen _kind;
        private readonly string _note;
        private readonly Func<ThemeTokens, Color>? _host;

        public TokenRow(
            string name,
            Func<ThemeTokens, Color> pick,
            Specimen kind,
            string note,
            Func<ThemeTokens, Color>? host = null
        )
        {
            _name = name;
            _pick = pick;
            _kind = kind;
            _note = note;
            _host = host;
            Width = RowW;
            Height = 32;
        }

        protected override void OnPaintContent(IDrawingContext ctx, Rect area)
        {
            var t = Tokens;
            var color = _pick(t);
            float y = area.Y + ((area.Height - ChipH) / 2f);
            float r = MathF.Min(t.RadiusSm, ChipH / 2f);

            switch (_kind)
            {
                case Specimen.Fill:
                    ctx.FillRoundedRect(area.X, y, ChipW, ChipH, r, color);
                    ctx.DrawRoundedRect(area.X + 0.5f, y + 0.5f, ChipW - 1, ChipH - 1, r, t.Border);
                    break;

                case Specimen.Text:
                    ctx.DrawText("Sample Aa", t.FontFamily, t.FontSizeSm, 0, color, area.X, y, ChipW, ChipH, 0, 1);
                    break;

                case Specimen.Border:
                    ctx.DrawRoundedRect(area.X + 0.5f, y + 0.5f, ChipW - 1, ChipH - 1, r, color);
                    break;

                case Specimen.Overlay:
                    var host = (_host ?? (tk => tk.SurfaceRaised))(t);
                    ctx.FillRoundedRect(area.X, y, ChipW, ChipH, r, host);
                    ctx.FillRoundedRect(area.X, y, ChipW, ChipH, r, color);
                    ctx.DrawRoundedRect(area.X + 0.5f, y + 0.5f, ChipW - 1, ChipH - 1, r, t.Border);
                    break;
            }

            PaintLabels(ctx, area, t, _name, Hex(color), _note);
        }
    }

    /// <summary>One semantic <see cref="ColorSet"/>: base, hover, pressed, on-color, and the §3.4 subtle recipe.</summary>
    private sealed class RampRow : Control
    {
        private const int ChipW = 94;
        private const int ChipH = 26;
        private const int Gap = 6;
        private const int NameCol = 96;

        private static readonly string[] Captions = ["base", "hover", "pressed", "on-color", "subtle @14%"];

        private readonly string _name;
        private readonly Func<ThemeTokens, ColorSet> _pick;
        private readonly bool _captions;

        public RampRow(string name, Func<ThemeTokens, ColorSet> pick, bool captions = false)
        {
            _name = name;
            _pick = pick;
            _captions = captions;
            Width = NameCol + (5 * ChipW) + (4 * Gap);
            Height = captions ? 48 : 30;
        }

        protected override void OnPaintContent(IDrawingContext ctx, Rect area)
        {
            var t = Tokens;
            var set = _pick(t);
            float y = area.Y + area.Height - ChipH - 2;
            float r = MathF.Min(t.RadiusSm, ChipH / 2f);

            if (_captions)
            {
                for (int i = 0; i < Captions.Length; i++)
                {
                    ctx.DrawText(
                        Captions[i],
                        t.FontFamily,
                        t.FontSizeCaption,
                        0,
                        t.ForegroundMuted,
                        area.X + NameCol + (i * (ChipW + Gap)),
                        area.Y,
                        ChipW,
                        16,
                        1,
                        1
                    );
                }
            }

            ctx.DrawText(
                _name,
                ThemeTokens.FontFamilyMono,
                t.FontSizeSm,
                0,
                t.Foreground,
                area.X,
                y,
                NameCol - Gap,
                ChipH,
                0,
                1,
                false,
                true
            );

            void Chip(int index, Color fill, string text, Color textColor)
            {
                float x = area.X + NameCol + (index * (ChipW + Gap));
                ctx.FillRoundedRect(x, y, ChipW, ChipH, r, fill);
                ctx.DrawRoundedRect(x + 0.5f, y + 0.5f, ChipW - 1, ChipH - 1, r, t.Border);
                ctx.DrawText(text, ThemeTokens.FontFamilyMono, t.FontSizeCaption, 0, textColor, x, y, ChipW, ChipH, 1, 1);
            }

            Chip(0, set.Base, Hex(set.Base), set.Foreground);
            Chip(1, set.Hover, Hex(set.Hover), set.Foreground);
            Chip(2, set.Pressed, Hex(set.Pressed), set.Foreground);
            Chip(3, set.Base, Hex(set.Foreground), set.Foreground);

            // Subtle recipe (§3.4): base @14% source-over the host surface, text in SubtleForegroundFor.
            float sx = area.X + NameCol + (4 * (ChipW + Gap));
            ctx.FillRoundedRect(sx, y, ChipW, ChipH, r, t.SurfaceRaised);
            ctx.FillRoundedRect(sx, y, ChipW, ChipH, r, set.Base.WithAlpha(36));
            ctx.DrawRoundedRect(sx + 0.5f, y + 0.5f, ChipW - 1, ChipH - 1, r, t.Border);
            ctx.DrawText(
                Hex(set.Base),
                ThemeTokens.FontFamilyMono,
                t.FontSizeCaption,
                0,
                ThemeTokens.SubtleForegroundFor(set),
                sx,
                y,
                ChipW,
                ChipH,
                1,
                1
            );
        }
    }

    /// <summary>One host surface with the hover and press fills a control resting on it takes.</summary>
    private sealed class StepRow : Control
    {
        private const int CellW = 94;
        private const int PlateH = 30;
        private const int Inset = 3;
        private const int NameCol = 96;
        private const int RatioGap = 10;
        private const int RatioW = 84;

        private static readonly string[] Captions = ["host", "hover", "press", "hover : host", "press : hover"];

        private readonly string _name;
        private readonly SurfaceLevel _host;
        private readonly Func<ThemeTokens, Color> _hostFill;
        private readonly bool _captions;

        public StepRow(string name, SurfaceLevel host, Func<ThemeTokens, Color> hostFill, bool captions = false)
        {
            _name = name;
            _host = host;
            _hostFill = hostFill;
            _captions = captions;
            Width = NameCol + (3 * CellW) + RatioGap + (2 * RatioW);
            Height = captions ? 52 : 34;
        }

        private static float ColumnX(Rect area, int index) =>
            index < 3 ? area.X + NameCol + (index * CellW) : area.X + NameCol + (3 * CellW) + RatioGap + ((index - 3) * RatioW);

        private static double Contrast(Color a, Color b)
        {
            double la = ColorHelper.GetLuminance(a);
            double lb = ColorHelper.GetLuminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        protected override void OnPaintContent(IDrawingContext ctx, Rect area)
        {
            var t = Tokens;
            var host = _hostFill(t);
            var hover = t.HoverStepFor(_host);
            var press = t.PressStepFor(_host);
            float y = area.Y + area.Height - PlateH - 2;
            float r = MathF.Min(t.RadiusSm, PlateH / 2f);

            if (_captions)
            {
                for (int i = 0; i < Captions.Length; i++)
                {
                    ctx.DrawText(
                        Captions[i],
                        t.FontFamily,
                        t.FontSizeCaption,
                        0,
                        t.ForegroundMuted,
                        ColumnX(area, i),
                        area.Y,
                        i < 3 ? CellW : RatioW,
                        16,
                        1,
                        1
                    );
                }
            }

            ctx.DrawText(
                _name,
                ThemeTokens.FontFamilyMono,
                t.FontSizeSm,
                0,
                t.Foreground,
                area.X,
                y,
                NameCol - 6,
                PlateH,
                0,
                1,
                false,
                true
            );

            float plateX = area.X + NameCol;
            ctx.FillRoundedRect(plateX, y, 3 * CellW, PlateH, r, host);
            ctx.DrawRoundedRect(plateX + 0.5f, y + 0.5f, (3 * CellW) - 1, PlateH - 1, r, t.Border);

            void Cell(int index, Color? fill, Color value)
            {
                float x = ColumnX(area, index);
                if (fill is { } f)
                    ctx.FillRoundedRect(x + Inset, y + Inset, CellW - (2 * Inset), PlateH - (2 * Inset), r, f);
                ctx.DrawText(
                    Hex(value),
                    ThemeTokens.FontFamilyMono,
                    t.FontSizeCaption,
                    0,
                    t.Foreground,
                    x,
                    y,
                    CellW,
                    PlateH,
                    1,
                    1
                );
            }

            Cell(0, null, host);
            Cell(1, hover, hover);
            Cell(2, press, press);

            void Ratio(int index, double ratio) =>
                ctx.DrawText(
                    $"{ratio:0.00}:1",
                    ThemeTokens.FontFamilyMono,
                    t.FontSizeCaption,
                    0,
                    t.ForegroundMuted,
                    ColumnX(area, index),
                    y,
                    RatioW,
                    PlateH,
                    1,
                    1
                );

            Ratio(3, Contrast(host, hover));
            Ratio(4, Contrast(hover, press));
        }
    }

    private enum ConstantSpecimen
    {
        /// <summary>An accent chip beside the same chip dimmed by DisabledOpacity.</summary>
        Disabled,

        /// <summary>An accent chip wearing the §6 focus halo.</summary>
        Halo,
    }

    /// <summary>One §3.6 system constant: a live specimen, the constant's name, and its resolved value.</summary>
    private sealed class ConstantRow : Control
    {
        private const int ChipW = 34;
        private const int ChipH = 24;

        private readonly string _name;
        private readonly Func<ThemeTokens, string> _value;
        private readonly ConstantSpecimen _kind;
        private readonly string _note;

        public ConstantRow(string name, Func<ThemeTokens, string> value, ConstantSpecimen kind, string note)
        {
            _name = name;
            _value = value;
            _kind = kind;
            _note = note;
            Width = RowW;
            Height = 36;
        }

        protected override void OnPaintContent(IDrawingContext ctx, Rect area)
        {
            var t = Tokens;
            float y = area.Y + ((area.Height - ChipH) / 2f);
            float r = MathF.Min(t.RadiusSm, ChipH / 2f);

            if (_kind == ConstantSpecimen.Disabled)
            {
                ctx.FillRoundedRect(area.X, y, ChipW, ChipH, r, t.Primary.Base);
                // PushOpacity is the mechanism VisualTreeRenderer applies to a disabled node.
                ctx.PushOpacity(ThemeTokens.DisabledOpacity);
                ctx.FillRoundedRect(area.X + ChipW + 4, y, ChipW, ChipH, r, t.Primary.Base);
                ctx.PopOpacity();
            }
            else
            {
                float hw = ThemeTokens.FocusHaloWidth;
                var halo = t.Primary.Base.WithAlpha((byte)Math.Clamp(ThemeTokens.FocusHaloAlpha * 255f, 0f, 255f));
                float hx = area.X + hw;
                ctx.DrawRoundedRect(hx - (hw / 2f), y - (hw / 2f), ChipW + hw, ChipH + hw, r + (hw / 2f), halo, hw);
                ctx.FillRoundedRect(hx, y, ChipW, ChipH, r, t.SurfaceRaised);
                ctx.DrawRoundedRect(hx + 0.5f, y + 0.5f, ChipW - 1, ChipH - 1, r, t.BorderFocus);
            }

            PaintLabels(ctx, area, t, _name, _value(t), _note);
        }
    }
}
