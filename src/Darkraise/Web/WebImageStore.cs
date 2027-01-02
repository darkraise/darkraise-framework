using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Svg;
using Darkraise.IO;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>Where an image of a display list stands.</summary>
public enum WebImageState
{
    /// <summary>Its size or pixels are still being read: it is drawn empty, as Chrome draws an image not yet decoded.</summary>
    Loading,

    /// <summary>Its pixels are ready: <see cref="WebImageStore.FrameOf"/> gives them.</summary>
    Shown,

    /// <summary>It is missing, refused, blocked or cannot be decoded: a browser draws its broken-image box.</summary>
    Broken,

    /// <summary>A limit keeps it from being drawn (pixels, memory, no SVG rasterizer): it is drawn empty and reported.</summary>
    NotShown,
}

/// <summary>
/// One frame of an image, ready to draw: 8-bit BGRA with premultiplied alpha in sRGB, upright, at the size the page
/// draws it or its natural size, whichever is smaller; larger where a transform magnifies it.
/// </summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Stride">The bytes from one row to the next.</param>
/// <param name="Pixels">The rows. They belong to the page: read them on the owner thread, before its next post runs.</param>
/// <param name="Version">An id no other frame of the page has, for a painter's cache of uploaded bitmaps.</param>
public sealed record WebImageFrame(int Width, int Height, int Stride, ReadOnlyMemory<byte> Pixels, long Version);

/// <summary>
/// A page's images (D13). Natural sizes come from a header read while the page loads; pixels are decoded as host
/// background work once a display list draws an image, at most two at a time, converted to sRGB and turned upright,
/// downsized to the drawn size when that is at most half the natural size (the scale of the transforms around the image
/// counted, by powers of two), and kept under <see cref="WebLimits.ImageMemoryBudget"/> with images the latest display list
/// did not draw evicted first. Animated images play on the host's clock. SVG reaches the host's
/// <see cref="WebPageOptions.SvgRasterizer"/> after its external references are removed. Used on the page's owner thread.
/// </summary>
public sealed class WebImageStore
{
    // Chrome shows a GIF or WebP frame of 10 ms or less for 100 ms.
    private static readonly TimeSpan ShortestDelay = TimeSpan.FromMilliseconds(11);
    private static readonly TimeSpan ClampedDelay = TimeSpan.FromMilliseconds(100);

    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();

    private static readonly ColorConversionOptions ToFrame = new() { TargetFormat = SvgDocument.PixelFormat };

    private static long _versions;

    private readonly SvgTextOutlines _svgText;
    private readonly SvgTargets _svgTargets;
    private readonly SvgFiles _svgFiles;

    // Kept in place of an inline svg's text that is past the limit.
    private const string TooLargeSvg = "too large";
    private readonly WebPageOptions _options;
    private readonly IWebHost _host;
    private readonly PageIdentity _page;
    private readonly PageFiles _files;
    private readonly PageMemory _memory;
    private readonly StyleEngine _styles;
    private readonly CancellationToken _token;
    private readonly Func<bool> _alive;
    private readonly Action<bool> _changed;
    private readonly Dictionary<string, Entry> _byLocation = new(StringComparer.Ordinal);
    private readonly Dictionary<ImageKey, Entry> _bySource = [];
    private readonly Dictionary<HtmlElement, Entry> _inline = new(ReferenceEqualityComparer.Instance);
    private readonly List<Entry> _entries = [];
    private readonly Queue<Entry> _waiting = new();
    private readonly List<Entry> _animated = [];
    private HtmlDocument? _document;
    private int _headersPending;
    private Action? _headersDone;
    private long _paints;

    // The last paint whose images are all known.
    private long _painted;
    private long _held;
    private long _reserved;
    private double _scale = 1;
    private bool _closed;

    internal WebImageStore(
        WebPageOptions options,
        ITextMeasurer measurer,
        IWebHost host,
        PageIdentity page,
        PageFiles files,
        PageMemory memory,
        StyleEngine styles,
        Func<bool> alive,
        Action<bool> changed,
        CancellationToken token
    )
    {
        _options = options;
        _svgText = new SvgTextOutlines(measurer);
        _svgTargets = new SvgTargets(styles);
        _svgFiles = new SvgFiles(files, page, styles, Alive, () => changed(false));
        _host = host;
        _page = page;
        _files = files;
        _memory = memory;
        _styles = styles;
        _token = token;
        _alive = alive;
        _changed = changed;
        _empty = new Entry("", new HtmlElement("img"), "") { Status = Status.Broken };
        _noRoom = new Entry("", new HtmlElement("img"), "") { Status = Status.Refused };
    }

    /// <summary>Gets when an animated image drawn in the latest display list next shows another frame, or null.</summary>
    public TimeSpan? NextFrameAt
    {
        get
        {
            TimeSpan? next = null;
            foreach (Entry entry in _animated)
                if (entry.LastUsed == _paints && NextChange(entry) is { } at && (next is null || at < next))
                    next = at;
            return next;
        }
    }

    /// <summary>
    /// Gets whether an image is being read, decoded or rasterized, or waits for its turn: the images drawn are not final yet.
    /// </summary>
    public bool IsDecoding => DecodesInFlight > 0 || _waiting.Count > 0 || _headersPending > 0;

    // Decodes and rasterizations started and not yet back.
    internal int DecodesInFlight { get; private set; }

    // Bytes of pixels held (decodes in flight are reserved apart).
    internal long HeldBytes => _held;

    /// <summary>Gets where an image of a display list stands.</summary>
    /// <param name="item">An image of this page's latest display list.</param>
    /// <returns>Its state.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
    public WebImageState StateOf(ImageItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (Find(item) is not { } entry)
            return WebImageState.Broken;
        return entry.Status switch
        {
            Status.Reading => WebImageState.Loading,
            Status.Broken => WebImageState.Broken,
            Status.Refused => WebImageState.NotShown,
            _ when entry.Frames is not null => WebImageState.Shown,
            _ when entry.IsLeftOut => WebImageState.NotShown,
            _ => WebImageState.Loading,
        };
    }

    /// <summary>Gets the frame an image shows now, or null while it has none.</summary>
    /// <param name="item">An image of this page's latest display list.</param>
    /// <returns>The frame; an animated image's changes as the host's clock moves and the page updates.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
    public WebImageFrame? FrameOf(ImageItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Find(item) is { Frames: { } frames } entry ? frames[entry.ShownFrame].Frame : null;
    }

    // Starts the header read of every image the document names; done runs once all have come back.
    internal void ReadHeaders(HtmlDocument document, Action done)
    {
        _headersDone = done;
        _document = document;
        foreach (HtmlElement element in ConnectedImages())
        {
            if (Waits(element))
                continue;
            _requested.Add(element, new Request(KeyOf(element), EntryOf(element)));
            _named.Add(element);
        }
        if (_headersPending == 0)
            Finish();
    }

    // The images in the document that name a source, an empty one too.
    private IEnumerable<HtmlElement> ConnectedImages() =>
        _document?.DocumentElement is { } root
            ? FlatTree
                .ComposedDescendants(root)
                .OfType<HtmlElement>()
                .Where(element => IsImage(element) && (element.HasAttribute("src") || SourceOf(element) is not null))
            : [];

    // Past these an image's source is not looked up any more until older ones are given back: a script can name another
    // one without end.
    private const int MaxSources = 4096;
    private const long MaxSourceText = 256L * 1024 * 1024;
    private long _sourceText;

    // Giving back walks the document: one in this many of the sources looked up at a cap does it.
    private const int LookupsPerRelease = 64;
    private int _untilRelease;

    // The source each image was last asked for with, the images the document came with, and what is told of each image
    // once its source has loaded or failed.
    private readonly ConditionalWeakTable<HtmlElement, Request> _requested = [];
    private readonly List<HtmlElement> _named = [];

    private sealed record Request(ImageKey Key, Entry Entry)
    {
        public bool IsSettled { get; set; }
    }

    // Told of an image, whether it loaded, and what says if that still counts when its event is due.
    internal Action<HtmlElement, bool, Func<bool>>? Settled { get; set; }

    // The bytes behind an object URL of the page's scripts, null for one that names nothing.
    internal Func<string, ResourceLoadResult?>? Objects { get; set; }

    // The bytes an image was last given by an object URL, which is perhaps revoked by now.
    internal ResourceLoadResult? ObjectOf(HtmlElement element) =>
        _requested.TryGetValue(element, out Request? request) ? request.Entry.Object : null;

    // Visits the object URLs' bytes kept to draw them again, once those that nothing shows are given back.
    internal void TraceObjects(HeapTracer tracer)
    {
        if (!_entries.Exists(entry => entry.Object is not null))
            return;
        Release(objects: true);
        foreach (Entry entry in _entries)
            if (entry.Object is { } shown)
                DomBindings.TraceBytes(tracer, shown.Content);
    }

