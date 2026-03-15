using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Darkraise.WpfEx.Controls;

/// <summary>
/// Custom pagination control for navigating through pages of data.
/// </summary>
public class Pagination : Control
{
    /// <summary>
    /// Dependency property for NavigationButtonStyle.
    /// </summary>
    public static readonly DependencyProperty NavigationButtonStyleProperty = DependencyProperty.Register(
        nameof(NavigationButtonStyle),
        typeof(Style),
        typeof(Pagination),
        new FrameworkPropertyMetadata(default(Style))
    );

    /// <summary>
    /// Gets or sets the style for navigation buttons.
    /// </summary>
    public Style NavigationButtonStyle
    {
        get => (Style)GetValue(NavigationButtonStyleProperty);
        set => SetValue(NavigationButtonStyleProperty, value);
    }

    /// <summary>
    /// Dependency property for PaginationListBoxStyle.
    /// </summary>
    public static readonly DependencyProperty PaginationListBoxStyleProperty = DependencyProperty.Register(
        nameof(PaginationListBoxStyle),
        typeof(Style),
        typeof(Pagination),
        new FrameworkPropertyMetadata(default(Style))
    );

    /// <summary>
    /// Gets or sets the style for the page list box.
    /// </summary>
    public Style PaginationListBoxStyle
    {
        get => (Style)GetValue(PaginationListBoxStyleProperty);
        set => SetValue(PaginationListBoxStyleProperty, value);
    }

    /// <summary>
    /// Dependency property for ThreeDotsContentTemplate.
    /// </summary>
    public static readonly DependencyProperty ThreeDotsContentTemplateProperty = DependencyProperty.Register(
        nameof(ThreeDotsContentTemplate),
        typeof(DataTemplate),
        typeof(Pagination),
        new FrameworkPropertyMetadata(default(DataTemplate))
    );

    /// <summary>
    /// Gets or sets the template for the "..." indicators.
    /// </summary>
    public DataTemplate ThreeDotsContentTemplate
    {
        get => (DataTemplate)GetValue(ThreeDotsContentTemplateProperty);
        set => SetValue(ThreeDotsContentTemplateProperty, value);
    }

    /// <summary>
    /// Dependency property for TotalPages.
    /// </summary>
    public static readonly DependencyProperty TotalPagesProperty = DependencyProperty.Register(
        nameof(TotalPages),
        typeof(int),
        typeof(Pagination),
        new FrameworkPropertyMetadata(
            0,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            TotalPagePropertyChangedCallback
        )
    );

    /// <summary>
    /// Gets or sets the total number of pages.
    /// </summary>
    public int TotalPages
    {
        get => (int)GetValue(TotalPagesProperty);
        set => SetValue(TotalPagesProperty, value);
    }

    private static void TotalPagePropertyChangedCallback(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var pagination = (Pagination)d;
        DeterminePageList(pagination);
    }

    /// <summary>
    /// Dependency property for VisiblePageCount.
    /// </summary>
    public static readonly DependencyProperty VisiblePageCountProperty = DependencyProperty.Register(
        nameof(VisiblePageCount),
        typeof(int),
        typeof(Pagination),
        new FrameworkPropertyMetadata(5)
    );

    /// <summary>
    /// Gets or sets the number of visible page buttons.
    /// </summary>
    public int VisiblePageCount
    {
        get => (int)GetValue(VisiblePageCountProperty);
        set => SetValue(VisiblePageCountProperty, value);
    }

    /// <summary>
    /// Dependency property for MaxVisiblePageCount.
    /// </summary>
    public static readonly DependencyProperty MaxVisiblePageCountProperty = DependencyProperty.Register(
        nameof(MaxVisiblePageCount),
        typeof(int),
        typeof(Pagination),
        new FrameworkPropertyMetadata(7)
    );

    /// <summary>
    /// Gets or sets the maximum number of visible page buttons.
    /// </summary>
    public int MaxVisiblePageCount
    {
        get => (int)GetValue(MaxVisiblePageCountProperty);
        set => SetValue(MaxVisiblePageCountProperty, value);
    }

    /// <summary>
    /// Dependency property for CurrentPage.
    /// </summary>
    public static readonly DependencyProperty CurrentPageProperty = DependencyProperty.Register(
        nameof(CurrentPage),
        typeof(int),
        typeof(Pagination),
        new FrameworkPropertyMetadata(
            1,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            CurrentPagePropertyChangedCallback,
            CoerceCurrentPage
        )
    );

    private static object CoerceCurrentPage(DependencyObject d, object baseValue)
    {
        var pagination = (Pagination)d;
        var value = (int)baseValue;
        var total = pagination.TotalPages;
        if (value < 1) return 1;
        if (total > 0 && value > total) return total;
        return value;
    }

