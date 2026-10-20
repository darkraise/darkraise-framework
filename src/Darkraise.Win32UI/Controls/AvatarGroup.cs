namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A stacked, overlapping row of <see cref="Avatar"/> discs — mirrors the web template's clustered avatar
/// group. Each disc overlaps the previous by a third of its diameter and carries a 2px ring in the host-surface
/// colour so adjacent same-coloured discs still read apart. The leftmost disc paints on top; anything past
/// <see cref="Max"/> collapses into a single neutral "+N" overflow disc.
/// <para>
/// <b>Paint / hit-test z-order contract.</b> The rendered discs (the caller's avatars up to <see cref="Max"/>,
/// then the overflow disc) live in one ordered list where index 0 is the leftmost — and, deliberately, the
/// VISUALLY TOP — disc. <see cref="OnPaintContent"/> walks that list back-to-front (rightmost drawn first,
/// leftmost last) so the leftmost disc's ring sits over its right neighbour, while <see cref="AvatarAt"/>
/// walks the SAME list front-to-back and returns the first disc under the point. Because both read the single
/// slot ordering with the same "index 0 is topmost" rule, the disc painted last at a point is exactly the disc
/// a click there resolves to — paint z-order and hit z-order cannot drift apart. Avatars themselves are not
/// interactive (a wrapping <see cref="Button"/> is the consumer's job); <see cref="AvatarAt"/> is the sole
/// hit-test entry.
/// </para>
/// </summary>
public class AvatarGroup : ContainerControl
{
    // Host-surface separating band around each disc. Mirrors Badge's `const float ring = 2f`: not a theme
    // metric (no ring token exists), so it lives as a plain constant exactly as Badge's does.
    private const float Ring = 2f;

    // Show three avatars before collapsing the remainder into "+N" — the common cluster default.
    private const int DefaultMax = 3;

    // Caller-added avatars, visual left-to-right. Rendered discs (first Max avatars + optional overflow) live
    // in _slots; _slots[0] is the leftmost / topmost disc.
    private readonly List<Avatar> _avatars = [];
    private readonly List<Avatar> _slots = [];
    private Avatar? _overflow;

    private Avatar.AvatarSize _size = Avatar.AvatarSize.Md;
    private int _max = DefaultMax;

    public AvatarGroup()
    {
        UsesBoxModel = true;
    }

    /// <summary>
    /// How many avatars render before the remainder collapse into ONE neutral "+N" overflow disc (N = the
    /// count beyond <see cref="Max"/>). Default 3. A group with <see cref="Avatars"/> at or below this shows
    /// every avatar and no overflow disc.
    /// </summary>
    public int Max
    {
        get => _max;
        set
        {
            if (_max == value)
                return;
            _max = value;
            RebuildSlots();
        }
    }

    /// <summary>
    /// The shared disc diameter for every avatar in the group, taken from the <see cref="Avatar.PixelSize"/>
    /// ramp (Sm/Md/Lg). Setting it re-sizes every disc, including the "+N" overflow disc.
    /// </summary>
    public Avatar.AvatarSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            foreach (var slot in _slots)
                slot.Size = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    /// <summary>
    /// The caller-added avatars in visual left-to-right order. Read-only — add through <see cref="AddAvatar"/>.
    /// The group takes ownership of each added avatar and disposes it when the group is disposed. The overflow
    /// "+N" disc is synthesized internally and is NOT a member of this collection.
    /// </summary>
    public IReadOnlyList<Avatar> Avatars => _avatars;

    /// <summary>
    /// The rendered discs in z-order: <c>Slots[0]</c> is the leftmost / visually-top disc, the last slot is the
    /// rightmost / bottom disc (the "+N" overflow disc when the group overflows). Test seam for the paint- and
    /// hit-order consistency contract.
    /// </summary>
    internal IReadOnlyList<Avatar> Slots => _slots;

    /// <summary>The disc diameter in pixels, shared by every slot (from the Avatar size ramp).</summary>
    internal int DiscSize => Avatar.PixelSize(_size);

    /// <summary>The per-disc horizontal step: <c>size - size/3</c>, so each disc overlaps the previous by a third.</summary>
    internal int Step
    {
        get
        {
            int s = DiscSize;
            return s - s / 3;
        }
    }

    /// <summary>The local bounds of slot <paramref name="index"/> — the single geometry function shared by
    /// arrange, paint, and hit-test so all three agree by construction.</summary>
    internal Rectangle SlotBounds(int index)
    {
        int s = DiscSize;
        return new Rectangle(index * Step, 0, s, s);
    }

    /// <summary>Appends an avatar to the group (visual right end). The group owns and disposes it.</summary>
    public void AddAvatar(Avatar avatar)
    {
        ArgumentNullException.ThrowIfNull(avatar);
        _avatars.Add(avatar);
        RebuildSlots();
    }