    // Whether a header is still being read, and the images a script made that are kept for it.
    internal bool IsReadingRequested => _headersPending > 0;

    internal IEnumerable<HtmlElement> Waiting =>
        _headersPending == 0 ? [] : _entries.Where(entry => entry.Status == Status.Reading).SelectMany(entry => entry.Waiting);

    // An image came into being or, again, its source was set: its header is read now, for complete, naturalWidth and its
    // load event, whether it is drawn or not. One that only moves in the document is not asked for again.
    internal void Ask(HtmlElement element, bool again)
    {
        if (_closed || !IsImage(element) || element.OwnerDocument is { Inert: not null })
            return;
        _next.Remove(element);
        ChooseAgain(element, again);
        if (Waits(element) || SourceOf(element) is null)
            return;
        ImageKey key = KeyOf(element);
        if (_requested.TryGetValue(element, out Request? known) && known.Key == key && !(again && known.IsSettled))
            return;
        Entry entry = EntryOf(element);
        AskFor(element, key, entry);
    }

    private void AskFor(HtmlElement element, ImageKey key, Entry entry)
    {
        var request = new Request(key, entry);
        _requested.AddOrUpdate(element, request);
        if (entry.Status == Status.Reading)
            entry.Waiting.Add(element);
        else
            Settle(element, request);
    }

    /// <summary>
    /// Holds the images of the markup behind a script to the policy that the script gave the page: a browser would not have met them
    /// yet. One that is named before the script too is there already.
    /// </summary>
    /// <param name="behind">The elements behind the script.</param>
    /// <param name="since">The number of policies that the page had before.</param>
    internal void Hold(IReadOnlyList<HtmlElement> behind, int since)
    {
        if (_closed || _page.Guard is not { IsActive: true } guard)
            return;
        var elements = new HashSet<HtmlElement>(behind, ReferenceEqualityComparer.Instance);
        foreach (HtmlElement element in behind)
        {
            if (
                !IsImage(element)
                || !_requested.TryGetValue(element, out Request? request)
                || request.Entry is not { Kind: WebReferenceKind.Web or WebReferenceKind.Data or WebReferenceKind.Object } entry
                || !elements.Contains(entry.Element)
            )
                continue;
            LoadGate gate = guard.GateOf(element.LocalName == "object" ? PolicyDirective.Object : PolicyDirective.Image, element);
            if (gate.Equals(entry.Gate))
                continue;
            entry.Gate = gate;
            if (guard.TellRefusal(gate, entry.File, since: since) is not { } refusal)
                continue;
            if (entry.Status == Status.Reading)
            {
                entry.LateRefusal = refusal;
                continue;
            }
            RefuseLate(entry, refusal);
            AskFor(element, request.Key, entry);
            _changed(true);
        }
    }

    private void RefuseLate(Entry entry, string refusal)
    {
        entry.LateRefusal = refusal;
        Drop(entry);
        HoldSvg(entry, 0);
        (entry.Size, entry.IsSvg, entry.SvgDocument, entry.SvgInfo) = (null, false, null, null);
        entry.Fail(ReportClassification.Unloaded("image", entry.Source, entry.File, refusal));
    }

    // The images with loading=lazy that were not near the viewport yet, and those that were: none waits twice.
    private readonly HashSet<HtmlElement> _lazy = new(ReferenceEqualityComparer.Instance);
    private readonly ConditionalWeakTable<HtmlElement, StrongBox<float>> _woken = [];

    // As Chrome does on a fast connection.
    private const float LazyMargin = 1250;

    // A page without scripts reads its images at once, as in Chrome: when they are asked for would tell where the user is.
    private bool Waits(HtmlElement element)
    {
        if (
            _options is { Network: not null, RunsScripts: true }
            && element.LocalName == "img"
            && "lazy".Equals(element.GetAttributeValue("loading"), StringComparison.OrdinalIgnoreCase)
            && !_woken.TryGetValue(element, out _)
            && !(_requested.TryGetValue(element, out Request? known) && known.Key == KeyOf(element))
        )
        {
            // One that is nowhere in the page is asked for when it comes there.
            if (IsConnected(element))
                _lazy.Add(element);
            return true;
        }
        _lazy.Remove(element);
        return false;
    }

    // Asks for the images that wait and are near the viewport now.
    internal void WakeLazy(DocumentLayout layout, float windowWidth, float windowHeight)
    {
        if (_lazy.Count == 0 || _closed)
            return;
        foreach (HtmlElement element in _lazy.ToList())
        {
            if (!IsConnected(element))
                _lazy.Remove(element);
            else if (
                layout.BorderBox(element) is { } box
                && box.X <= windowWidth + LazyMargin
                && box.Right >= -LazyMargin
                && box.Y <= windowHeight + LazyMargin
                && box.Bottom >= -LazyMargin
            )
            {
                _woken.AddOrUpdate(element, new StrongBox<float>(layout.BoxOf(element)?.ContentWidth ?? box.Width));
                _lazy.Remove(element);
                Ask(element, again: false);
            }
        }
    }

    // Tells of the images the document came with: at once of those whose headers were read before its scripts ran, and of the
    // others when they are.
    internal void SettleNamed()
    {
        foreach (HtmlElement element in _named)
            if (!_requested.TryGetValue(element, out Request? request))
                continue;
            else if (request.Entry.Status == Status.Reading)
                request.Entry.Waiting.Add(element);
            else
                Settle(element, request);
        _named.Clear();
    }

    private void Settle(HtmlElement element, Request request)
    {
        if (request.IsSettled)
            return;
        request.IsSettled = true;
        Settled?.Invoke(element, request.Entry.Status != Status.Broken, () => IsLatest(element, request));
    }

    // Whether an image names the source it was asked for with, and was not given it again since.
    private bool IsLatest(HtmlElement element, Request request) =>
        _requested.TryGetValue(element, out Request? latest) && ReferenceEquals(latest, request) && KeyOf(element) == request.Key;

    // HTML §4.8.4.3: an empty source fails without a read, and without a line in the report.
    private readonly Entry _empty;

    private Entry EntryOf(HtmlElement element) => EntryOf(element, ChoiceOf(element));

    private Entry EntryOf(HtmlElement element, ImageChoice choice) =>
        choice.Source is { Length: > 0 } source
            ? Lookup(source, element, choice.From, isBackground: false, choice.Cors, choice.IsObject)
            : _empty;

    private ImageKey KeyOf(HtmlElement element) => KeyOf(ChoiceOf(element));

    private static ImageKey KeyOf(ImageChoice choice) => new(choice.Source ?? "", choice.From, choice.Cors, choice.IsObject);

    // The entry of an image's source; one given back is still known to the images that asked for it.
    private Entry? Known(HtmlElement element) =>
        ChoiceOf(element) is not { Source.Length: > 0 } choice ? null
        : _bySource.TryGetValue(KeyOf(choice), out Entry? entry) ? entry
        : _requested.TryGetValue(element, out Request? request) && request.Key == KeyOf(choice) ? request.Entry
        : null;

    // Whether an image has no source, or its header was read or failed.
    internal bool IsComplete(HtmlElement element) =>
        SourceOf(element) is not { Length: > 0 } || Known(element) is { } entry && entry.Status != Status.Reading;

    // Whether an image's file was read and is none.
    internal bool IsBroken(HtmlElement element) => Known(element) is { Status: Status.Broken };

    // The natural size layout gives an img or input type=image element, upright, in CSS pixels.
    internal ImageSize? SizeOf(HtmlElement element) =>
        Known(element)?.Size is not { } size ? null
        : ChoiceOf(element).Density is > 0 and not 1 and var density ? new(size.Width / density, size.Height / density)
        : size;

    // Which of its files each image shows, chosen when it is first asked for and again when a script changes it.
    private readonly ConditionalWeakTable<HtmlElement, StrongBox<ImageChoice>> _choices = [];

    // A page without a network shows an image's src: a page saved to disk has that beside it, and its srcset on the web.
    private ImageChoice ChoiceOf(HtmlElement element)
    {
        if (_options.Network is null)
            return new ImageChoice(element.GetAttributeValue(ReplacedLayout.SourceAttribute(element)));
        if (!_choices.TryGetValue(element, out StrongBox<ImageChoice>? choice))
            _choices.Add(element, choice = new StrongBox<ImageChoice>(Choose(element, _page.BaseSource)));
        return choice.Value;
    }

    private ImageChoice Choose(HtmlElement element, string? from) =>
        ImageCandidates.Choose(
            element,
            _styles.Media,
            _woken.TryGetValue(element, out StrongBox<float>? laidOut) ? laidOut.Value : null
        ) with
        {
            From = from,
            Cors = !element.HasAttribute("crossorigin") ? null : WebPage.CredentialsOf(element),
            IsObject = element.LocalName == "object",
        };

