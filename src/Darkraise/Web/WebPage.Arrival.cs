using Darkraise.Css;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// A page of the web appears before its files are all there: once the style sheets that its head names are read, or have
// taken their time. The rest arrives in the page shown, and the page is complete once nothing is on its way.
public sealed partial class WebPage
{
    /// <summary>
    /// Raised on the owner thread, in a post of its own, when <see cref="IsComplete"/> became true for the page shown. It comes
    /// once for each page that is loaded, and not for one that another page takes the place of before.
    /// </summary>
    public event EventHandler? Completed;

    /// <summary>
    /// Gets whether nothing of the page shown is on its way any more: its style sheets, scripts and images are read or have
    /// failed, and its scripts were told so by the <c>load</c> event. A page of the web is shown before that, and any other page
    /// when its files are there. True without a page. What the page asks for later does not change it.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public bool IsComplete
    {
        get
        {
            CheckAccess();
            return _current is not { HasEnded: false };
        }
    }

    // A single image has its bytes already, and its size is its title.
    private bool AppearsEarly(Load load) => HasNetwork && load is { Identity.IsWeb: true, IsImage: false };

    // Shows the page that waits for its sheets when they take too long.
    private void ShowLate()
    {
        if (_loading is not { ShowBy: { } at } load || _host.Now < at)
            return;
        load.ShowBy = null;
        load.SheetsRead = true;
        TryComplete(load);
    }

    // A sheet of a page that appears early has arrived, or failed.
    private void SheetArrived(Load load)
    {
        load.HasNewSheets = true;
        if (IsLive(load))
        {
            _movesContent = true;
            TakeSheets(load);
        }
        else if (!load.IsReadingHeadSheets)
            LoadSheets(load);
    }

    private static void TakeSheets(Load load)
    {
        if (!load.HasNewSheets)
            return;
        load.HasNewSheets = false;
        load.Styles.SheetsRead();
    }

    private void ImagesRead(Load load)
    {
        load.HeadersRead = true;
        TryComplete(load);
        if (!IsLive(load))
            return;
        ImagesMoved();
        TryEnd(load);
    }

    // How much longer than a layout took the page waits for more images before it is laid out for them again.
    private const int ImagePause = 4;

    // When the page is laid out for the images that have a size since the last time, and how long that took.
    private TimeSpan? _imagesDue;
    private (TimeSpan End, TimeSpan Length) _lastLayout;

    // An image has a size now, and what is around it moves. While many arrive one after another a page that is slow to lay
    // out is not laid out for each; a script that asks for its layout gets them all.
    private void ImagesMoved()
    {
        _movesContent = true;
        if (_current is { HasEnded: false } && _lastLayout.End + ImagePause * _lastLayout.Length is var due && due > _host.Now)
            _imagesDue ??= due;
        else
            _layoutDirty = true;
    }

    // A font came or went: the text that uses it is laid out again with the images that came.
    private void FontsMoved(Load load)
    {
        if (!IsLive(load))
            return;
        ImagesMoved();
        if (!load.HasEnded && !load.Fonts.IsLoading)
            _host.Post(() => TryEnd(load));
    }

    private void TakeImages()
    {
        if (_imagesDue is not { } due || !IsBusy && _host.Now < due)
            return;
        _imagesDue = null;
        _layoutDirty = true;
    }

    private bool IsAllThere(Load load) =>
        !load.IsReadingSheets
        && !load.Styles.HasNewLinks
        && !load.Images.IsReadingRequested
        && !load.Fonts.IsLoading
        && !load.Frames.Exists(HoldsLoad)
        && (_layoutStopped is not null || _imagesDue is null)
        && (_layoutStopped is not null || load.Scripting is null or { Engine.StoppedBy: not null } or { Dom.HasLoaded: true });

    // The end of a load whose page is shown already: what the page names from now on is asked for as a page asks that is there.
    private void TryEnd(Load load)
    {
        if (load.HasEnded || !IsLive(load) || IsBusy || !IsAllThere(load))
            return;
        load.HasEnded = true;
        load.ForgetPlaces();
        load.Files.Loaded();
        if (_refresh is null && !load.IsStopped)
            SetRefresh(load);
        ProgressMoved();
        TellCompleted(load);
    }

    private void TellCompleted(Load load)
    {
        // The page that made a blank document hears of it when the frame shows it.
        if (load.IsBlank || Completed is null && _place is null)
            return;
        _host.Post(() =>
        {
            if (_disposed || !IsLive(load))
                return;
            if (_place is not null)
                FrameCompleted(_place);
            Completed?.Invoke(this, EventArgs.Empty);
        });
    }

    // Where a style sheet is named: how manieth of the links, styles, scripts, images and frames of the markup names it, and
    // whether that stands in the head. A sheet that a script put there holds up nothing.
    private readonly record struct SheetPlace(int Order, bool IsOfHead)
    {
        public static SheetPlace None { get; } = new(int.MaxValue, false);

        public SheetPlace Before(SheetPlace other) => new(Math.Min(Order, other.Order), IsOfHead || other.IsOfHead);
    }

