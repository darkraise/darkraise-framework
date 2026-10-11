namespace Darkraise.Win32UIShowcase.DataManager.Views;

using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;

public sealed partial class DataManagerView
{
    private DataGrid _grid = null!;
    private WrapPanel _cards = null!;
    private Control _cardsScroll = null!;

    private DataGridColumn _nameCol = null!;
    private DataGridColumn _emailCol = null!;
    private DataGridColumn _roleCol = null!;
    private DataGridColumn _statusCol = null!;
    private DataGridColumn _whenCol = null!;

    internal DataGrid GridForTest => _grid;
    internal WrapPanel CardsForTest => _cards;

    // ── Grid card (spec §2.4: grid fills, pagination footer at the bottom) ──

    private Control BuildGridCard(DataManagerViewModel vm)
    {
        // Create the cards panel BEFORE BuildGrid: its PagedUsers bind fires on construction and
        // publishes into both the grid and the cards.
        _cards = new WrapPanel { HSpacing = ThemeManager.Current.SpacingMd, VSpacing = ThemeManager.Current.SpacingMd };
        _cards.Padding = new Padding(ThemeManager.Current.SpacingXs);
        _cardsScroll = View.ScrollViewer(_cards).Build();
        _cardsScroll.Visible = false;

        BuildGrid(vm);

        var viewHost = new Panel { Surface = SurfaceLevel.Base };
        viewHost.Add(_grid);
        viewHost.Add(_cardsScroll);

        var footer = BuildPaginationFooter(vm);
        return View.DockPanel().Dock(footer, DockPosition.Bottom).Fill(viewHost).Build();
    }

    private void BuildGrid(DataManagerViewModel vm)
    {
        _grid = new DataGrid
        {
            ShowSelectionColumn = true,
            ShowSelectAllHeader = true,
            IsSortable = true,
        };

        _nameCol = DataGridColumn.Hosted<User>("Name", BuildNameCell, text: u => u.Name, flex: 3);
        // DisplayPaint gives these two an at-rest custom face (mono email / role chip) while keeping
        // them inline-editable — the framework hook that retired the old GAP-2 "editable OR painted" split.
        _emailCol = DataGridColumn
            .Text<User>("Email", u => u.Email, (u, value) => u.Email = value, flex: 3)
            .WithDisplay(PaintEmailCell);
        _roleCol = DataGridColumn
            .Combo<User, UserRole>(
                "Role",
                u => u.Role,
                (u, value) => u.Role = value,
                DataManagerSeed.Roles,
                DataManagerSeed.RoleLabel,
                flex: 1
            )
            .WithDisplay(PaintRoleCell);
        _statusCol = DataGridColumn.Custom<User>(
            "Status",
            PaintStatusCell,
            text: u => DataManagerSeed.StatusLabel(u.Status),
            width: 130
        );
        _whenCol = DataGridColumn.Custom<User>(
            "Last active",
            PaintWhenCell,
            text: u => DataManagerSeed.RelativeLabel(u.LastActiveUtc),
            width: 130
        );
        var kebab = DataGridColumn.Custom<User>("", PaintKebabCell, text: null, width: 44, sortable: false, onClick: OpenRowMenu);

        _grid.Columns.Add(_nameCol);
        _grid.Columns.Add(_emailCol);
        _grid.Columns.Add(_roleCol);
        _grid.Columns.Add(_statusCol);
        _grid.Columns.Add(_whenCol);
        _grid.Columns.Add(kebab);

        _grid.CheckedChanged += items => vm.SetChecked([.. items.OfType<User>()]);
        _grid.SortChanged += OnSortChanged;
        // A committed inline edit may change filtered membership (e.g. an email edited out of an
        // active search); re-derive off the message pump so we never reassign mid-commit.
        _grid.CellEdited += (_, _) => MessageLoop.BeginInvoke(vm.NotifyCellEdited);
        _grid.Bind(vm, x => x.PagedUsers, PublishPage);

        // The bound data boots Name-ascending (the VM's default comparer); show that header arrow
        // without a re-sort — SortBy here would fire SortChanged and reassign ItemsSource mid-init.
        _grid.SetSortIndicator(_nameCol, SortDirection.Ascending);
    }

    private void OnSortChanged(DataGridColumn column, SortDirection? direction)
    {
        var field = MapColumn(column);
        if (field is null)
            return;
        SortOrder? order = direction switch
        {
            SortDirection.Ascending => SortOrder.Ascending,
            SortDirection.Descending => SortOrder.Descending,
            _ => null,
        };
        _vm.SetSort(field.Value, order);
    }

    private UserSortField? MapColumn(DataGridColumn column)
    {
        if (ReferenceEquals(column, _nameCol))
            return UserSortField.Name;
        if (ReferenceEquals(column, _emailCol))
            return UserSortField.Email;
        if (ReferenceEquals(column, _roleCol))
            return UserSortField.Role;
        if (ReferenceEquals(column, _statusCol))
            return UserSortField.Status;
        if (ReferenceEquals(column, _whenCol))
            return UserSortField.LastActive;
        return null;
    }