    // An image that is not given its source anew keeps what that started from when it was, as in Chrome.
    private void ChooseAgain(HtmlElement element, bool isGiven)
    {
        if (_options.Network is null)
            return;
        ImageChoice choice = Choose(element, _page.BaseSource);
        if (!isGiven && _choices.TryGetValue(element, out StrongBox<ImageChoice>? known) && known.Value.Source == choice.Source)
            choice = choice with { From = known.Value.From };
        _choices.AddOrUpdate(element, new StrongBox<ImageChoice>(choice));
    }

    // The images that a new size of the window gives another file, while its header is read: the one before stays until then.
    private readonly Dictionary<HtmlElement, (ImageChoice Choice, Entry Entry)> _next = new(ReferenceEqualityComparer.Instance);

    /// <summary>The window has another size or resolution: the images with several files choose again.</summary>
    internal void MediaChanged()
    {
        if (_options.Network is null || _closed)
            return;
        foreach (HtmlElement element in ConnectedImages())
        {
            if (!_choices.TryGetValue(element, out StrongBox<ImageChoice>? known))
                continue;
            ImageChoice choice = Choose(element, known.Value.From);
            _next.Remove(element);
            if (choice.Source == known.Value.Source || !_requested.TryGetValue(element, out _))
            {
                known.Value = choice;
                continue;
            }
            Entry entry = EntryOf(element, choice);
            if (entry.Status == Status.Reading)
                _next[element] = (choice, entry);
            else
                Switch(element, choice, entry);
        }
    }

    private void Switch(HtmlElement element, ImageChoice choice, Entry entry)
    {
        if (entry.Status == Status.Broken)
            return;
        _choices.AddOrUpdate(element, new StrongBox<ImageChoice>(choice));
        AskFor(element, KeyOf(choice), entry);
        _changed(true);
    }

    // The reference to the file an image shows; empty for a src that is, null for an image that names none.
    internal string? SourceOf(HtmlElement element) => ChoiceOf(element).Source;

    // The address an image's file has though a script moved the document since; null while it is what the source names now.
    internal string? MovedAddressOf(HtmlElement element) =>
        ChoiceOf(element) is { Source: { Length: > 0 } source, From: { } from } && from != _page.BaseSource
            ? _page.Resolve(source, from) is { Kind: WebReferenceKind.Web } file
                ? file.Location
                : null
            : null;

    // The natural size of a background layer's image: its header is read when a paint first meets it, which brings a new layout.
    internal ImageSize? BackgroundSize(CssUrl url, HtmlElement? element) =>
        element is null
        || _closed
        || url.Address.Length == 0
        || Lookup(url.Address, element, url.Sheet, isBackground: true) is not { } entry
            ? null
            : entry.Size;

    // The images a display list draws: they are marked as used, and those without pixels at the drawn size are queued.
    // Scale is device pixels per CSS pixel: the zoom times the display's scale.
    internal void Paint(IEnumerable<DisplayItem> items, double scale = 1)
    {
        if (_closed)
            return;
        _scale = scale;
        long paint = ++_paints;
        long room = _hasLeftOut && _memory.MayReturn ? _memory.RoomToReturn : -1;
        _svgTargets.Forget();
        _svgFiles.Forget();
        var drawn = new List<Entry>();
        // What the open groups do to the page, and what it was before each opened.
        Matrix3x2 transform = Matrix3x2.Identity;
        var outer = new Stack<Matrix3x2>();
        foreach (DisplayItem item in items)
        {
            switch (item)
            {
                case PushClipItem or PushTextClipItem or PushScrollItem or PushOpacityItem:
                    outer.Push(transform);
                    break;
                case PushLayerItem layer:
                    outer.Push(transform);
                    foreach (MaskLayer mask in layer.Mask)
                        if (mask.Image is ImageItem masking)
                            Draw(masking);
                    break;
                case PushTransformItem push:
                    outer.Push(transform);
                    transform = push.Transform * transform;
                    break;
                case PopItem when outer.Count > 0:
                    transform = outer.Pop();
                    break;
                case ImageItem image:
                    Draw(image);
                    break;
            }
        }
        _painted = paint;
        LimitMagnified(drawn);
        foreach (Entry entry in drawn)
        {
            if (!entry.Queued && !entry.Decoding && NeedsDecode(entry) && (!entry.IsLeftOut || CouldFit(entry, room)))
            {
                if (entry.OverMemory)
                    _memory.Returned();
                entry.Queued = true;
                entry.OverBudget = entry.OverMemory = false;
                _waiting.Enqueue(entry);
            }
            if (entry.Frames is { Length: > 1 })
                entry.ShownFrame = FrameAt(entry, _host.Now);
        }
        DropRemoved();
        Pump();

        void Draw(ImageItem image)
        {
            image.Store = this;
            if (EntryFor(image) is not { Status: Status.Ready } entry)
                return;
            if (entry.LastUsed != paint)
            {
                entry.LastUsed = paint;
                entry.Drawn = entry.Wanted = default;
                drawn.Add(entry);
            }
            entry.Drawn = Larger(entry.Drawn, DeviceSize(image, _scale));
            entry.Wanted = Larger(entry.Wanted, DeviceSize(image, _scale * Magnification(transform)));
        }
    }

    private static SizeI Larger(SizeI a, SizeI b) => new(Math.Max(a.Width, b.Width), Math.Max(a.Height, b.Height));

    // How many times larger than the page draws it an image is wanted in a transformed group: a power of two, so that an
    // animated scale asks for new pixels only where it passes the next one. What rounding leaves above 1 in a group that only
    // turns does not count.
    private static double Magnification(Matrix3x2 transform)
    {
        double scale = Math.Max(
            new Vector2(transform.M11, transform.M12).Length(),
            new Vector2(transform.M21, transform.M22).Length()
        );
        return scale > 1 ? Math.Pow(2, Math.Ceiling(Math.Log2(Math.Min(scale, SvgRasterRequest.MaxSide)) - 0.01)) : 1;
    }

    // An image is held larger than the page draws it only while every other one drawn has its room, that of its decode at its
    // natural size too: soft is better than absent.
    private void LimitMagnified(List<Entry> drawn)
    {
        long room = Math.Min(_options.Limits.ImageMemoryBudget, _held + _reserved + _memory.Left);
        // What a decode takes beyond the pixels it leaves: the most of all, whose that is, and the most of the others.
        Entry? largest = null;
        long most = 0;
        long mostOfOthers = 0;
        foreach (Entry entry in drawn)
        {
            long held = BytesAt(entry, entry.Drawn);
            room -= held;
            long extra = Reservation(entry, entry.Drawn) - held;
            if (extra > most)
                (largest, most, mostOfOthers) = (entry, extra, most);
            else
                mostOfOthers = Math.Max(mostOfOthers, extra);
        }
        foreach (Entry entry in drawn)
        {
            if (entry.Wanted == entry.Drawn)
                continue;
            long more = BytesAt(entry, entry.Wanted) - BytesAt(entry, entry.Drawn);
            bool isTooLarge = entry.IsSvg && (long)entry.Wanted.Width * entry.Wanted.Height > SvgRasterRequest.MaxPixels;
            if (isTooLarge || more > room - (ReferenceEquals(entry, largest) ? mostOfOthers : most))
                entry.Wanted = entry.Drawn;
            else
                room -= more;
        }
    }

    // The bytes an image holds when it is wanted at a size.
    private static long BytesAt(Entry entry, SizeI wanted)
    {
        if (Animates(entry))
            return Math.Max(entry.HeldBytes, Reservation(entry, wanted));
        SizeI held = entry.IsSvg ? wanted : Target(entry, wanted);
        return 4L * held.Width * held.Height;
    }

    // An inline svg out of the document is drawn no more; one put back later is drawn anew.
    private void DropRemoved()
    {
        List<HtmlElement>? removed = null;
        foreach ((HtmlElement element, Entry entry) in _inline)
            if (entry.Met != _paints && !IsConnected(element))
                (removed ??= []).Add(element);
        if (removed is null)
            return;
        foreach (HtmlElement element in removed)
        {
            _inline.Remove(element, out Entry? entry);
            Drop(entry!);
            HoldSvg(entry!, 0);
            entry!.IsDropped = true;
        }
        _entries.RemoveAll(entry => entry.IsDropped);
    }

    private bool IsConnected(HtmlElement element) => FlatTree.IsIn(_document, element);

    // Moves animations drawn in the latest list to the frame the clock gives; true when one changed.
    internal bool Advance()
    {
        bool changed = false;
        foreach (Entry entry in _animated)
        {
            if (entry.LastUsed != _paints || entry.Frames is not { } frames)
                continue;
            int frame = FrameAt(entry, _host.Now);
            if (frame != entry.ShownFrame && frame < frames.Length)
            {
                entry.ShownFrame = frame;
                changed = true;
            }
        }
        return changed;
    }

