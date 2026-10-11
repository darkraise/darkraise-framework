namespace Darkraise.Win32UIShowcase.Dashboard.Views;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;

/// <summary>
/// The Overview page body (dashboard spec §2): the KPI stat row, the "Jobs per hour"
/// area+line chart with its segmented range picker, the "Run outcomes" donut, and the
/// "Recent runs" DataGrid with its filter toolbar — all inside the page ScrollViewer.
/// </summary>
public sealed class OverviewView : ViewBase<OverviewViewModel>
{
    private static ThemeTokens Tokens => ThemeManager.Current;

    private OverviewViewModel _vm = null!;
    private Chart _chart = null!;
    private Chart _donut = null!;
    private DataGrid _grid = null!;
    private DataGridColumn _startedColumn = null!;

    protected override Control BuildView(OverviewViewModel vm)
    {
        _vm = vm;

        var column = View.VStack(BuildStatRow(vm), BuildOverviewRow(vm), BuildRunsBlock(vm)).Gap(StackGap.Lg).Build();
        column.Padding = new Padding(16);
        // Chart series colors are data-semantic snapshots (spec §7) — re-resolve them from the
        // live tokens whenever the theme flips.
        column.Add(new ThemeHook(ApplySemanticChartColors));

        var scroll = View.ScrollViewer(column).Build();
        var host = new Panel { Surface = SurfaceLevel.Base };
        host.Add(scroll);
        return host;
    }

    // ── Stat row ──

    private static Control BuildStatRow(OverviewViewModel vm)
    {
        var cards = vm.Stats.Select(BuildStatCard).ToArray();
        return View.UniformGrid(cards).Columns(4).Spacing(16, 16).Build();
    }

    private static Control BuildStatCard(StatSeed seed)
    {
        var stat = View.Stat(seed.Label, seed.Value, icon: seed.Icon);
        var badge = View.Badge(seed.BadgeText, seed.BadgeVariant, Badge.BadgeSize.Sm, seed.BadgeIcon);
        var caption = View.Label(seed.Caption).FontSize(FontSize.Caption).Muted().Build();
        var delta = View.HStack(badge, caption).Gap(StackGap.Sm).Align(StackAlign.Center).Build();

        var card = new Card();
        card.Add(stat);
        card.Add(delta);
        return card;
    }

    // ── Chart + donut row ──

    private Control BuildOverviewRow(OverviewViewModel vm)
    {
        var chartCard = BuildChartCard(vm);
        var donutCard = BuildDonutCard();
        donutCard.Margin = new Margin(16, 0, 0, 0);
        return View.DockPanel().Dock(donutCard, DockPosition.Right).Fill(chartCard).Build();
    }

    private Control BuildChartCard(OverviewViewModel vm)
    {
        var title = View.Label("Jobs per hour").FontSize(FontSize.Title).Build();
        var caption = View.Label("Completed vs failed runs").FontSize(FontSize.Caption).Muted().Build();
        var titleBlock = View.VStack(title, caption).Gap(StackGap.None).Build();

        var range = View.SegmentedControl()
            .Items([.. vm.ChartRanges.Select(r => r.Label)])
            .SelectedIndex(vm.RangeIndex)
            .Size(FontSize.Sm)
            .OnSelectionChanged(index => vm.RangeIndex = index)
            .Build();

        var header = View.DockPanel().Dock(range, DockPosition.Right).Fill(titleBlock).Build();

        _chart = new Chart
        {
            Kind = Chart.ChartKind.Area,
            Height = 240,
            ShowLegend = true,
            ShowGrid = true,
        };
        _chart.Bind(vm, x => x.RangeIndex, _ => ApplyRange(vm.CurrentRange));

        var card = new Card();
        card.Add(header);
        card.Add(_chart);
        return card;
    }