    /// <summary>
    /// Publishes the current page (spec §6): reassigning <c>ItemsSource</c> resets the grid's
    /// scroll and its checked set (the VM's <c>Recompute</c> already cleared its mirror), and the
    /// persisted header sort arrow survives the reassignment. Cards mirror the same rows.
    /// </summary>
    private void PublishPage(IReadOnlyList<User> users)
    {
        _grid.ItemsSource = users.ToList();
        RebuildCards(users);
    }

    private void ClearChecks()
    {
        // No public "clear checks" on the grid — reassigning the same page clears its checkmarks.
        _grid.ItemsSource = _vm.PagedUsers.ToList();
        _vm.SetChecked([]);
    }

    // ── Table ↔ Cards switch (spec §5) ──

    private void SwitchView(int index)
    {
        bool cards = index == 1;
        _grid.Visible = !cards;
        _cardsScroll.Visible = cards;
    }

    private void RebuildCards(IReadOnlyList<User> users)
    {
        foreach (var old in _cards.Children.ToArray())
        {
            _cards.Remove(old);
            old.Dispose();
        }
        foreach (var user in users)
            _cards.Add(BuildUserCard(user));
    }

    // ── Cells ──

    private static Control BuildNameCell(User user)
    {
        var avatar = View.Avatar(Initials(user.Name), Avatar.AvatarSize.Sm);
        avatar.IdentityKey = user.Email;
        avatar.UseIdentityColor = true;
        var name = View.Label(user.Name).FontSize(FontSize.Body).Build();
        name.FontWeight = 600;
        var cell = View.HStack(avatar, name).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        MakeInert(cell);
        return cell;
    }

    private Control BuildUserCard(User user)
    {
        var avatar = View.Avatar(Initials(user.Name), Avatar.AvatarSize.Sm);
        avatar.IdentityKey = user.Email;
        avatar.UseIdentityColor = true;
        var name = View.Label(user.Name).FontSize(FontSize.Body).Build();
        name.FontWeight = 600;
        var header = View.HStack(avatar, name).Gap(StackGap.Sm).Align(StackAlign.Center).Build();

        var email = View.Label(user.Email).FontSize(FontSize.Small).Mono().Muted().Build();

        var roleBadge = View.Badge(DataManagerSeed.RoleLabel(user.Role), RoleBadgeVariant(user.Role), Badge.BadgeSize.Sm);
        var status = View.HStack(
                new StatusDot(user.Status),
                View.Label(DataManagerSeed.StatusLabel(user.Status)).FontSize(FontSize.Small).Muted().Build()
            )
            .Gap(StackGap.Xs)
            .Align(StackAlign.Center)
            .Build();
        var footer = View.DockPanel().Dock(status, DockPosition.Right).Fill(View.HStack(roleBadge).Build()).Build();

        var card = new Card { Width = 236 };
        card.Add(View.VStack(header, email, footer).Gap(StackGap.Sm).Build());
        return card;
    }

    private static Badge.BadgeVariant RoleBadgeVariant(UserRole role) =>
        role == UserRole.Admin ? Badge.BadgeVariant.Default : Badge.BadgeVariant.Secondary;

    private static void PaintStatusCell(DataGridCellPaintContext c)
    {
        var user = (User)c.RowItem;
        var color = DataManagerSeed.StatusDotColor(c.Tokens, user.Status);
        const float dot = 8f;
        float x = c.Bounds.X + c.Padding;
        float cy = c.Bounds.Y + c.Bounds.Height / 2f;
        c.Context.FillEllipse(x, cy - dot / 2f, dot, dot, color);
        c.Context.DrawText(
            DataManagerSeed.StatusLabel(user.Status),
            c.Tokens.FontFamily,
            c.Tokens.FontSizeSmall,
            0,
            c.Tokens.ForegroundMuted,
            x + dot + 8,
            c.Bounds.Y,
            c.Bounds.Width - c.Padding - (dot + 8),
            c.Bounds.Height,
            hAlign: 0,
            vAlign: 1,
            wordWrap: false,
            trim: true
        );
    }

    private static void PaintWhenCell(DataGridCellPaintContext c)
    {
        var user = (User)c.RowItem;
        c.Context.DrawText(
            DataManagerSeed.RelativeLabel(user.LastActiveUtc),
            c.Tokens.FontFamily,
            c.Tokens.FontSizeSmall,
            0,
            c.Tokens.ForegroundMuted,
            c.Bounds.X + c.Padding,
            c.Bounds.Y,
            c.Bounds.Width - c.Padding * 2,
            c.Bounds.Height,
            hAlign: 0,
            vAlign: 1,
            wordWrap: false,
            trim: true
        );
    }

    // At-rest face for the editable Email column: the mono face the mockup shows (double-click still edits).
    private static void PaintEmailCell(DataGridCellPaintContext c)
    {
        var user = (User)c.RowItem;
        c.Context.DrawText(
            user.Email,
            ThemeTokens.FontFamilyMono,
            c.Tokens.FontSizeSmall,
            0,
            c.Tokens.ForegroundMuted,
            c.Bounds.X + c.Padding,
            c.Bounds.Y,
            c.Bounds.Width - c.Padding * 2,
            c.Bounds.Height,
            hAlign: 0,
            vAlign: 1,
            wordWrap: false,
            trim: true
        );
    }