    private sealed partial class Load
    {
        private readonly Dictionary<HtmlElement, SheetPlace> _places = new(ReferenceEqualityComparer.Instance);

        // The sheets that others may import from, by where they were read.
        private readonly Dictionary<string, SheetPlace> _importers = new(StringComparer.Ordinal);

        // The page is shown before its files are there.
        internal bool IsEarly { get; set; }

        // When it is shown whatever sheets are missing; null once it is, and for a page that waits for its files.
        internal TimeSpan? ShowBy { get; set; }

        // Its files are there and its scripts know it.
        internal bool HasEnded { get; set; }

        // The user stopped it.
        internal bool IsStopped { get; set; }

        // Sheets have arrived since the rules were last built.
        internal bool HasNewSheets { get; set; }

        internal WebLoadProgress Progress { get; set; } = WebLoadProgress.None;

        internal bool IsReadingHeadSheets => _unread.Values.Any(place => place.IsOfHead);

        // The elements of the markup whose order counts, found as the document is scanned.
        internal void Place(HtmlElement element)
        {
            if (element.LocalName is not ("link" or "style" or "script" or "img" or "iframe" or "base"))
                return;
            bool isOfHead = false;
            for (HtmlElement? around = element.ParentElement; around is not null && !isOfHead; around = around.ParentElement)
                isOfHead = around.LocalName == "head";
            _places[element] = new SheetPlace(_places.Count, isOfHead);
        }

        // How many of those elements there are so far.
        internal int Places => _places.Count;

        internal int? PlaceIn(HtmlElement element) => _places.TryGetValue(element, out SheetPlace place) ? place.Order : null;

        internal int OrderOf(HtmlElement element) =>
            _places.TryGetValue(element, out SheetPlace place) ? place.Order : int.MaxValue;

        // HTML §4.12.1: a script of the markup runs once the sheets named before it are read.
        internal bool IsReadingSheetsBefore(int order) => _unread.Values.Any(place => place.Order < order);

        private SheetPlace PlaceOf(HtmlElement link) =>
            _places.TryGetValue(link, out SheetPlace place)
            && link.GetAttributeValue("rel") is { } rel
            && rel.Split([' ', '\t', '\n', '\f', '\r']).Contains("stylesheet", StringComparer.OrdinalIgnoreCase)
                ? place
                : SheetPlace.None;

        // A sheet has the place of the one that imports it.
        private SheetPlace PlaceOfImport(string href, string? source)
        {
            // Nothing waits for a sheet any more, or a script makes up one address after the other.
            if (HasEnded || href.Length is 0 or > MaxImportAddress)
                return SheetPlace.None;
            if (source is not null)
                return _importers.TryGetValue(source, out SheetPlace importer) ? importer : SheetPlace.None;
            if (_placesOfImports.TryGetValue(href, out SheetPlace place))
                return place;
            if (_placesOfImports.Count >= MaxSheets)
                return SheetPlace.None;
            return _placesOfImports[href] = ImportingStyles()
                .Where(style => style.Text.Contains(href, StringComparison.Ordinal))
                .Select(style => style.Place)
                .DefaultIfEmpty(SheetPlace.None)
                .First();
        }

        private const int MaxImportAddress = 2048;

        // Imports stand at the start of a style element.
        private const int MaxImportText = 64 * 1024;
        private const int MaxImportTexts = 1024 * 1024;

        private readonly Dictionary<string, SheetPlace> _placesOfImports = new(StringComparer.Ordinal);
        private List<(string Text, SheetPlace Place)>? _importingStyles;

        private List<(string Text, SheetPlace Place)> ImportingStyles()
        {
            if (_importingStyles is { } known)
                return known;
            _importingStyles = [];
            int length = 0;
            foreach ((HtmlElement element, SheetPlace place) in _places)
            {
                if (element.LocalName != "style" || length > MaxImportTexts)
                    continue;
                string text = (element.FirstChild as HtmlTextNode)?.Text ?? "";
                if (!text.Contains("@import", StringComparison.OrdinalIgnoreCase))
                    continue;
                _importingStyles.Add((text.Length > MaxImportText ? text[..MaxImportText] : text, place));
                length += Math.Min(text.Length, MaxImportText);
            }
            return _importingStyles;
        }

        private void CanImport(string location, SheetPlace place)
        {
            if (place == SheetPlace.None || HasEnded)
                return;
            if (_importers.TryGetValue(location, out SheetPlace known))
                _importers[location] = known.Before(place);
            else if (_importers.Count < MaxSheets && location.Length <= MaxImportAddress)
                _importers[location] = place;
        }

        internal void ForgetPlaces()
        {
            _importers.Clear();
            _placesOfImports.Clear();
            _importingStyles = [];
        }
    }
}