    /// <summary>
    /// Replace both series with the range's tables — new same-named <see cref="ChartSeries"/>
    /// instances, so the chart's built-in data animation plays on every switch.
    /// </summary>
    private void ApplyRange(ChartRange range)
    {
        _chart.Labels = range.XLabels;
        _chart.YMax = range.YMax;
        _chart.ClearSeries();
        _chart.AddSeries(
            new ChartSeries("Completed", range.Completed) { Color = Tokens.Success.Base, Kind = Chart.ChartKind.Area }
        );
        _chart.AddSeries(
            new ChartSeries("Failed", range.Failed) { Color = Tokens.Destructive.Base, Kind = Chart.ChartKind.Line }
        );
    }

    private Control BuildDonutCard()
    {
        var title = View.Label("Run outcomes").FontSize(FontSize.Title).Build();
        var caption = View.Label("Last 24 hours").FontSize(FontSize.Caption).Muted().Build();

        _donut = new Chart
        {
            Kind = Chart.ChartKind.Donut,
            Height = 236,
            Labels = DashboardSeed.DonutLabels,
            Series = DashboardSeed.DonutValues,
            ShowCenterTotal = true,
            CenterCaption = DashboardSeed.DonutCenterCaption,
            ShowLegendValues = true,
        };
        ApplyDonutColors();

        var card = new Card { Width = 300 };
        card.Add(View.VStack(title, caption).Gap(StackGap.None).Build());
        card.Add(_donut);
        return card;
    }

    // Slice colors are outcome-semantic (spec §7 / GAP #1): Success, Destructive, and a neutral
    // for Queued — not the categorical chart palette.
    private void ApplyDonutColors() =>
        _donut.SliceColors = [Tokens.Success.Base, Tokens.Destructive.Base, Tokens.ForegroundSubtle];

    private void ApplySemanticChartColors()
    {
        ApplyRange(_vm.CurrentRange);
        ApplyDonutColors();
    }

    // ── Recent runs ──

    private Control BuildRunsBlock(OverviewViewModel vm)
    {
        BuildGrid(vm);
        var block = View.VStack(BuildToolbar(vm), _grid).Gap(StackGap.Md).Build();
        _grid.Bind(vm, x => x.FilteredRuns, ApplyRuns);
        return block;
    }

    private Control BuildToolbar(OverviewViewModel vm)
    {
        var title = View.Label("Recent runs").FontSize(FontSize.Emphasis).Build();
        title.FontWeight = 600;
        var total = View.Badge(DashboardSeed.RunsBadgeText, Badge.BadgeVariant.Secondary, Badge.BadgeSize.Sm);
        var selected = View.Label().FontSize(FontSize.Caption).Muted().Build();
        selected.BindText(vm, x => x.SelectedCountText);

        var retry = View.Button("Retry run")
            .Variant(ButtonVariant.Secondary)
            .Size(ButtonSize.Sm)
            .Command(vm.RetryCommand)
            .Build();
        retry.Icon = IconKind.RefreshCw;
        retry.Bind(vm, x => x.CanRetry, can => retry.Enabled = can);

        var left = View.HStack(title, total, selected, retry).Gap(StackGap.Sm).Align(StackAlign.Center).Build();

        var statusFilter = new ComboBox { Width = 150 };
        statusFilter.Items.AddRange(vm.StatusFilters);
        statusFilter.SelectedIndex = 0;
        statusFilter.SelectionChanged += index => vm.StatusFilterIndex = Math.Max(0, index);

        var dateFilter = new DatePicker { Width = 160, SelectedDate = DashboardSeed.FilterDate };

        var refresh = View.Button().Variant(ButtonVariant.Ghost).Size(ButtonSize.Sm).Command(vm.RefreshCommand).Build();
        refresh.Icon = IconKind.RotateCw;

        var right = View.HStack(statusFilter, dateFilter, refresh).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        right.Margin = new Margin(Tokens.SpacingMd, 0, 0, 0);

        return View.DockPanel().Dock(right, DockPosition.Right).Fill(left).Build();
    }