    // The report's rows, each at the element it was first found on.
    internal int IssueCount => _entries.Sum(entry => entry.Rows.Count + (entry.IsLeftOut ? 1 : 0)) + (_unnamed is null ? 0 : 1);

    internal IEnumerable<(HtmlSourcePosition At, PageIssueKind Kind, string Message)> Issues()
    {
        if (_unnamed is { Element: var unnamed })
            yield return (
                unnamed.SourcePosition,
                PageIssueKind.Limit,
                $"An image in an address is not shown: the page needs its {MaxMemory} bytes of memory for the rest."
            );
        foreach (Entry entry in _entries)
        {
            HtmlSourcePosition at = entry.Element.SourcePosition;
            foreach ((PageIssueKind kind, string message) in entry.Rows)
                yield return (at, kind, message);
            if (entry.OverBudget)
                yield return (
                    at,
                    PageIssueKind.Limit,
                    $"Image {entry.Shown} is not shown: the page's images need more than the {_options.Limits.ImageMemoryBudget.ToString("N0", CultureInfo.InvariantCulture)}-byte budget."
                );
            else if (entry.OverMemory)
                yield return (
                    at,
                    PageIssueKind.Limit,
                    $"Image {entry.Shown} is not shown: the page needs its {MaxMemory} bytes of memory for the rest."
                );
        }
    }

    private string MaxMemory => _memory.Max.ToString("N0", CultureInfo.InvariantCulture);

    // Releases every frame; posts that arrive later are dropped.
    internal void Close()
    {
        _closed = true;
        foreach (Entry entry in _entries)
        {
            Drop(entry);
            HoldSvg(entry, 0);
        }
        Reserve(-_reserved);
        NameSources(-_sourceText);
        _waiting.Clear();
        _next.Clear();
    }

    private static bool IsImage(HtmlElement element) =>
        element.LocalName == "img"
        || element.LocalName == "object" && ReplacedLayout.KindOf(element, scripting: true) == ReplacedKind.Image
        || (
            element.LocalName == "input"
            && string.Equals(element.GetAttributeValue("type"), "image", StringComparison.OrdinalIgnoreCase)
        );

    // Where an image's bytes are from; null for an inline svg.
    internal string? LocationOf(ImageItem item) => Find(item) is { Location.Length: > 0 } entry ? entry.Location : null;

    private Entry? Find(ImageItem item) => item.Store is WebImageStore store ? store.Own(item) : Own(item);

    private Entry? Own(ImageItem item)
    {
        if (item.Source.Length == 0)
            return item.Element is { } element ? _inline.GetValueOrDefault(element) : null;
        if (_options.Network is not null && !item.IsBackground && item.Element is { } image)
            return Known(image);
        return _bySource.GetValueOrDefault(new ImageKey(item.Source, item.Sheet))
            ?? (item is { IsBackground: false, Element: { } shown } ? Known(shown) : null);
    }

    // A source names the same file wherever it stands in the document, and another one where it starts from another folder:
    // in a sheet of that, or once a script has moved the document.
    private readonly record struct ImageKey(string Source, string? From, NetworkCredentials? Cors = null, bool IsObject = false)
    {
        internal int Length => Source.Length + (From?.Length ?? 0);
    }

    private Entry? EntryFor(ImageItem item)
    {
        if (item.IsBackground)
            return Find(item);
        if (item.Element is not { } element)
            return null;
        if (item.Source.Length == 0)
            return Inline(element, item.Clip);
        if (_lazy.Contains(element))
            return null;
        return SourceOf(element) is { Length: > 0 } ? EntryOf(element) : null;
    }

    // The entry of a source; a source first met here (a later DOM change) has its header read, then a new layout.
    private Entry Lookup(
        string source,
        HtmlElement element,
        string? from,
        bool isBackground,
        NetworkCredentials? cors = null,
        bool isObject = false
    )
    {
        var key = new ImageKey(source, from, cors, isObject);
        if (_bySource.TryGetValue(key, out Entry? known))
        {
            known.Met = _paints;
            return known;
        }
        if (IsFull(key) && --_untilRelease <= 0)
        {
            _untilRelease = LookupsPerRelease;
            Release();
        }
        if (IsFull(key))
            return _refused ??= Refused(element);
        // The entries bound what short addresses take.
        long bytes = key.Length * (long)sizeof(char);
        if (!_memory.TryMakeRoom(bytes) && bytes > ShortSource)
        {
            if (_unnamed is not { } least || bytes < least.Bytes)
                _unnamed = (element, bytes);
            return _noRoom;
        }
        NameSources(key.Length);
        // An image the store let go of keeps what it was given, also once its object URL is revoked.
        if (
            !isBackground
            && _requested.TryGetValue(element, out Request? request)
            && request.Key == key
            && request.Entry is { Object: not null, IsDropped: true } kept
        )
        {
            kept.IsDropped = false;
            kept.Met = _paints;
            HoldSvg(kept, SvgBytesOf(kept));
            _entries.Add(kept);
            return _bySource[key] = kept;
        }
        string? address = WebReference.ObjectOf(source);
        ResourceLoadResult? given = address is null ? null : Objects?.Invoke(address);
        WebReference resolved =
            given is not null ? new WebReference(WebReferenceKind.Object, address!, null)
            : address is not null
                ? new WebReference(WebReferenceKind.Refused, "", "The object URL was never made by this page, or it was revoked.")
            : _page.Resolve(source, from);
        string location = (isObject ? "object " : "") + (cors is null ? "" : $"{cors} ") + resolved.Location;
        if (resolved.IsLoadable && _byLocation.TryGetValue(location, out Entry? shared))
        {
            shared.Met = _paints;
            return _bySource[key] = shared;
        }
        var entry = new Entry(source, element, resolved.Location)
        {
            Met = _paints,
            Object = given,
            Kind = resolved.Kind,
            Named = resolved.Named,
            IsBackground = isBackground,
            Sheet = isBackground ? from : null,
            Cors = cors,
            Gate = isBackground
                ? _page.Guard?.GateOf(PolicyDirective.Image)
                : _page.Guard?.GateOf(isObject ? PolicyDirective.Object : PolicyDirective.Image, element),
        };
        _entries.Add(entry);
        _bySource[key] = entry;
        if (!resolved.IsLoadable)
        {
            entry.Fail(ReportClassification.Unloaded("image", source, resolved, null));
            return entry;
        }
        _byLocation[location] = entry;
        _headersPending++;
        ReadHeader(entry);
        return entry;
    }

    // The inline svgs are in the document, which bounds them.
    private bool IsFull(ImageKey key) => _entries.Count - _inline.Count >= MaxSources || _sourceText + key.Length > MaxSourceText;

    private void NameSources(long characters)
    {
        _sourceText += characters;
        _memory.ChangePictures(characters * sizeof(char));
    }

    // Gives back the sources that no image in the document names, and that were neither met nor drawn since the last
    // paint: a script put others in their place.
    private void Release(bool objects = false)
    {
        HashSet<Entry> named = new(ReferenceEqualityComparer.Instance);
        foreach (HtmlElement element in ConnectedImages())
            if (_bySource.TryGetValue(KeyOf(element), out Entry? entry))
                named.Add(entry);
        foreach (Entry entry in _entries)
        {
            if (
                entry.IsInline
                || objects && entry.Object is null
                || entry == _refused
                || entry.Met == _paints
                || entry.LastUsed == _paints
                || entry.Status == Status.Reading
                || entry.Queued
                || entry.Decoding
                || named.Contains(entry)
            )
                continue;
            Drop(entry);
            HoldSvg(entry, 0);
            entry.IsDropped = true;
        }
        _entries.RemoveAll(entry => entry.IsDropped);
        foreach ((ImageKey key, Entry entry) in _bySource)
            if (entry.IsDropped)
            {
                _bySource.Remove(key);
                if (!_closed)
                    NameSources(-key.Length);
            }
        foreach ((string location, Entry entry) in _byLocation)
            if (entry.IsDropped)
                _byLocation.Remove(location);
    }

    private const int ShortSource = 4096;

    // The entry of every image whose address holds so much, as a data: address does, that the page has no room for it: it is laid out
    // as one without a size and looked up again with each paint. And the shortest of those since there was room.
    private readonly Entry _noRoom;
    private (HtmlElement Element, long Bytes)? _unnamed;

    private Entry? _refused;

    // The entry of every image past the caps.
    private Entry Refused(HtmlElement element)
    {
        var entry = new Entry("", element, "");
        entry.Fail((PageIssueKind.Limit, "The page names more images than it can show: the rest are left out."));
        _entries.Add(entry);
        return entry;
    }

