namespace Darkraise.Win32UI.Controls;

using System.Diagnostics.CodeAnalysis;
using Darkraise.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="ModalDialog"/> specialization for confirming a destructive or irreversible action —
/// modals.md §AlertDialog. Owns its whole anatomy (badge + title + consequences copy + optional
/// type-to-confirm input + Cancel/verb footer); the caller supplies only <see cref="Message"/>,
/// <see cref="ConfirmText"/>, and optionally <see cref="BadgeIcon"/>/<see cref="TypeToConfirm"/>.
/// </summary>
/// <remarks>
/// Usage:
/// <code>
/// var dialog = new AlertDialog
/// {
///     Message = "This permanently deletes quarterly-report.xlsx and its 3 revisions.",
///     ConfirmText = "Delete file",
/// };
/// dialog.Confirmed += () => DeleteFile();
/// window.Add(dialog);
/// dialog.IsOpen = true;
/// </code>
/// </remarks>
public class AlertDialog : ModalDialog
{
    private const int FixedCardWidth = 360;

    private readonly AlertDialogBody _body;
    private readonly Button _cancelButton;
    private readonly Button _confirmButton;

    private string _message = "";
    private string _confirmText = "";
    private string _cancelText = "Cancel";
    private IconKind _badgeIcon = IconKind.TriangleAlert;
    private string? _typeToConfirm;
    private AlertContentAlignment _contentAlignment = AlertContentAlignment.Left;