    private void BuildGrid(OverviewViewModel vm)
    {
        _grid = new DataGrid { ShowSelectionColumn = true, IsSortable = true };
        _grid.Columns.Add(DataGridColumn.Hosted<JobRun>("Job", BuildJobCell, text: r => r.Job, flex: 3));
        _grid.Columns.Add(DataGridColumn.Custom<JobRun>("Trigger", PaintTriggerCell, text: r => r.Trigger, flex: 2));
        _grid.Columns.Add(DataGridColumn.Custom<JobRun>("Status", PaintStatusCell, text: r => StatusLabel(r.Status), width: 112));
        _grid.Columns.Add(DataGridColumn.Custom<JobRun>("Duration", PaintDurationCell, text: null, width: 160, sortable: false));
        _startedColumn = DataGridColumn.Custom<JobRun>(
            "Started",
            PaintStartedCell,
            text: r => r.Status == RunStatus.Queued ? "" : r.Started,
            width: 96
        );
        _grid.Columns.Add(_startedColumn);
        _grid.Columns.Add(
            DataGridColumn.Custom<JobRun>("", PaintKebabCell, text: null, width: 44, sortable: false, onClick: OpenRowMenu)
        );
        _grid.CheckedChanged += items => vm.SetChecked([.. items.OfType<JobRun>()]);
    }

    /// <summary>
    /// Publish the working set: reassigning ItemsSource resets the grid's checked set, scroll,
    /// and sorted order (documented DataGrid behavior), so the default Started-descending sort
    /// is re-applied and the VM's checked mirror cleared on every pass.
    /// </summary>
    private void ApplyRuns(IReadOnlyList<JobRun> runs)
    {
        _grid.ItemsSource = runs.ToList();
        _grid.Height = _grid.HeaderHeight + Math.Max(runs.Count, 3) * _grid.RowHeight + 2;
        _grid.SortBy(_startedColumn, SortDirection.Descending);
        _vm.SetChecked([]);
        _vm.HostWindow?.PerformLayout();
    }

    // ── Cells ──

    private static Control BuildJobCell(JobRun run)
    {
        var plate = new IconPlate
        {
            Width = 26,
            Height = 26,
            Padding = new Padding(6),
        };
        plate.Add(View.Icon(run.Icon).Size(14).Color(ThemeColor.Muted).Build());
        var name = View.Label(run.Job).FontSize(FontSize.Body).Build();
        var cell = View.HStack(plate, name).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        MakeInert(cell);
        return cell;
    }

    private sealed class IconPlate : Panel
    {
        protected override BoxStyle ComputeBoxStyle() =>
            base.ComputeBoxStyle() with
            {
                Background = Tokens.Surface2,
                BorderColor = Tokens.BorderSubtle,
                BorderWidth = 1,
                Radius = new CornerRadius(Tokens.RadiusMd),
            };
    }

    private static void MakeInert(Control control)
    {
        control.IsHitTestVisible = false;
        if (control is ContainerControl container)
        {
            foreach (var child in container.Children)
                MakeInert(child);
        }
    }