    private void ReadHeader(Entry entry)
    {
        int maxBytes = _options.Limits.MaxResourceBytes;
        CancellationToken token = _token;
        Read(
            entry,
            file =>
            {
                try
                {
                    return ReadHeader(file, maxBytes, token);
                }
                // An exception that leaves background work ends the process. After a cancellation nobody reads the header.
                catch (Exception e)
                {
                    return new Header(null, null, null, 1, Sentence(e.Message), null, null);
                }
            },
            header =>
            {
                if (!Alive())
                    return;
                if (entry.LateRefusal is { } refusal)
                    RefuseLate(entry, refusal);
                else
                    Accept(entry, header);
                foreach (HtmlElement element in entry.Waiting)
                    if (_requested.TryGetValue(element, out Request? request) && ReferenceEquals(request.Entry, entry))
                        Settle(element, request);
                entry.Waiting.Clear();
                foreach ((HtmlElement element, (ImageChoice choice, Entry next)) in _next)
                    if (ReferenceEquals(next, entry))
                    {
                        _next.Remove(element);
                        Switch(element, choice, entry);
                    }
                if (--_headersPending == 0)
                    Finish();
                else
                    _changed(true);
            }
        );
    }

    // An object URL has its bytes already.
    private void Read<T>(Entry entry, Func<PageFile, T> work, Action<T> done, bool isLast = false)
    {
        if (entry.Object is not { } known)
        {
            ReferrerPolicy? policy = entry.IsBackground ? null : ReferrerPolicies.OfElement(entry.Element);
            _files.Read(
                entry.File,
                NetworkDestination.Image,
                work,
                done,
                policy,
                entry.Sheet,
                isLast,
                entry.Cors is { } credentials ? new CorsFetch(credentials, _page.ReferrerTo(entry.Location, policy)) : null,
                entry.Gate,
                tells: !isLast,
                most: 0
            );
            return;
        }
        string? refused =
            entry.Gate is not { } gate ? null
            : isLast ? gate.RefusalOf(entry.File)
            : _page.Guard!.TellRefusal(gate, entry.File);
        PageFile file = refused is { } refusal
            ? new PageFile { Location = entry.Location, Reason = refusal }
            : PageFile.Of(entry.Location, known);
        _host.RunBackground(() =>
        {
            T made = PageFiles.Make(work, file);
            _host.Post(() => done(made));
        });
    }

    private void Finish()
    {
        Action? done = _headersDone;
        _headersDone = null;
        if (done is not null)
            done();
        else
            _changed(true);
    }

    private bool Alive() => !_closed && _alive();

    private static Header ReadHeader(PageFile read, int maxBytes, CancellationToken token)
    {
        if (read.Reason is { } reason)
            return new Header(null, null, null, 1, null, null, reason, read.Failure);
        if (read.Length > maxBytes)
            return new Header(null, null, null, 1, null, null, $"The image is larger than {maxBytes} bytes.");
        if (IsSvg(read))
        {
            read = read.Whole(SvgDocument.MaxBytes);
            if (read.Reason is { } unread)
                return new Header(null, null, null, 1, null, null, unread);
            SvgSanitized sanitized = read.Disk is null
                ? SvgSanitizer.Sanitize(read.Content.Span)
                : new SvgSanitized(null, [], SvgSanitizer.TooLarge(read.Length));
            if (sanitized.Document is null)
                return new Header(null, null, null, 1, null, sanitized, null);
            try
            {
                SvgDocumentInfo info = SvgDocument.Read(sanitized.Document, token);
                return new Header(new ImageSize((float)info.Width, (float)info.Height), null, info, 1, null, sanitized, null);
            }
            catch (FileFormatException e)
            {
                return new Header(null, null, null, 1, null, sanitized with { Error = e.Message }, null);
            }
        }
        try
        {
            ImageInfo info = Codecs.Identify(read.Open(), extensionHint: Extension(read.Location), cancellationToken: token);
            ImageSize size = info.Orientation >= 5 ? new(info.Height, info.Width) : new(info.Width, info.Height);
            return new Header(size, info, null, info.Orientation, null, null, null);
        }
        catch (FileFormatException e)
        {
            return new Header(null, null, null, 1, Undecodable(e), null, read.StatusRefusal);
        }
        catch (DiskFileException e)
        {
            return new Header(null, null, null, 1, null, null, e.Message);
        }
    }

    private void Accept(Entry entry, Header header)
    {
        if (header.ReadFailure is { } reason)
        {
            entry.Fail(ReportClassification.Unloaded("image", entry.Source, entry.File, reason, header.NetworkFailure));
            return;
        }
        if (header.Svg is { } sanitized)
        {
            entry.IsSvg = true;
            AddRemovals(entry, sanitized.Removed, $"SVG image {entry.Shown}");
            if (sanitized.Document is null || header.SvgInfo is not { } svgInfo)
            {
                entry.Fail((PageIssueKind.File, $"Image {entry.Shown} could not be decoded: {Sentence(sanitized.Error)}"));
                return;
            }
            entry.Size = header.Size;
            entry.SvgDocument = sanitized.Document;
            entry.SvgInfo = svgInfo;
            HoldSvg(entry, SvgBytesOf(entry));
            AcceptSvg(entry, svgInfo);
            return;
        }
        if (header.Info is not { } info)
        {
            entry.Fail((PageIssueKind.File, $"Image {entry.Shown} could not be decoded: {header.DecodeFailure}"));
            return;
        }
        entry.Size = header.Size;
        entry.Orientation = info.Orientation;
        // The frames of a TIFF, a JBIG2 or an icon are its pages or sizes, which no delay turns.
        entry.Animated = info.Animation is not null;
        entry.LoopCount = info.Animation?.LoopCount ?? 0;
        long pixels = (long)info.Width * info.Height;
        if (pixels > _options.Limits.MaxImagePixels)
        {
            entry.Refuse(
                (
                    PageIssueKind.Limit,
                    $"Image {entry.Shown} is not shown: it has {pixels.ToString("N0", CultureInfo.InvariantCulture)} pixels, past the limit of {_options.Limits.MaxImagePixels.ToString("N0", CultureInfo.InvariantCulture)}."
                )
            );
            return;
        }
        entry.Status = Status.Ready;
    }

    private void AcceptSvg(Entry entry, SvgDocumentInfo info)
    {
        if (info.ElementNames.Contains("text") && _options.SvgRasterizer?.SupportedElements.Contains("text") != true)
            entry.Rows.Add((PageIssueKind.Html, "SVG text is not shown."));
        if (_options.SvgRasterizer is null)
        {
            entry.Refuse((PageIssueKind.Html, "SVG is not shown: the host draws no SVG."));
            return;
        }
        entry.Status = Status.Ready;
    }

    // An inline svg element's entry, serialized again at every paint: a changed serialization needs new pixels.
    private Entry Inline(HtmlElement element, DisplayRect content)
    {
        if (!_inline.TryGetValue(element, out Entry? entry))
        {
            entry = new Entry("", element, "") { IsSvg = true, IsInline = true };
            _inline[element] = entry;
            _entries.Add(entry);
        }
        entry.Met = _paints;
        if (_options.SvgRasterizer is null)
        {
            if (entry.Status != Status.Refused)
                entry.Refuse((PageIssueKind.Html, "SVG is not shown: the host draws no SVG."));
            return entry;
        }
        var issues = new List<string>();
        string text = InlineSvg.Serialize(
            element,
            _styles,
            _svgText,
            _svgTargets,
            _svgFiles,
            content.Width,
            content.Height,
            issues
        );
        if (text.Length > SvgDocument.MaxBytes)
            text = TooLargeSvg;
        // A file that a use element names may turn out to be of no use, with nothing else changed.
        string told = string.Join('\n', issues);
        if (text == entry.SvgText && told == entry.SvgIssues)
            return entry;
        (entry.SvgText, entry.SvgIssues) = (text, told);
        HoldSvg(entry, SvgBytesOf(entry));
        entry.Rows.Clear();
        foreach (string issue in issues)
            entry.Rows.Add((PageIssueKind.Html, issue));
        if (ReferenceEquals(text, TooLargeSvg))
        {
            entry.Fail((PageIssueKind.Limit, "Inline SVG is not shown: it is too large."));
            return entry;
        }
        SvgSanitized sanitized = SvgSanitizer.Sanitize(System.Text.Encoding.UTF8.GetBytes(text));
        AddRemovals(entry, sanitized.Removed, "Inline SVG");
        SvgDocumentInfo? info = null;
        try
        {
            info = sanitized.Document is { } document ? SvgDocument.Read(document) : null;
        }
        catch (FileFormatException) { }
        if (sanitized.Document is null || info is null)
        {
            entry.Fail((PageIssueKind.Html, "Inline SVG is not shown: it is not well-formed."));
            return entry;
        }
        entry.SvgDocument = sanitized.Document;
        HoldSvg(entry, SvgBytesOf(entry));
        entry.SvgInfo = info;
        entry.RasterSize = default;
        AcceptSvg(entry, info);
        return entry;
    }