    public AlertDialog()
    {
        // Guarded default (see the shadowed Variant property below) — written directly to the base
        // property since the shadow's setter touches _confirmButton/_body, not yet constructed here.
        base.Variant = SemanticVariant.Destructive;

        // D2: scrim click stays inert (Dismissible=false); no header close-X (the user must pick a
        // button). Esc still cancels via CanEscapeClose below, independent of Dismissible.
        Dismissible = false;
        ShowCloseButton = false;
        CardWidth = FixedCardWidth;

        _body = new AlertDialogBody(this);
        Content = _body;

        _cancelButton = new Button { Variant = ButtonVariant.Outline, Text = _cancelText };
        _cancelButton.Click += OnCancelClicked;

        _confirmButton = new Button { Variant = ConfirmButtonVariant, Text = _confirmText };
        _confirmButton.Click += OnConfirmClicked;

        var footer = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, Tokens.SpacingSm)
            {
                Justify = StackJustify.End,
                Align = StackAlign.Center,
            },
        };
        footer.Add(_cancelButton);
        footer.Add(_confirmButton);
        Footer = footer;

        // Self-heal: a consumer closing programmatically (IsOpen = false) without clearing IsBusy
        // first would otherwise leave the hidden verb button registered on the FrameScheduler,
        // ticking its spinner forever — a parented-but-invisible control isn't caught by
        // orphan removal (that only handles OwnerWindow == null).
        Closed += () => IsBusy = false;
    }

    /// <summary>
    /// Guarded to <see cref="SemanticVariant.Destructive"/> (default) or
    /// <see cref="SemanticVariant.Warning"/> per modals.md §AlertDialog "Variants &amp; sizes" — any
    /// other value coerces to Destructive. Shadows <see cref="ModalDialog.Variant"/> (not virtual
    /// there) to add the guard while writing through to the base property, which still drives
    /// <see cref="ModalDialog.AccentColor"/>/<see cref="ResolvedColors"/>. Caveat: a caller holding
    /// this instance through a <c>ModalDialog</c>-typed reference bypasses the guard.
    /// </summary>
    public new SemanticVariant Variant
    {
        get => base.Variant;
        set
        {
            base.Variant = value is SemanticVariant.Destructive or SemanticVariant.Warning ? value : SemanticVariant.Destructive;
            _confirmButton.Variant = ConfirmButtonVariant;
            _body.Invalidate();
        }
    }

    /// <summary>
    /// The consequences copy — 13px <c>ForegroundMuted</c> below the title, exactly what happens and
    /// what cannot be undone, naming the object.
    /// </summary>
    public string Message
    {
        get => _message;
        set
        {
            if (_message == value)
                return;
            _message = value;
            _body.Message = value;
            RequestHostLayout();
        }
    }

    /// <summary>
    /// Title text rendered in the body beside the badge — modals.md: "left-aligned beside the badge", or under
    /// it when <see cref="ContentAlignment"/> is <see cref="AlertContentAlignment.Center"/>.
    /// Shadows <see cref="ModalDialog.Title"/> (never painted for AlertDialog — see
    /// <see cref="ModalDialog.ShowHeaderRow"/>); the base property is left untouched. Same
    /// base-typed-reference caveat as <see cref="Variant"/>.
    /// </summary>
    public new string Title
    {
        get => _body.Title;
        set
        {
            _body.Title = value;
            RequestHostLayout();
        }
    }

    /// <summary>The verb button's label — required, no "OK" fallback (modals.md: "restates the verb and count").</summary>
    [NotNull]
    public override string? ConfirmText
    {
        get => _confirmText;
        set
        {
            var text = value ?? "";
            if (_confirmText == text)
                return;
            _confirmText = text;
            _confirmButton.Text = text;
        }
    }

    /// <summary>The safe-exit button's label. Defaults to "Cancel" (modals.md: "Cancel is always literally 'Cancel'").</summary>
    [NotNull]
    public override string? CancelText
    {
        get => _cancelText;
        set
        {
            var text = value ?? "Cancel";
            if (_cancelText == text)
                return;
            _cancelText = text;
            _cancelButton.Text = text;
        }
    }

    /// <summary>
    /// The 20px badge glyph. Default <see cref="IconKind.TriangleAlert"/> (destruction); modals.md
    /// suggests <see cref="IconKind.CircleAlert"/> for irreversible-but-not-deleting actions.
    /// </summary>
    public IconKind BadgeIcon
    {
        get => _badgeIcon;
        set
        {
            if (_badgeIcon == value)
                return;
            _badgeIcon = value;
            _body.Invalidate();
        }
    }

    /// <summary>
    /// An optional control hosted inside the 40px badge circle in place of the hand-painted
    /// <see cref="BadgeIcon"/> glyph — any <see cref="Control"/> (an <see cref="Icon"/>, an
    /// <see cref="Image"/>, an <see cref="Avatar"/>). The tinted ellipse backdrop is always kept — it
    /// carries the variant's identity — and the content is measured against the 40px box and centred
    /// inside it, painting over the backdrop. Content is never upscaled past its measured size: give an
    /// <see cref="Image"/> an explicit 40px size with <see cref="ImageSizeMode.Fill"/> to fill the circle,
    /// or use <see cref="ImageSizeMode.ScaleDown"/> for a small glyph. <see langword="null"/> (the default)
    /// restores the hand-painted <see cref="BadgeIcon"/> path unchanged.
    /// <para>
    /// <b>Ownership.</b> The assigned control becomes a hosted CHILD of the dialog and is disposed by the
    /// dialog when it is replaced or the dialog is torn down (the container-owned-child contract, as for
    /// the type-to-confirm input) — do not share one instance across dialogs. A caller-owned resource the
    /// control itself holds (an <see cref="Avatar.Source"/> or <see cref="Image.Source"/>
    /// <see cref="ImageSource"/>) keeps that control's own ownership rule and is not disposed here.
    /// </para>
    /// </summary>
    public Control? BadgeContent
    {
        get => _body.BadgeContent;
        set => _body.BadgeContent = value;
    }

    /// <summary>Layout mode for the badge + title + message block — see <see cref="ContentAlignment"/>.</summary>
    public enum AlertContentAlignment
    {
        /// <summary>
        /// Badge and text share ONE ROW — modals.md's documented anatomy (default): the badge takes a 40px
        /// column at the body's left edge, the title and message the column beside it, tops aligned.
        /// </summary>
        Left,

        /// <summary>Badge centred over the content column and stacked above it; title and message text-align to match.</summary>
        Center,
    }

    /// <summary>
    /// Drives the badge, title, and message together as one block. modals.md's documented anatomy is
    /// <see cref="AlertContentAlignment.Left"/> (default), which lays them out as a ROW: the badge occupies a
    /// 40px column at the left edge and the title/message share the column to its right, their top edge level
    /// with the badge's. <see cref="AlertContentAlignment.Center"/> stacks them instead — the badge is centred
    /// over the full-width content column AND the title/message text alignment flips to match, since a centred
    /// badge over left-aligned text reads as broken. A centred badge with the text beside it is deliberately
    /// not offered, so this is one knob rather than independent badge/text alignment properties.
    /// </summary>
    public AlertContentAlignment ContentAlignment
    {
        get => _contentAlignment;
        set
        {
            if (_contentAlignment == value)
                return;
            _contentAlignment = value;
            RequestHostLayout();
        }
    }

    /// <summary>
    /// Non-null adds a Cell-height input under the copy; the verb button stays disabled until the
    /// typed value matches this string ORDINAL (case-sensitive — it names an object). Reserve for
    /// bulk/cascade deletions (modals.md §AlertDialog "Type-to-confirm").
    /// </summary>
    public string? TypeToConfirm
    {
        get => _typeToConfirm;
        set
        {
            if (_typeToConfirm == value)
                return;
            _typeToConfirm = value;
            _body.ShowConfirmInput = value is not null;
            UpdateConfirmEnabled();
            RequestHostLayout();
        }
    }

    /// <summary>
    /// True while a confirmed action is in flight: the verb label swaps to a spinner (width held —
    /// see <see cref="Button.IsBusy"/>), both footer buttons ignore input, and Esc is a no-op
    /// (<see cref="CanEscapeClose"/>). Overrides the base flag (which suspends Esc/scrim/close-×)
    /// to also drive the verb button's spinner. The operation itself is consumer-owned: set this
    /// from the <see cref="Confirmed"/> handler, then back to false when it settles.
    /// </summary>
    public override bool IsBusy
    {
        get => base.IsBusy;
        set
        {
            if (base.IsBusy == value)
                return;
            base.IsBusy = value;
            _confirmButton.IsBusy = value;
        }
    }

    /// <summary>Fires once, then the dialog closes. Every OTHER close path (Cancel, Esc, close button
    /// on a plain ModalDialog — never shown here) is a cancel and does not fire this.</summary>
    public event System.Action? Confirmed;

    /// <summary>The full resolved <see cref="ColorSet"/> for the guarded <see cref="Variant"/> — never
    /// null, unlike <see cref="ModalDialog.AccentColor"/>'s Default fallback, since Variant can only be
    /// Destructive or Warning here.</summary>
    internal ColorSet ResolvedColors => Variant.Colors(Tokens)!;

    internal TextBox? ConfirmInput => _body.ConfirmInput;

    private ButtonVariant ConfirmButtonVariant =>
        Variant == SemanticVariant.Warning ? ButtonVariant.Warning : ButtonVariant.Destructive;

    protected override bool ShowHeaderRow => false;

    protected override Control? GetInitialFocus() => TypeToConfirm is not null ? _body.ConfirmInput : _cancelButton;

    // Esc always cancels (independent of Dismissible, which stays false to block scrim-click) —
    // except while busy, where it's a no-op (a confirm in flight must not be visually cancellable).
    protected override bool CanEscapeClose() => !IsBusy;

    private void OnCancelClicked()
    {
        if (IsBusy)
            return;
        Close(DialogResult.Cancel);
    }

    private void OnConfirmClicked()
    {
        if (IsBusy)
            return;
        // Recorded BEFORE the handler runs: one that closes synchronously, or defers via IsBusy and
        // closes later, must still report the confirm rather than None.
        Result = DialogResult.OK;
        Confirmed?.Invoke();
        // A Confirmed handler that synchronously sets IsBusy = true (to run a real async operation
        // and show the spinner) suppresses the auto-close — the consumer then owns closing the
        // dialog once that operation resolves (the IsBusy doc's "operation itself is consumer-owned"
        // ledger note). The common synchronous handler leaves IsBusy false, so it closes immediately —
        // "fires then closes" still holds for that case.
        if (!IsBusy)
            Close(DialogResult.OK);
    }

    /// <summary>Drives the verb button in headless tests, which have no HWND to press.</summary>
    internal void ConfirmForTest() => OnConfirmClicked();

    /// <summary>Drives the safe-exit button in headless tests.</summary>
    internal void CancelForTest() => OnCancelClicked();

    internal void OnConfirmInputChanged() => UpdateConfirmEnabled();

    private void UpdateConfirmEnabled() =>
        _confirmButton.Enabled =
            TypeToConfirm is null || string.Equals(_body.ConfirmInputText, TypeToConfirm, System.StringComparison.Ordinal);

    /// <summary>
    /// Body composite: paints the badge directly (plain filled ellipse + stroked glyph — modals.md's
    /// D2D notes forbid gradient/glow) and lays out the Title/Message <see cref="Label"/>s plus the
    /// optional type-to-confirm <see cref="TextBox"/> — a real child so it participates in
    /// hit-testing/focus. Owning this measurement is what lets the fixed-width, content-clamped-height
    /// <see cref="ModalDialog.CardWidth"/> card auto-size to the badge+title+copy+input stack.
    /// </summary>
    private sealed class AlertDialogBody : ContainerControl
    {
        private const int BadgeSize = 40;
        private const float BadgeIconSize = 20f;

        private readonly AlertDialog _owner;
        private readonly Label _titleLabel;
        private readonly Label _messageLabel;
        private TextBox? _confirmInput;
        private Control? _badgeContent;

        public AlertDialogBody(AlertDialog owner)
        {
            _owner = owner;
            UsesBoxModel = true;
            _titleLabel = new Label { FontWeight = Tokens.FontWeightBold, FontSizeKind = FontSize.Title };
            _messageLabel = new Label
            {
                Wrap = true,
                TextColor = ThemeColor.Muted,
                FontSizeKind = FontSize.Body,
            };
            Add(_titleLabel);
            Add(_messageLabel);
        }

        public string Title
        {
            get => _titleLabel.Text;
            set => _titleLabel.Text = value;
        }

        public string Message
        {
            get => _messageLabel.Text;
            set => _messageLabel.Text = value;
        }

        internal TextBox? ConfirmInput => _confirmInput;

        internal string ConfirmInputText => _confirmInput?.Text ?? "";

        public Control? BadgeContent
        {
            get => _badgeContent;
            set
            {
                if (ReferenceEquals(_badgeContent, value))
                    return;
                // Container-owned child: Remove disposes the previously hosted content (same lifecycle as
                // the type-to-confirm input), Add re-parents the new one; both relay out the body.
                if (_badgeContent is not null)
                    Remove(_badgeContent);
                _badgeContent = value;
                if (_badgeContent is not null)
                    Add(_badgeContent);
                Invalidate();
            }
        }

        public bool ShowConfirmInput
        {
            get => _confirmInput is not null;
            set
            {
                if (value == ShowConfirmInput)
                    return;
                if (value)
                {
                    _confirmInput = new TextBox { Height = Tokens.Cell };
                    _confirmInput.TextChanged += _ => _owner.OnConfirmInputChanged();
                    Add(_confirmInput);
                }
                else
                {
                    var old = _confirmInput!;
                    _confirmInput = null;
                    Remove(old);
                }
            }
        }

        protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = false };

        // Left lays the badge and the text side by side as ONE ROW; Center stacks the text under a centred
        // badge. Measure, layout and the confirm-input row all branch on this single predicate so the two
        // shapes can never disagree about where the text column starts or how tall the block is.
        private bool IsBadgeRow => _owner.ContentAlignment == AlertContentAlignment.Left;

        // Single source of the badge's left inset within the body content box: the ellipse paint and the
        // BadgeContent arrange both call this with the SAME content width, so ContentAlignment.Center can
        // never shift one but not the other. Int arithmetic matches the surrounding integer-pixel
        // convention (the BadgeContent arrange already used int (BadgeSize - cw) / 2 before this task).
        private int BadgeX(int contentWidth) => IsBadgeRow ? 0 : (contentWidth - BadgeSize) / 2;

        // Counterpart seam to BadgeX for the title/message column: in row mode the text clears the badge's
        // own column, in stacked mode it starts at the content box's origin under the badge.
        private int TextX => IsBadgeRow ? BadgeSize + Tokens.SpacingMd : 0;

        // The contract's "SpacingLg above" the badge is supplied by ModalDialog's own BodyPad (16px,
        // = SpacingLg) between card top and body top — headerless, the body starts BodyPad below the
        // card edge, so the badge sits at the body's own Y origin. Adding a second SpacingLg here
        // doubled the inset to 32px (fix-round M2).
        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            var set = _owner.ResolvedColors;
            float bx = contentArea.X + BadgeX(contentArea.Width);
            float by = contentArea.Y;
            // §3.4 subtle fill: variant Base @14% (α36) — same recipe Alert/Avatar use. Plain filled
            // ellipse only, per modals.md's D2D notes (no gradient, no glow).
            ctx.FillEllipse(bx, by, BadgeSize, BadgeSize, set.Base.WithAlpha(36));
            // Hosted content is a real child painted over this backdrop in the child pass — when present,
            // it replaces the default glyph, so skip the hand-painted stroke.
            if (_badgeContent is not null)
                return;
            float off = (BadgeSize - BadgeIconSize) / 2f;
            IconPainter.Stroke(ctx, _owner.BadgeIcon, bx + off, by + off, BadgeIconSize, set.Base);
        }

        public override Size MeasureOverride(Size available)
        {
            if (HasExplicitWidth && HasExplicitHeight)
                return new Size(AuthoredWidth, AuthoredHeight);
            int w = HasExplicitWidth ? AuthoredWidth : available.Width;
            int textW = Math.Max(w - TextX, 0);
            var titleSize = _titleLabel.Measure(new Size(textW, 10_000));
            var msgSize = _messageLabel.Measure(new Size(textW, 10_000));
            int textH = titleSize.Height + Tokens.SpacingXs + msgSize.Height;
            // Row: badge and text are parallel columns, so the block is as tall as the taller one — the
            // floor keeps the confirm input below the circle when the copy is shorter than the badge box.
            // Stacked: the badge contributes its own height plus the gap above the text.
            int h = IsBadgeRow ? Math.Max(BadgeSize, textH) : BadgeSize + Tokens.SpacingMd + textH;
            if (_confirmInput is not null)
                h += Tokens.SpacingMd + Tokens.Cell;
            return new Size(w, h);
        }

        public override void PerformLayout()
        {
            if (Width <= 0 || Height <= 0)
                return;

            // Title/message boxes always span the FULL text column (everything right of TextX) regardless of
            // ContentAlignment — HAlign flips how text draws inside that box, it never resizes it, so
            // Center mode actually centres rather than being a no-op on a shrink-wrapped label.
            int hAlign = IsBadgeRow ? 0 : 1;
            _titleLabel.HAlign = hAlign;
            _messageLabel.HAlign = hAlign;

            int textX = TextX;
            int textW = Math.Max(Width - textX, 0);
            // Row mode top-aligns the title with the badge box; stacked mode drops it a badge plus a gap.
            int titleY = IsBadgeRow ? 0 : BadgeSize + Tokens.SpacingMd;
            var titleSize = _titleLabel.Measure(new Size(textW, 10_000));
            _titleLabel.ArrangeOverride(new Rectangle(textX, titleY, textW, titleSize.Height));

            int msgY = titleY + titleSize.Height + Tokens.SpacingXs;
            var msgSize = _messageLabel.Measure(new Size(textW, 10_000));
            _messageLabel.ArrangeOverride(new Rectangle(textX, msgY, textW, msgSize.Height));

            if (_confirmInput is not null)
            {
                // Full-width row under the WHOLE block — in row mode the badge column can outrun the copy,
                // so clearing the message alone would slide the input up over the circle. Mirrors the
                // Max(BadgeSize, textH) the measure reserved.
                int blockBottom = msgY + msgSize.Height;
                if (IsBadgeRow)
                    blockBottom = Math.Max(BadgeSize, blockBottom);
                _confirmInput.ArrangeOverride(new Rectangle(0, blockBottom + Tokens.SpacingMd, Width, Tokens.Cell));
            }

            if (_badgeContent is not null)
            {
                var badgeContentSize = _badgeContent.Measure(new Size(BadgeSize, BadgeSize));
                int cw = Math.Min(badgeContentSize.Width, BadgeSize);
                int ch = Math.Min(badgeContentSize.Height, BadgeSize);
                int bx = BadgeX(Width);
                _badgeContent.ArrangeOverride(new Rectangle(bx + (BadgeSize - cw) / 2, (BadgeSize - ch) / 2, cw, ch));
            }
        }
    }
}