    // At-rest face for the editable Role column: the Badge chip (Default for Admin, Secondary otherwise);
    // double-click still opens the combo editor.
    private static void PaintRoleCell(DataGridCellPaintContext c)
    {
        var user = (User)c.RowItem;
        var (bg, fg) =
            user.Role == UserRole.Admin
                ? (c.Tokens.Primary.Base, c.Tokens.Primary.Foreground)
                : (c.Tokens.Surface3, c.Tokens.Foreground);
        var label = DataManagerSeed.RoleLabel(user.Role);

        var (tw, _) = ThemeRenderer.MeasureText(c.Context, label, c.Tokens.FontSizeSmall);
        float padH = c.Tokens.SpacingSm;
        float chipH = c.Tokens.CellSm - c.Tokens.SpacingXs;
        float chipW = tw + padH * 2;
        float chipX = c.Bounds.X + c.Padding;
        float chipY = c.Bounds.Y + (c.Bounds.Height - chipH) / 2f;

        c.Context.FillRoundedRect(chipX, chipY, chipW, chipH, ThemeTokens.RadiusPill, bg);
        c.Context.DrawText(
            label,
            c.Tokens.FontFamily,
            c.Tokens.FontSizeSmall,
            0,
            fg,
            chipX + padH,
            chipY,
            tw + 2,
            chipH,
            hAlign: 0,
            vAlign: 1,
            wordWrap: false,
            trim: false
        );
    }

    private static void PaintKebabCell(DataGridCellPaintContext c)
    {
        var color = c.IsRowHovered ? c.Tokens.Foreground : c.Tokens.ForegroundMuted;
        float cx = c.Bounds.X + c.Bounds.Width / 2f - 1.5f;
        float cy = c.Bounds.Y + c.Bounds.Height / 2f;
        for (int i = -1; i <= 1; i++)
            c.Context.FillEllipse(cx, cy + i * 5f - 1.5f, 3, 3, color);
    }

    private static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return "?";
        if (parts.Length == 1)
            return parts[0][..1].ToUpperInvariant();
        return (parts[0][..1] + parts[^1][..1]).ToUpperInvariant();
    }

    private static void MakeInert(Control control)
    {
        control.IsHitTestVisible = false;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
                MakeInert(child);
    }

    // 8px semantic status disc that re-resolves its color on every theme flip.
    private sealed class StatusDot(UserStatus status) : Control
    {
        public StatusDot()
            : this(UserStatus.Active) { }

        private readonly UserStatus _status = status;

        protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

        public override Size MeasureOverride(Size available) => new(8, 8);

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            ctx.FillEllipse(0, 0, Width, Height, DataManagerSeed.StatusDotColor(ThemeManager.Current, _status));
        }
    }

    // ── Pagination footer (spec §2.4) ──

    private Control BuildPaginationFooter(DataManagerViewModel vm)
    {
        var showing = View.Label(vm.ShowingText).FontSize(FontSize.Small).Muted().Build();
        showing.BindText(vm, x => x.ShowingText);

        var perPageLabel = View.Label("Rows per page").FontSize(FontSize.Small).Muted().Build();
        var perPage = new ComboBox { Width = 72 };
        perPage.Items.AddRange(DataManagerSeed.PageSizes.Select(s => s.ToString()));
        perPage.SelectedIndex = 0;
        perPage.SelectionChanged += index =>
        {
            if (index >= 0 && index < DataManagerSeed.PageSizes.Count)
                vm.SetPageSize(DataManagerSeed.PageSizes[index]);
        };

        var pager = new Pagination { TotalPages = vm.PageCount, CurrentPage = vm.CurrentPage };
        pager.Bind(vm, x => x.PageCount, pages => pager.TotalPages = pages);
        pager.Bind(vm, x => x.CurrentPage, page => pager.CurrentPage = page);
        pager.PageChanged += page => vm.SetPage(page);

        var right = View.HStack(perPageLabel, perPage, pager).Gap(StackGap.Sm).Align(StackAlign.Center).Build();

        var panel = new GridFooter
        {
            Surface = SurfaceLevel.Header,
            Padding = new Padding(ThemeManager.Current.SpacingMd, ThemeManager.Current.SpacingSm),
            BorderThickness = new BorderThickness(0, 1, 0, 0),
        };
        panel.Add(
            View.DockPanel().Dock(right, DockPosition.Right).Fill(View.HStack(showing).Align(StackAlign.Center).Build()).Build()
        );
        return panel;
    }

    // Re-resolve the top hairline on a live theme flip: a baked BorderColor property would not
    // (Control stores the concrete value); the View menu switches theme live.
    private sealed class GridFooter : Panel
    {
        protected override BoxStyle ComputeBoxStyle() =>
            base.ComputeBoxStyle() with
            {
                BorderColor = ThemeManager.Current.Border,
            };
    }
}