    /// <summary>
    /// Gets or sets the current page number.
    /// </summary>
    public int CurrentPage
    {
        get => (int)GetValue(CurrentPageProperty);
        set => SetValue(CurrentPageProperty, value);
    }

    /// <summary>
    /// Dependency property for PageListSource.
    /// </summary>
    public static readonly DependencyProperty PageListSourceProperty = DependencyProperty.Register(
        nameof(PageListSource),
        typeof(ObservableCollection<int>),
        typeof(Pagination),
        new FrameworkPropertyMetadata(null)
    );

    /// <summary>
    /// Gets or sets the list of visible page numbers.
    /// </summary>
    public ObservableCollection<int> PageListSource
    {
        get => (ObservableCollection<int>)GetValue(PageListSourceProperty);
        set => SetValue(PageListSourceProperty, value);
    }

    /// <summary>
    /// Dependency property for PreviousDotsVisibility.
    /// </summary>
    public static readonly DependencyProperty PreviousDotsVisibilityProperty = DependencyProperty.Register(
        nameof(PreviousDotsVisibility),
        typeof(Visibility),
        typeof(Pagination),
        new FrameworkPropertyMetadata(Visibility.Collapsed)
    );

    /// <summary>
    /// Gets or sets the visibility of the "..." before page numbers.
    /// </summary>
    public Visibility PreviousDotsVisibility
    {
        get => (Visibility)GetValue(PreviousDotsVisibilityProperty);
        set => SetValue(PreviousDotsVisibilityProperty, value);
    }

    /// <summary>
    /// Dependency property for NextDotsVisibility.
    /// </summary>
    public static readonly DependencyProperty NextDotsVisibilityProperty = DependencyProperty.Register(
        nameof(NextDotsVisibility),
        typeof(Visibility),
        typeof(Pagination),
        new FrameworkPropertyMetadata(Visibility.Collapsed)
    );

    /// <summary>
    /// Gets or sets the visibility of the "..." after page numbers.
    /// </summary>
    public Visibility NextDotsVisibility
    {
        get => (Visibility)GetValue(NextDotsVisibilityProperty);
        set => SetValue(NextDotsVisibilityProperty, value);
    }

    /// <summary>
    /// Dependency property for IsFirstPageEnabled.
    /// </summary>
    public static readonly DependencyProperty IsFirstPageEnabledProperty = DependencyProperty.Register(
        nameof(IsFirstPageEnabled),
        typeof(bool),
        typeof(Pagination),
        new FrameworkPropertyMetadata(false)
    );

    /// <summary>
    /// Gets or sets whether the first page button is enabled.
    /// </summary>
    public bool IsFirstPageEnabled
    {
        get => (bool)GetValue(IsFirstPageEnabledProperty);
        set => SetValue(IsFirstPageEnabledProperty, value);
    }

    /// <summary>
    /// Dependency property for IsLastPageEnabled.
    /// </summary>
    public static readonly DependencyProperty IsLastPageEnabledProperty = DependencyProperty.Register(
        nameof(IsLastPageEnabled),
        typeof(bool),
        typeof(Pagination),
        new FrameworkPropertyMetadata(false)
    );

    /// <summary>
    /// Gets or sets whether the last page button is enabled.
    /// </summary>
    public bool IsLastPageEnabled
    {
        get => (bool)GetValue(IsLastPageEnabledProperty);
        set => SetValue(IsLastPageEnabledProperty, value);
    }

    /// <summary>
    /// Dependency property for ItemSize.
    /// </summary>
    public static readonly DependencyProperty ItemSizeProperty = DependencyProperty.Register(
        nameof(ItemSize),
        typeof(double),
        typeof(Pagination),
        new FrameworkPropertyMetadata(30d)
    );

    /// <summary>
    /// Gets or sets the size of pagination items.
    /// </summary>
    public double ItemSize
    {
        get => (double)GetValue(ItemSizeProperty);
        set => SetValue(ItemSizeProperty, value);
    }

    private static void CurrentPagePropertyChangedCallback(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var pagination = (Pagination)d;
        var args = new RoutedPropertyChangedEventArgs<int>((int)e.OldValue, (int)e.NewValue)
        {
            RoutedEvent = CurrentPageChangedEvent
        };
        pagination.RaiseEvent(args);
        DeterminePageList(pagination);
    }