    private static void PaintTriggerCell(DataGridCellPaintContext c)
    {
        var run = (JobRun)c.RowItem;
        bool cron = run.Trigger.Contains('*');
        c.Context.DrawText(
            run.Trigger,
            cron ? ThemeTokens.FontFamilyMono : c.Tokens.FontFamily,
            c.Tokens.FontSizeSmall,
            0,
            cron ? c.Tokens.ForegroundMuted : c.Tokens.Foreground,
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

    private static string StatusLabel(RunStatus status) => status.ToString();

    // Chip recipe mirrors the framework Badge fills: semantic Base + Foreground per outcome,
    // Surface3 + Foreground for the neutral Queued (Badge's Secondary recipe).
    private static (Color Bg, Color Fg) StatusChipColors(ThemeTokens tokens, RunStatus status) =>
        status switch
        {
            RunStatus.Running => (tokens.Info.Base, tokens.Info.Foreground),
            RunStatus.Completed => (tokens.Success.Base, tokens.Success.Foreground),
            RunStatus.Failed => (tokens.Destructive.Base, tokens.Destructive.Foreground),
            RunStatus.Retrying => (tokens.Warning.Base, tokens.Warning.Foreground),
            _ => (tokens.Surface3, tokens.Foreground),
        };

    private static void PaintStatusCell(DataGridCellPaintContext c)
    {
        var run = (JobRun)c.RowItem;
        var (bg, fg) = StatusChipColors(c.Tokens, run.Status);
        string label = StatusLabel(run.Status);
        var (textWidth, _) = c.Context.MeasureText(label, c.Tokens.FontFamily, c.Tokens.FontSizeCaption, 0);
        float h = 20;
        float w = textWidth + 16;
        float x = c.Bounds.X + c.Padding;
        float y = c.Bounds.Y + (c.Bounds.Height - h) / 2f;
        c.Context.FillRoundedRect(x, y, w, h, h / 2f, bg);
        c.Context.DrawText(label, c.Tokens.FontFamily, c.Tokens.FontSizeCaption, 0, fg, x, y, w, h, hAlign: 1, vAlign: 1);
    }

    private static void PaintDurationCell(DataGridCellPaintContext c)
    {
        var run = (JobRun)c.RowItem;
        float x = c.Bounds.X + c.Padding;

        if (run is { Status: RunStatus.Running, Progress: { } progress })
        {
            const float trackWidth = 96;
            const float trackHeight = 6;
            float trackY = c.Bounds.Y + (c.Bounds.Height - trackHeight) / 2f;
            c.Context.FillRoundedRect(x, trackY, trackWidth, trackHeight, trackHeight / 2f, c.Tokens.Surface3);
            c.Context.FillRoundedRect(
                x,
                trackY,
                (float)(trackWidth * progress),
                trackHeight,
                trackHeight / 2f,
                c.Tokens.Primary.Base
            );
            DrawMono(c, $"{progress * 100:0}%", x + trackWidth + 8, c.Tokens.Foreground);
            return;
        }

        string text =
            run.Status == RunStatus.Queued ? DashboardSeed.QueuedCellText(run.Trigger)
            : run.Duration is { } duration ? DashboardSeed.FormatDuration(duration)
            : "—";
        DrawMono(c, text, x, c.Tokens.ForegroundMuted);
    }

    private static void PaintStartedCell(DataGridCellPaintContext c)
    {
        var run = (JobRun)c.RowItem;
        DrawMono(c, run.Started, c.Bounds.X + c.Padding, c.Tokens.ForegroundMuted);
    }

    private static void DrawMono(DataGridCellPaintContext c, string text, float x, Color color)
    {
        c.Context.DrawText(
            text,
            ThemeTokens.FontFamilyMono,
            c.Tokens.FontSizeSmall,
            0,
            color,
            x,
            c.Bounds.Y,
            c.Bounds.X + c.Bounds.Width - c.Padding - x,
            c.Bounds.Height,
            hAlign: 0,
            vAlign: 1,
            wordWrap: false,
            trim: true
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

    private void OpenRowMenu(DataGridCellMouseContext c)
    {
        if (c.RowItem is not JobRun run)
            return;
        c.Handled = true;
        if (_vm.HostWindow is not { } window || window.Handle == IntPtr.Zero)
            return;

        var menu = new ContextMenu();
        menu.Items.Add(
            new MenuItem
            {
                Text = "Retry",
                Icon = IconKind.RefreshCw,
                Command = new RelayCommand(() => _vm.RetryRun(run)),
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "View log",
                Icon = IconKind.FileText,
                Command = new RelayCommand(() => { }),
            }
        );
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(
            new MenuItem
            {
                Text = "Cancel run",
                Icon = IconKind.CircleX,
                Variant = SemanticVariant.Destructive,
                Command = new RelayCommand(() => { }),
            }
        );
        menu.Show(window.Handle, c.Grid);
    }

    /// <summary>Invisible tree member that re-runs a callback on every theme flip; the base
    /// Control already manages the TokensChanged subscription lifetime.</summary>
    private sealed class ThemeHook : Control
    {
        private readonly Action _onThemeChanged;

        public ThemeHook(Action onThemeChanged)
        {
            _onThemeChanged = onThemeChanged;
            IsHitTestVisible = false;
        }

        public override Size MeasureOverride(Size available) => new(0, 0);

        protected override void OnThemeChanged()
        {
            base.OnThemeChanged();
            _onThemeChanged();
        }
    }
}