    private void RebuildSlots()
    {
        _slots.Clear();

        int shown = Math.Min(_avatars.Count, Math.Max(_max, 0));
        for (int i = 0; i < shown; i++)
            _slots.Add(_avatars[i]);

        int hidden = _avatars.Count - shown;
        if (hidden > 0)
        {
            _overflow ??= new Avatar();
            _overflow.Initials = "+" + hidden;
            _slots.Add(_overflow);
        }

        foreach (var slot in _slots)
            slot.Size = _size;

        Invalidate();
        RequestHostLayout();
    }

    /// <summary>
    /// The topmost avatar under the given local point, or <see langword="null"/> if none. Walks the slots
    /// front-to-back (leftmost first) and returns the first disc whose bounds contain the point — the disc that
    /// <see cref="OnPaintContent"/> painted LAST there, so a click resolves to what the user actually sees.
    /// </summary>
    public Avatar? AvatarAt(int x, int y)
    {
        var box = LocalContentBox();
        int localX = x - box.X;
        int localY = y - box.Y;
        for (int i = 0; i < _slots.Count; i++)
        {
            var b = SlotBounds(i);
            if (localX >= b.X && localX < b.X + b.Width && localY >= b.Y && localY < b.Y + b.Height)
                return _slots[i];
        }
        return null;
    }

    protected override BoxStyle ComputeBoxStyle() =>
        // Transparent: the host surface shows behind the discs, and each disc's host-surface ring blends into
        // it. ClipChildren off — there are no child controls, and the rings deliberately bleed a couple of
        // pixels past the disc bounds (the Badge overlay precedent).
        new() { ClipChildren = false };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_slots.Count == 0)
            return;

        var ringColor = GetInheritedBackground();
        float size = DiscSize;

        // Explicit back-to-front paint seam: rightmost slot first, leftmost (index 0) LAST, so the leftmost
        // disc — ring included — lands on top of its right neighbour. The default child loop paints first-added
        // underneath, which is the opposite of what this control needs; AvatarAt walks the SAME _slots forward,
        // keeping hit-order identical to this paint-order.
        for (int i = _slots.Count - 1; i >= 0; i--)
        {
            var b = SlotBounds(i);
            uint state = ctx.SaveState();
            ctx.Translate(contentArea.X + b.X, contentArea.Y + b.Y);
            ctx.FillEllipse(-Ring, -Ring, size + Ring * 2f, size + Ring * 2f, ringColor);
            VisualTreeRenderer.Render(_slots[i], ctx, (int)size, (int)size);
            ctx.RestoreState(state);
        }
    }

    /// <summary>Test seam: exercises the disc paint pass (rings + avatars) without a full render cycle.</summary>
    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    /// <summary>
    /// The stacked footprint, <c>(slots - 1) * <see cref="Step"/> + <see cref="DiscSize"/></c> wide by
    /// <see cref="DiscSize"/> tall, grown on each axis by the resting border and <see cref="Control.Padding"/>; an
    /// explicit <c>Width</c> or <c>Height</c> wins over it. The 2px ring is deliberately NOT reserved here — it is
    /// painted at negative offsets and bleeds outside the measured box (the Badge overlay precedent), so a group's box
    /// aligns with a lone <see cref="Avatar"/> of the same size instead of sitting 2px off.
    /// </summary>
    public override Size MeasureOverride(Size available)
    {
        // `new Size(0, 0)`, not `Size.Empty`: inside this class `Size` names the AvatarSize property.
        var content = _slots.Count == 0 ? new Size(0, 0) : new Size((_slots.Count - 1) * Step + DiscSize, DiscSize);
        var box = InflateByBoxInsets(content);
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }

    // Mirror each slot's geometry onto the avatar object so external introspection (and Avatar's own arrange
    // caps) stay in sync with SlotBounds. Paint and hit-test read SlotBounds directly, so they never depend on
    // this having run.
    public override void PerformLayout()
    {
        var box = LocalContentBox();
        for (int i = 0; i < _slots.Count; i++)
        {
            var b = SlotBounds(i);
            _slots[i].ArrangeOverride(new Rectangle(box.X + b.X, box.Y + b.Y, b.Width, b.Height));
        }
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        // The discs are not tree children, so RefreshThemeTree never reaches them — re-resolve every avatar's
        // cached box style here (including hidden ones, which may resurface if Max grows).
        foreach (var avatar in _avatars)
            avatar.OnThemeChanged();
        _overflow?.OnThemeChanged();
    }

    protected override void OnDisposing()
    {
        foreach (var avatar in _avatars)
            avatar.Dispose();
        _overflow?.Dispose();
        base.OnDisposing();
    }
}