    private static void AddRemovals(Entry entry, IReadOnlyList<SvgRemoval> removals, string what)
    {
        foreach (SvgRemoval removal in removals)
            entry.Rows.Add((removal.Network ? PageIssueKind.Network : PageIssueKind.File, $"{what}: {removal.What} removed."));
    }

    // Device pixels an item covers at the scale of the latest paint, the groups around it left out.
    internal (int Width, int Height) DrawnSize(ImageItem item)
    {
        SizeI size = DeviceSize(item, _scale);
        return (size.Width, size.Height);
    }

    private static SizeI DeviceSize(ImageItem item, double scale) =>
        new(
            (int)Math.Clamp(Math.Ceiling(item.Destination.Width * scale - 1 / 128.0), 1, SvgRasterRequest.MaxSide),
            (int)Math.Clamp(Math.Ceiling(item.Destination.Height * scale - 1 / 128.0), 1, SvgRasterRequest.MaxSide)
        );

    private static bool NeedsDecode(Entry entry)
    {
        if (entry.IsSvg)
            return entry.Frames is null || entry.RasterSize != entry.Wanted;
        if (entry.Frames is null)
            return true;
        if (entry.Animated)
            return false;
        SizeI target = Target(entry, entry.Wanted);
        SizeI held = entry.DecodedSize;
        // Drawn at less than half its size a picture loses rows and columns: it is decoded for the smaller size then.
        bool isTooSmall = target.Width > held.Width || target.Height > held.Height;
        return isTooSmall || (held.Width > 2 * target.Width && held.Height > 2 * target.Height);
    }

    // The size a still image is held at: its drawn size when that is at most half its natural size, else natural.
    private static SizeI Target(Entry entry, SizeI wanted)
    {
        var natural = new SizeI((int)entry.Size!.Value.Width, (int)entry.Size.Value.Height);
        if (entry.Animated || wanted.Width * 2 > natural.Width || wanted.Height * 2 > natural.Height)
            return natural;
        return wanted;
    }

    // An animation reserves two frames at least: the frames it holds and the one being decoded.
    private static long Reservation(Entry entry, SizeI wanted)
    {
        SizeI size = entry.IsSvg ? wanted : new SizeI((int)entry.Size!.Value.Width, (int)entry.Size.Value.Height);
        long frame = 4L * size.Width * size.Height;
        return Animates(entry) ? 2 * frame : frame;
    }

    private static bool Animates(Entry entry) => entry.Animated && !entry.IsSvg;

    private void Pump()
    {
        while (DecodesInFlight < 2 && _waiting.TryDequeue(out Entry? entry))
        {
            entry.Queued = false;
            // One that had to go since it was queued waits for its turn as the others that did.
            if (entry.Status != Status.Ready || entry.LastUsed != _paints || entry.IsLeftOut)
                continue;
            long need = Reservation(entry, entry.Wanted);
            bool fits = Fits(need);
            // The pixels it holds go on being drawn if they do for the page's own size, or else it is made at that size.
            bool isDrawable = HoldsDrawnSize(entry);
            if (!fits && !isDrawable && entry.Wanted != entry.Drawn)
            {
                entry.Wanted = entry.Drawn;
                need = Reservation(entry, entry.Wanted);
                fits = Fits(need);
            }
            if (!fits && entry.Frames is null)
                fits = FitsReduced(need);
            if (!fits)
            {
                entry.OverBudget = !isDrawable && !_isMemoryShort;
                entry.OverMemory = !isDrawable && _isMemoryShort;
                _hasLeftOut |= entry.OverMemory;
                continue;
            }
            // An animation's frames take up to MaxAnimationBytes more, as far as the budget has room: the decode keeps
            // the first frame alone past what it was granted, so the frames held never exceed the reservation.
            long frames = need / 2;
            long grant = Animates(entry)
                ? need
                    + Math.Max(
                        0,
                        Math.Min(
                            _options.Limits.MaxAnimationBytes - frames,
                            Math.Min(_options.Limits.ImageMemoryBudget - _held - _reserved, _memory.Left) - need
                        )
                    )
                : need;
            Reserve(grant);
            entry.Decoding = true;
            DecodesInFlight++;
            Start(entry, grant, Animates(entry) ? grant - frames : 0);
        }
    }

    private static bool HoldsDrawnSize(Entry entry)
    {
        SizeI held = entry.IsSvg ? entry.RasterSize : entry.DecodedSize;
        SizeI least = entry.IsSvg ? entry.Drawn : Target(entry, entry.Drawn);
        return entry.Frames is not null && held.Width >= least.Width && held.Height >= least.Height;
    }

    // Whether an image refused for the budget might fit now: room was freed, or an image the latest list did not draw, or one
    // held larger than wanted, can give way.
    private bool CouldFit(Entry entry, long room) =>
        entry.OverMemory && Reservation(entry, entry.Drawn) <= room
        || entry.OverBudget
            && (_held + _reserved + Reservation(entry, entry.Drawn) <= _options.Limits.ImageMemoryBudget || _entries.Any(IsSpare))
        || entry.Frames is null && (!entry.OverMemory || _memory.MayReturn) && _entries.Any(HoldsMore);

    // Whether the latest list did not draw an image that has pixels.
    private bool IsSpare(Entry entry) => entry.Frames is not null && entry.LastUsed < _painted && !entry.Decoding;

    /// <summary>Gets the bytes of the pixels that the latest frame did not draw.</summary>
    internal long SpareBytes => _entries.Where(IsSpare).Sum(static entry => entry.HeldBytes);

    // Some image may be left out for the memory of the page.
    private bool _hasLeftOut;

    /// <summary>Gets whether there is room now for an image of the latest frame that was left out for the memory of the page.</summary>
    internal bool CouldReturn
    {
        get
        {
            if (!_hasLeftOut && _unnamed is null)
                return false;
            long least = long.MaxValue;
            _hasLeftOut = false;
            foreach (Entry entry in _entries)
                if (entry.OverMemory)
                {
                    _hasLeftOut = true;
                    if (entry is { Queued: false, Decoding: false, Status: Status.Ready } && entry.LastUsed == _paints)
                        least = Math.Min(least, Reservation(entry, entry.Drawn));
                }
            return Math.Min(least, _unnamed?.Bytes ?? long.MaxValue) <= _memory.RoomToReturn;
        }
    }

    /// <summary>Has the images that there is room for looked up and painted again.</summary>
    internal void Return()
    {
        // A background asks for its image when it is laid out.
        bool isNamed = _unnamed?.Bytes <= _memory.RoomToReturn;
        if (isNamed)
        {
            _unnamed = null;
            _changed(true);
        }
        _changed(false);
    }

    /// <summary>Lets go of pixels until the page has room, those that are drawn only when told.</summary>
    /// <returns>Whether any were drawn.</returns>
    internal bool LetGo(long bytes, bool drawn)
    {
        foreach (Entry spare in _entries.Where(IsSpare).OrderBy(static entry => entry.LastUsed).ToList())
            if (_memory.Left < bytes)
                Drop(spare);
        if (!drawn)
            return false;
        bool isOther = false;
        for (int i = _entries.Count - 1; i >= 0 && _memory.Left < bytes; i--)
            if (_entries[i] is { Frames: not null, Decoding: false } shown)
            {
                Drop(shown);
                shown.OverMemory = _hasLeftOut = isOther = true;
            }
        return isOther;
    }

    private void HoldSvg(Entry entry, long bytes)
    {
        _memory.ChangePictures(bytes - entry.SvgBytes);
        entry.SvgBytes = bytes;
    }

    private static long SvgBytesOf(Entry entry) =>
        (entry.SvgDocument?.Length ?? 0) + sizeof(char) * (long)(entry.SvgText?.Length ?? 0);

    private void Reserve(long bytes)
    {
        _reserved += bytes;
        _memory.ChangePictures(bytes);
    }

    private void Hold(long bytes)
    {
        _held += bytes;
        _memory.ChangePictures(bytes);
    }

    // The last reservation did not fit for what the page holds beside its images.
    private bool _isMemoryShort;

    // Whether a reservation fits, after evicting images the latest list did not draw, least recently drawn first.
    private bool Fits(long need)
    {
        long budget = _options.Limits.ImageMemoryBudget;
        _isMemoryShort = !_memory.CouldMakeRoom(need);
        if (_isMemoryShort)
            return false;
        if (_held + _reserved + need > budget)
            foreach (Entry old in _entries.Where(IsSpare).OrderBy(static entry => entry.LastUsed).ToList())
            {
                Drop(old);
                if (_held + _reserved + need <= budget)
                    break;
            }
        return _held + _reserved + need <= budget && _memory.TryMakeRoom(need);
    }

    // Whether a drawn image holds more pixels than it is wanted at now.
    private bool HoldsMore(Entry entry)
    {
        if (entry.Frames is null || entry.Decoding || entry.LastUsed != _paints || Animates(entry))
            return false;
        SizeI held = entry.IsSvg ? entry.RasterSize : entry.DecodedSize;
        SizeI wanted = entry.IsSvg ? entry.Wanted : Target(entry, entry.Wanted);
        return held.Width > wanted.Width || held.Height > wanted.Height;
    }

