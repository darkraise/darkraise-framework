namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// 360-degree angle selector — mirrors the web template's
/// <c>&lt;AngleSlider&gt;</c>. Renders a circular track with a draggable
/// thumb; the angle from centre to thumb sets <see cref="ValueDegrees"/>.
/// </summary>
public class AngleSlider : Control
{
    public AngleSlider()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    private float _valueDegrees;

    /// <summary>
    /// Current angle in degrees, normalised to <c>[0, 360)</c>. Setting this
    /// (e.g. from a binding) repaints and raises <see cref="ValueChanged"/>, so
    /// it is safe to drive two-way bindings through it.
    /// </summary>
    public float ValueDegrees
    {
        get => _valueDegrees;
        set
        {
            if (!float.IsFinite(value))
                return;
            var normalized = ((value % 360f) + 360f) % 360f;
            if (normalized == _valueDegrees)
                return;
            _valueDegrees = normalized;
            ValueChanged?.Invoke(_valueDegrees);
            Invalidate();
        }
    }

    /// <summary>Degrees moved per arrow-key press (range-pickers.md:264: "Right/Up = +Step (default 1°)").</summary>
    public float Step { get; set; } = 1f;

    public event System.Action<float>? ValueChanged;

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkHome = 0x24;
    private const int VkShift = 0x10;
    private const float ShiftStepDegrees = 15f;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        int size = System.Math.Min(contentArea.Width, contentArea.Height);
        int cx = contentArea.X + contentArea.Width / 2;
        int cy = contentArea.Y + contentArea.Height / 2;
        int r = size / 2 - 4;

        // Track
        ctx.DrawEllipse(cx - r, cy - r, r * 2, r * 2, Tokens.Border, 2f);

        // Thumb
        float rad = ValueDegrees * System.MathF.PI / 180f;
        int tx = cx + (int)(System.MathF.Cos(rad) * r);
        int ty = cy + (int)(System.MathF.Sin(rad) * r);
        ctx.FillEllipse(tx - 6, ty - 6, 12, 12, Tokens.Primary.Base);

        // Centre dot
        ctx.FillEllipse(cx - 2, cy - 2, 4, 4, Tokens.ForegroundMuted);
    }

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? Width : 80, HasExplicitHeight ? Height : 80);

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // The dial is a fixed-size circle centred in its box, so a wider box only adds
        // empty margin. Cap to the natural (or explicit) extent.
        int w = HasExplicitWidth ? Width : 80;
        int h = HasExplicitHeight ? Height : 80;
        base.ArrangeOverride(new Layout.Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, w), Math.Min(bounds.Height, h)));
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Enabled)
        {
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            else
                NativeMethods.SetCapture(Handle);
            UpdateAngle(x, y);
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left)
        {
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            else
                NativeMethods.ReleaseCapture();
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed && Enabled)
            UpdateAngle(x, y);
    }

    private void UpdateAngle(int x, int y)
    {
        int cx = Width / 2;
        int cy = Height / 2;
        // The setter normalises to [0, 360) and raises ValueChanged + repaints.
        ValueDegrees = System.MathF.Atan2(y - cy, x - cx) * 180f / System.MathF.PI;
    }

    /// <summary>range-pickers.md:264 — Right/Up = +Step, Left/Down = −Step, Shift+arrow = 15°,
    /// Home = 0°; <see cref="ValueDegrees"/>'s setter already wraps across 0/360. Reads the live
    /// Shift state and forwards to the explicit-shift overload below.</summary>
    protected internal override bool OnKeyDown(int keyCode) =>
        OnKeyDown(keyCode, (NativeMethods.GetKeyState(VkShift) & 0x8000) != 0);

    /// <summary>
    /// Test seam mirroring <see cref="Core.InputRouter.HandleTabKey"/>: <c>GetKeyState</c> reads
    /// the live keyboard and isn't settable from a test, so the actual key logic takes an
    /// explicit <paramref name="shift"/> instead of reading it itself.
    /// </summary>
    internal bool OnKeyDown(int keyCode, bool shift)
    {
        float delta = shift ? ShiftStepDegrees : Step;

        switch (keyCode)
        {
            case VkRight:
            case VkUp:
                ValueDegrees += delta;
                return true;
            case VkLeft:
            case VkDown:
                ValueDegrees -= delta;
                return true;
            case VkHome:
                ValueDegrees = 0f;
                return true;
        }

        return base.OnKeyDown(keyCode);
    }
}
