using System.Collections.ObjectModel;
using System.Windows;

namespace Darkraise.WpfEx.ViewModels;

public partial class PaginationViewModel
{
    /// <summary>
    /// PaginationViewModel that manages its own page list display (not bound to a Pagination control).
    /// </summary>
    public class WithoutControl : PaginationViewModel
    {
        private const int PagesDisplayed = 5;
        private const int MaxPagesDisplayed = 7;

        private ObservableCollection<int>? _pageList;
        private Visibility _showPrev = Visibility.Collapsed;
        private Visibility _showNext = Visibility.Collapsed;
        private bool _isLastPageEnabled;
        private bool _isFirstPageEnabled;

        /// <summary>
        /// Gets the list of visible page numbers.
        /// </summary>
        public ObservableCollection<int>? PageList
        {
            get => _pageList;
            private set => Set(ref _pageList, value, nameof(PageList));
        }

        /// <summary>
        /// Gets the visibility of the "..." before the page numbers.
        /// </summary>
        public Visibility ShowPreviousDots
        {
            get => _showPrev;
            private set => Set(ref _showPrev, value, nameof(ShowPreviousDots));
        }

        /// <summary>
        /// Gets the visibility of the "..." after the page numbers.
        /// </summary>
        public Visibility ShowNextDots
        {
            get => _showNext;
            private set => Set(ref _showNext, value, nameof(ShowNextDots));
        }

        /// <summary>
        /// Gets or sets whether the first page button is enabled.
        /// </summary>
        public bool IsFirstPageEnabled
        {
            get => _isFirstPageEnabled;
            set => Set(ref _isFirstPageEnabled, value, nameof(IsFirstPageEnabled));
        }

        /// <summary>
        /// Gets or sets whether the last page button is enabled.
        /// </summary>
        public bool IsLastPageEnabled
        {
            get => _isLastPageEnabled;
            set => Set(ref _isLastPageEnabled, value, nameof(IsLastPageEnabled));
        }

        /// <summary>
        /// Determines which page numbers to display.
        /// </summary>
        protected virtual void DeterminePageList()
        {
            IsLastPageEnabled = CurrentPage != TotalPage;
            IsFirstPageEnabled = CurrentPage != 1;

            if (TotalPage <= MaxPagesDisplayed)
            {
                PageList = new ObservableCollection<int>(Enumerable.Range(1, TotalPage));
                ShowNextDots = Visibility.Collapsed;
                ShowPreviousDots = Visibility.Collapsed;
            }
            else
            {
                if (CurrentPage <= MaxPagesDisplayed / 2)
                {
                    PageList = new ObservableCollection<int>(Enumerable.Range(1, MaxPagesDisplayed - (PagesDisplayed / 2)));
                    ShowNextDots = Visibility.Visible;
                    ShowPreviousDots = Visibility.Collapsed;
                }
                else if (CurrentPage > TotalPage - (MaxPagesDisplayed / 2))
                {
                    PageList = new ObservableCollection<int>(Enumerable.Range(TotalPage - PagesDisplayed + 1, PagesDisplayed));
                    ShowNextDots = Visibility.Collapsed;
                    ShowPreviousDots = Visibility.Visible;
                }
                else
                {
                    PageList = new ObservableCollection<int>(
                        Enumerable.Range(CurrentPage - (PagesDisplayed / 2), PagesDisplayed)
                    );
                    ShowNextDots = Visibility.Visible;
                    ShowPreviousDots = Visibility.Visible;
                }
            }
        }

        /// <inheritdoc />
        protected override void OnAfterTotalPageChanged()
        {
            DeterminePageList();
        }

        /// <inheritdoc />
        protected override void OnAfterCurrentPageChanged()
        {
            DeterminePageList();
        }
    }
}