    // Whether a reservation for an image without pixels fits once drawn images give back what they hold beyond the size they
    // are wanted at: they are made again at that size.
    private bool FitsReduced(long need)
    {
        long budget = _options.Limits.ImageMemoryBudget;
        List<Entry> larger = [.. _entries.Where(HoldsMore)];
        long spare = larger.Sum(static entry => entry.HeldBytes);
        if (_held + _reserved + need - spare > budget || !_memory.CouldMakeRoom(need - spare))
            return false;
        foreach (Entry entry in larger)
        {
            Drop(entry);
            if (!entry.Queued)
            {
                entry.Queued = true;
                entry.OverBudget = entry.OverMemory = false;
                _waiting.Enqueue(entry);
            }
            if (_held + _reserved + need <= budget && _memory.CouldMakeRoom(need))
                break;
        }
        return _memory.TryMakeRoom(need);
    }

    private void Drop(Entry entry)
    {
        if (entry.Frames is not { } frames)
            return;
        foreach (Held frame in frames)
            frame.Buffer.Dispose();
        Hold(-entry.HeldBytes);
        entry.HeldBytes = 0;
        entry.Frames = null;
        entry.ShownFrame = 0;
        _animated.Remove(entry);
    }

    private void Start(Entry entry, long reserved, long maxFrameBytes)
    {
        Job job = entry.IsSvg
            ? new Job(entry.Location, entry.Orientation, false, entry.Wanted, entry.SvgDocument, entry.SvgInfo, 0)
            : new Job(entry.Location, entry.Orientation, entry.Animated, Target(entry, entry.Wanted), null, null, maxFrameBytes);
        ISvgRasterizer? rasterizer = _options.SvgRasterizer;
        WebLimits limits = _options.Limits;
        CancellationToken token = _token;
        if (!entry.IsSvg)
        {
            Read(
                entry,
                file => Decode(job, file, null, limits, token),
                result => Finished(entry, job, result, reserved),
                isLast: true
            );
            return;
        }
        _host.RunBackground(() =>
        {
            Decoded result = Decode(job, null, rasterizer, limits, token);
            _host.Post(() => Finished(entry, job, result, reserved));
        });
    }

    private void Finished(Entry entry, Job job, Decoded result, long reserved)
    {
        if (!Alive())
        {
            result.Dispose();
            return;
        }
        // What is no picture took the room meanwhile, and not files that are kept.
        bool isLate = !_memory.TryMakeRoom(0);
        Reserve(-reserved);
        DecodesInFlight--;
        entry.Decoding = false;
        if (entry.IsDropped || entry.LateRefusal is not null)
        {
            result.Dispose();
            Pump();
            return;
        }
        // An inline SVG may have changed since the job began: its drawing is shown until the new one replaces it.
        bool stale = job.SvgDocument is not null && !ReferenceEquals(job.SvgDocument, entry.SvgDocument);
        if (result.Failure is { } failure)
        {
            if (!stale)
                entry.Fail(failure);
            result.Dispose();
        }
        else if (isLate && result.Frames is not null)
        {
            entry.OverMemory = entry.Frames is null;
            _hasLeftOut |= entry.OverMemory;
            _memory.Gone();
            result.Dispose();
        }
        else if (result.Frames is { } frames)
        {
            Drop(entry);
            entry.Frames = [.. frames.Select(frame => new Held(frame.Buffer, Frame(frame.Buffer), frame.Delay))];
            entry.HeldBytes = frames.Sum(frame => (long)frame.Buffer.GetStride(0) * frame.Buffer.Height);
            Hold(entry.HeldBytes);
            entry.DecodedSize = new SizeI(frames[0].Buffer.Width, frames[0].Buffer.Height);
            entry.RasterSize = stale ? default : job.Target;
            if (result.FirstFrameOnly && !entry.TellsFirstFrame)
            {
                entry.TellsFirstFrame = true;
                entry.Rows.Add(
                    (
                        PageIssueKind.Limit,
                        job.MaxFrameBytes < _options.Limits.MaxAnimationBytes
                            ? $"Animation {entry.Shown} shows its first frame: its frames need more than the page's image budget has room for."
                            : $"Animation {entry.Shown} shows its first frame: its frames need more than {_options.Limits.MaxAnimationBytes.ToString("N0", CultureInfo.InvariantCulture)} bytes."
                    )
                );
            }
            if (frames.Length > 1)
            {
                entry.Started = _host.Now;
                entry.ShownFrame = 0;
                _animated.Add(entry);
            }
        }
        _changed(false);
        Pump();
    }

    private static WebImageFrame Frame(PixelBuffer buffer) =>
        new(buffer.Width, buffer.Height, buffer.GetStride(0), buffer.GetPlane(0), Interlocked.Increment(ref _versions));

    private static Decoded Decode(Job job, PageFile? file, ISvgRasterizer? rasterizer, WebLimits limits, CancellationToken token)
    {
        try
        {
            if (job.SvgDocument is { } svg)
            {
                PixelBuffer raster = rasterizer!.Rasterize(
                    svg,
                    job.SvgInfo!,
                    new SvgRasterRequest(
                        new RectD(0, 0, job.SvgInfo!.Width, job.SvgInfo.Height),
                        job.Target.Width,
                        job.Target.Height
                    ),
                    token
                );
                return new Decoded([(raster, TimeSpan.Zero)], null, false);
            }
            if (file!.Reason is { } reason)
                return Unread(reason);
            IByteSource source = file.Open();
            var decodeLimits = new DecodeLimits { MaxPixels = limits.MaxImagePixels };
            if (job.Animated)
                return DecodeAnimation(job, source, decodeLimits, job.MaxFrameBytes, token);
            SizeI stored = job.Orientation >= 5 ? new SizeI(job.Target.Height, job.Target.Width) : job.Target;
            var request = new DecodeRequest { TargetSize = stored, Limits = decodeLimits };
            PixelBuffer decoded = Codecs.DecodeToProfile(
                source,
                ColorProfile.SRgb,
                request,
                ToFrame,
                Extension(job.Location),
                token
            );
            PixelBuffer upright = Upright(decoded);
            if (upright.Width == job.Target.Width && upright.Height == job.Target.Height)
                return new Decoded([(upright, TimeSpan.Zero)], null, false);
            using (upright)
                return new Decoded(
                    [(Resampler.Resize(upright, job.Target, cancellationToken: token), TimeSpan.Zero)],
                    null,
                    false
                );
        }
        catch (OperationCanceledException)
        {
            return new Decoded(null, null, false);
        }
        catch (DiskFileException e)
        {
            return Unread(e.Message);
        }
        catch (FileFormatException e)
        {
            return new Decoded(null, (PageIssueKind.File, $"{Name(job)} could not be decoded: {Undecodable(e)}"), false);
        }
        // Whatever else a codec or the host's rasterizer throws: background work that throws ends the process.
        catch (Exception e)
        {
            return new Decoded(null, (PageIssueKind.File, $"{Name(job)} could not be decoded: {Sentence(e.Message)}"), false);
        }

        Decoded Unread(string reason) =>
            new(
                null,
                (
                    file!.Failure == NetworkFailure.None ? PageIssueKind.File : PageIssueKind.Network,
                    $"Image {Shown(job.Location)} could not be read again: {reason}"
                ),
                false
            );
    }

    private static Decoded DecodeAnimation(
        Job job,
        IByteSource source,
        DecodeLimits limits,
        long maxBytes,
        CancellationToken token
    )
    {
        var sink = new FrameCollector(maxBytes, token);
        try
        {
            Codecs.DecodeFrames(source, new DecodeRequest { Limits = limits }, sink, Extension(job.Location), token);
            sink.Collect();
            sink.Trim();
            return new Decoded([.. sink.Frames.Select(frame => (Upright(frame.Buffer), frame.Delay))], null, sink.Truncated);
        }
        catch
        {
            sink.Dispose();
            throw;
        }
    }

    // A buffer turned upright by its EXIF orientation; the buffer given is disposed when a new one is made.
    private static PixelBuffer Upright(PixelBuffer buffer)
    {
        int orientation = buffer.Orientation;
        if (orientation <= 1 || orientation > 8)
            return buffer;
        using (buffer)
        {
            bool transpose = orientation >= 5;
            PixelBuffer upright = PixelBuffer.Allocate(
                transpose ? buffer.Height : buffer.Width,
                transpose ? buffer.Width : buffer.Height,
                buffer.Format
            );
            var sink = new OrientingSink(upright, orientation);
            var size = new SizeI(buffer.Width, buffer.Height);
            sink.Begin(new ImageHeader(size, buffer.Format, orientation, null, new RectI(0, 0, size.Width, size.Height)));
            sink.WriteRows(0, 0, buffer.Height, buffer.GetPlane(0).Span, buffer.GetStride(0));
            return upright;
        }
    }