    /// <summary>
    /// Routed event for when CurrentPage changes.
    /// </summary>
    public static readonly RoutedEvent CurrentPageChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(CurrentPage),
        RoutingStrategy.Bubble,
        typeof(RoutedPropertyChangedEventHandler<int>),
        typeof(Pagination)
    );

    /// <summary>
    /// Event raised when the current page changes.
    /// </summary>
    public event RoutedPropertyChangedEventHandler<int> CurrentPageChanged
    {
        add => AddHandler(CurrentPageChangedEvent, value);
        remove => RemoveHandler(CurrentPageChangedEvent, value);
    }

    /// <summary>Command to navigate to the next page.</summary>
    public static readonly RoutedCommand NextPageCommand = new();
    /// <summary>Command to navigate to the previous page.</summary>
    public static readonly RoutedCommand PreviousPageCommand = new();
    /// <summary>Command to navigate to the first page.</summary>
    public static readonly RoutedCommand FirstPageCommand = new();
    /// <summary>Command to navigate to the last page.</summary>
    public static readonly RoutedCommand LastPageCommand = new();

    static Pagination()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Pagination), new FrameworkPropertyMetadata(typeof(Pagination)));
    }

    /// <summary>
    /// Creates a new Pagination control instance.
    /// </summary>
    public Pagination()
    {
        PageListSource = [];
        CommandBindings.Add(new CommandBinding(NextPageCommand, NextPageHandler,
            (s, e) => e.CanExecute = ((Pagination)s).CurrentPage < ((Pagination)s).TotalPages));
        CommandBindings.Add(new CommandBinding(PreviousPageCommand, PreviousPageHandler,
            (s, e) => e.CanExecute = ((Pagination)s).CurrentPage > 1));
        CommandBindings.Add(new CommandBinding(FirstPageCommand, FirstPageHandler));
        CommandBindings.Add(new CommandBinding(LastPageCommand, LastPageHandler));
    }

    private void NextPageHandler(object sender, ExecutedRoutedEventArgs executedRoutedEventArgs)
    {
        if (executedRoutedEventArgs.Handled) return;
        CurrentPage++;
        executedRoutedEventArgs.Handled = true;
    }

    private void PreviousPageHandler(object sender, ExecutedRoutedEventArgs executedRoutedEventArgs)
    {
        if (executedRoutedEventArgs.Handled) return;
        CurrentPage--;
        executedRoutedEventArgs.Handled = true;
    }

    private void FirstPageHandler(object sender, ExecutedRoutedEventArgs executedRoutedEventArgs)
    {
        if (executedRoutedEventArgs.Handled) return;
        CurrentPage = 1;
        executedRoutedEventArgs.Handled = true;
    }

    private void LastPageHandler(object sender, ExecutedRoutedEventArgs executedRoutedEventArgs)
    {
        if (executedRoutedEventArgs.Handled) return;
        CurrentPage = TotalPages;
        executedRoutedEventArgs.Handled = true;
    }

    private static void DeterminePageList(Pagination pagination)
    {
        if (pagination.TotalPages == 0)
        {
            pagination.PageListSource = [];
            pagination.NextDotsVisibility = Visibility.Collapsed;
            pagination.PreviousDotsVisibility = Visibility.Collapsed;
            pagination.IsLastPageEnabled = false;
            pagination.IsFirstPageEnabled = false;
            return;
        }

        pagination.IsLastPageEnabled = pagination.CurrentPage != pagination.TotalPages;
        pagination.IsFirstPageEnabled = pagination.CurrentPage != 1;

        if (pagination.TotalPages <= pagination.MaxVisiblePageCount)
        {
            pagination.PageListSource = new ObservableCollection<int>(Enumerable.Range(1, pagination.TotalPages));
            pagination.NextDotsVisibility = Visibility.Collapsed;
            pagination.PreviousDotsVisibility = Visibility.Collapsed;
        }
        else
        {
            if (pagination.CurrentPage <= pagination.MaxVisiblePageCount / 2)
            {
                pagination.PageListSource = new ObservableCollection<int>(
                    Enumerable.Range(1, pagination.MaxVisiblePageCount - (pagination.VisiblePageCount / 2))
                );
                pagination.NextDotsVisibility = Visibility.Visible;
                pagination.PreviousDotsVisibility = Visibility.Collapsed;
            }
            else if (pagination.CurrentPage > pagination.TotalPages - (pagination.MaxVisiblePageCount / 2))
            {
                pagination.PageListSource = new ObservableCollection<int>(
                    Enumerable.Range(
                        pagination.TotalPages - pagination.VisiblePageCount + 1,
                        pagination.VisiblePageCount
                    )
                );
                pagination.NextDotsVisibility = Visibility.Collapsed;
                pagination.PreviousDotsVisibility = Visibility.Visible;
            }
            else
            {
                pagination.PageListSource = new ObservableCollection<int>(
                    Enumerable.Range(
                        pagination.CurrentPage - (pagination.VisiblePageCount / 2),
                        pagination.VisiblePageCount
                    )
                );
                pagination.NextDotsVisibility = Visibility.Visible;
                pagination.PreviousDotsVisibility = Visibility.Visible;
            }
        }
    }
}