    // As in a browser a server's picture is an SVG only when the server says so; a local one by its name.
    private static bool IsSvg(PageFile file) =>
        file.MediaType is { } type ? type == "image/svg+xml" : !file.IsWeb && SvgDocument.IsSvgPath(file.Location);

    private static string? Extension(string location) =>
        location.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? null
        : WebReference.IsWebAddress(location) ? Path.GetExtension(location.Split('?', 2)[0])
        : Path.GetExtension(location);

    private static string Undecodable(FileFormatException e) =>
        e is UnsupportedFormatException or CodecUnavailableException ? "no codec recognises its content." : Sentence(e.Message);

    private static string Sentence(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return "its content is not valid.";
        string text = char.ToLowerInvariant(message[0]) + message[1..];
        return text.EndsWith('.') ? text : text + ".";
    }

    private static string Name(Job job) => job.Location.Length == 0 ? "Inline SVG" : $"Image {Shown(job.Location)}";

    private static string Shown(string location) => WebReference.Shown(Path.GetFileName(location));

    private static int FrameAt(Entry entry, TimeSpan now)
    {
        Held[] frames = entry.Frames!;
        TimeSpan cycle = TimeSpan.Zero;
        foreach (Held frame in frames)
            cycle += Delay(frame.Delay);
        TimeSpan elapsed = now - entry.Started;
        if (cycle <= TimeSpan.Zero || elapsed < TimeSpan.Zero)
            return 0;
        int loops = entry.LoopCount;
        // Not cycle * loops, which overflows for the counts and delays an APNG may hold.
        if (loops > 0 && elapsed.Ticks / cycle.Ticks >= loops)
            return frames.Length - 1;
        TimeSpan into = TimeSpan.FromTicks(elapsed.Ticks % cycle.Ticks);
        for (int i = 0; i < frames.Length; i++)
        {
            into -= Delay(frames[i].Delay);
            if (into < TimeSpan.Zero)
                return i;
        }
        return frames.Length - 1;
    }

    private TimeSpan? NextChange(Entry entry)
    {
        if (entry.Frames is not { Length: > 1 } frames)
            return null;
        TimeSpan cycle = TimeSpan.Zero;
        foreach (Held frame in frames)
            cycle += Delay(frame.Delay);
        TimeSpan elapsed = _host.Now - entry.Started;
        if (cycle <= TimeSpan.Zero || (entry.LoopCount > 0 && elapsed.Ticks / cycle.Ticks >= entry.LoopCount))
            return null;
        long whole = elapsed.Ticks / cycle.Ticks;
        TimeSpan end = entry.Started + TimeSpan.FromTicks(whole * cycle.Ticks);
        foreach (Held frame in frames)
        {
            end += Delay(frame.Delay);
            if (end > _host.Now)
                return end;
        }
        return end;
    }

    private static TimeSpan Delay(TimeSpan delay) => delay < ShortestDelay ? ClampedDelay : delay;

    private enum Status : byte
    {
        Reading,
        Ready,
        Broken,
        Refused,
    }

    private sealed record Header(
        ImageSize? Size,
        ImageInfo? Info,
        SvgDocumentInfo? SvgInfo,
        int Orientation,
        string? DecodeFailure,
        SvgSanitized? Svg,
        string? ReadFailure,
        NetworkFailure NetworkFailure = NetworkFailure.None
    );

    private sealed record Job(
        string Location,
        int Orientation,
        bool Animated,
        SizeI Target,
        byte[]? SvgDocument,
        SvgDocumentInfo? SvgInfo,
        long MaxFrameBytes
    );

    private sealed record Held(PixelBuffer Buffer, WebImageFrame Frame, TimeSpan Delay);

    private sealed record Decoded(
        (PixelBuffer Buffer, TimeSpan Delay)[]? Frames,
        (PageIssueKind, string)? Failure,
        bool FirstFrameOnly
    )
    {
        internal void Dispose()
        {
            if (Frames is not null)
                foreach ((PixelBuffer buffer, _) in Frames)
                    buffer.Dispose();
        }
    }

    // Each frame of an animation converted to sRGB BGRA, until the frames reach the animation cap.
    private sealed class FrameCollector(long maxBytes, CancellationToken token) : IFrameSink, IDisposable
    {
        private BufferSink? _current;
        private TimeSpan _delay;
        private long _bytes;

        internal List<(PixelBuffer Buffer, TimeSpan Delay)> Frames { get; } = [];

        internal bool Truncated { get; private set; }

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Collect();
            if (Trim())
                return null;
            _current = new BufferSink();
            _delay = delay;
            return new ColorConvertingSink(_current, ColorProfile.SRgb, ToFrame, token);
        }

        // Called after the decode too: the last frame begun is complete once DecodeFrames returns.
        internal void Collect()
        {
            if (_current is null)
                return;
            PixelBuffer buffer = _current.TakeBuffer();
            _current.Dispose();
            _current = null;
            _bytes += (long)buffer.GetStride(0) * buffer.Height;
            Frames.Add((buffer, _delay));
        }

        // Past the cap, only the first frame stays.
        internal bool Trim()
        {
            if (Frames.Count < 2 || _bytes <= maxBytes)
                return false;
            Truncated = true;
            foreach ((PixelBuffer buffer, _) in Frames.Skip(1))
                buffer.Dispose();
            Frames.RemoveRange(1, Frames.Count - 1);
            return true;
        }

        public void Dispose()
        {
            _current?.Dispose();
            foreach ((PixelBuffer buffer, _) in Frames)
                buffer.Dispose();
            Frames.Clear();
        }
    }

    private sealed class Entry(string source, HtmlElement element, string location)
    {
        internal string Source { get; } = source;

        internal HtmlElement Element { get; } = element;

        internal string Location { get; } = location;

        internal WebReferenceKind Kind { get; init; }

        // The address that the page named, where another is asked for.
        internal string? Named { get; init; }

        internal WebReference File => new(Kind, Location, null) { Named = Named };

        internal string Shown => WebReference.Shown(Kind == WebReferenceKind.Web ? Location : Source);

        // The images a script asked for that wait for this source.
        internal HashSet<HtmlElement> Waiting { get; } = new(ReferenceEqualityComparer.Instance);

        internal bool IsBackground { get; init; }

        // The style sheet that names a background, by where that was read from; null for the document.
        internal string? Sheet { get; init; }

        // Whose cookies go along when its server has to let the page read it.
        internal NetworkCredentials? Cors { get; init; }

        // What the page's policies hold it to, its pixels as the size that was read before.
        internal LoadGate? Gate { get; set; }

        // Why a policy that came while its header was read lets it not through; null while none has.
        internal string? LateRefusal { get; set; }

        // What an object URL gave, which the page may revoke before the image is decoded, or decoded again.
        internal ResourceLoadResult? Object { get; init; }

        internal Status Status { get; set; }

        internal List<(PageIssueKind Kind, string Message)> Rows { get; } = [];

        internal ImageSize? Size { get; set; }

        internal int Orientation { get; set; } = 1;

        internal bool Animated { get; set; }

        internal int LoopCount { get; set; }

        internal bool IsSvg { get; set; }

        internal bool IsInline { get; init; }

        // The paint in or after which it was last looked up, and whether the store let go of it.
        internal long Met { get; set; }

        internal bool IsDropped { get; set; }

        // The report says that only its first frame is shown.
        internal bool TellsFirstFrame { get; set; }

        internal string? SvgText { get; set; }

        internal string? SvgIssues { get; set; }

        internal byte[]? SvgDocument { get; set; }

        internal SvgDocumentInfo? SvgInfo { get; set; }

        // What its markup is counted at.
        internal long SvgBytes { get; set; }

        internal Held[]? Frames { get; set; }

        internal long HeldBytes { get; set; }

        internal SizeI DecodedSize { get; set; }

        internal SizeI RasterSize { get; set; }

        // The device pixels the latest list covers with it, and those it is to be held at: more in a group that magnifies it.
        internal SizeI Drawn { get; set; }

        internal SizeI Wanted { get; set; }

        internal int ShownFrame { get; set; }

        internal TimeSpan Started { get; set; }

        internal long LastUsed { get; set; }

        internal bool Queued { get; set; }

        internal bool Decoding { get; set; }

        internal bool OverBudget { get; set; }

        // The page holds too much beside its images.
        internal bool OverMemory { get; set; }

        internal bool IsLeftOut => OverBudget || OverMemory;

        internal void Fail((PageIssueKind Kind, string Message) row)
        {
            Status = Status.Broken;
            Rows.Add(row);
        }

        internal void Refuse((PageIssueKind Kind, string Message) row)
        {
            Status = Status.Refused;
            Rows.Add(row);
        }
    }
}
