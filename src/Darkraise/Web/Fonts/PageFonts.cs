using System.Diagnostics;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Layout.Text;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Fonts;

/// <summary>
/// The fonts of a document: the faces that its rules and its scripts make, the files of those that its text needs, and when
/// text goes over to them. Used on the page's thread; files are read off it, one at a time.
/// </summary>
internal sealed class PageFonts
{
    // A page that names more of them names no fonts.
    internal const int MaxFaces = 4096;
    private const int MaxFiles = 1024;
    private const int MaxIssues = 256;

    // What reading a file may take, and all of a page's.
    private static readonly TimeSpan FileTime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PageTime = TimeSpan.FromSeconds(20);

    // What making the outline of one glyph may take; what one takes that is no slow glyph.
    private static readonly TimeSpan GlyphTime = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan UsualGlyphTime = TimeSpan.FromMilliseconds(5);

    // 64 MiB.
    private const long KeptPoints = 1 << 22;

    private readonly WebPageOptions _options;
    private readonly IWebHost _host;
    private readonly PageIdentity _page;
    private readonly PageFiles _files;
    private readonly PageMemory _memory;
    private readonly bool _isFrame;
    private readonly ISelectorMeter _meter;
    private readonly Func<IReadOnlyList<CssFontFace>> _rules;
    private readonly Action _moved;

    private readonly List<PageFontFace> _scripted = [];
    private readonly Dictionary<string, Source> _sources = new(StringComparer.Ordinal);
    private readonly Queue<Source> _unread = new();
    private readonly List<WeakReference<PageFontFile>> _read = [];
    private readonly List<PageFontFace> _asked = [];
    private readonly HashSet<PageFontFace> _loading = [];
    private readonly HashSet<PageFontFace> _movedFaces = [];
    private readonly HashSet<string> _movedFamilies = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(PageIssueKind Kind, string Message, string? Source)> _issues = [];

    private bool _movesAll;
    private List<PageFontFace> _ofRules = [];
    private IReadOnlyList<CssFontFace> _seenRules = [];
    private Dictionary<string, List<PageFontFace>> _next = new(StringComparer.OrdinalIgnoreCase);
    private TimeSpan _spent;
    private TimeSpan _spentOnGlyphs;
    private bool _isReading;
    private bool _isClosed;

    internal PageFonts(
        WebPageOptions options,
        IWebHost host,
        PageIdentity page,
        PageFiles files,
        PageMemory memory,
        bool isFrame,
        ISelectorMeter meter,
        Func<IReadOnlyList<CssFontFace>> rules,
        Action moved
    )
    {
        (_options, _host, _page, _files, _memory, _isFrame) = (options, host, page, files, memory, isFrame);
        (_meter, _rules, _moved) = (meter, rules, moved);
        Measurer = options.LoadsFonts ? new PageFontMeasurer(options.TextMeasurer, this) : options.TextMeasurer;
    }

    /// <summary>A file, which faces wait for while it is asked for and read.</summary>
    private sealed class Source(string shown, WebReference? resolved)
    {
        public string Shown { get; } = shown;

        public WebReference? Resolved { get; } = resolved;

        public List<PageFontFace> Waiting { get; } = [];

        public PageFile? Unread { get; set; }

        // What its bytes count in memory until the font is made of them.
        public long Waits { get; set; }

        public PageFontFile? File { get; set; }

        public bool HasFailed { get; set; }
    }

    /// <summary>The outlines that are kept, of all the page's fonts together.</summary>
    internal OutlineStock Outlines { get; } = new(KeptPoints);

    /// <summary>The page's text, in its own fonts and the host's.</summary>
    internal ITextMeasurer Measurer { get; }

    /// <summary>The faces by family, as the layout that is shown or under way uses them.</summary>
    internal Dictionary<string, List<PageFontFace>> Families { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Hears of a face that began to load or ended it.</summary>
    internal Action<PageFontFace>? StatusMoved { get; set; }

    internal int Version { get; private set; }

    internal bool IsLoading => _loading.Count > 0;

    /// <summary>A layout asked for faces, whose files nobody has asked for yet.</summary>
    internal bool HasAsked => _asked.Count > 0;

    internal IReadOnlyList<(PageIssueKind Kind, string Message, string? Source)> Issues => _issues;

    internal long HeldBytes
    {
        get
        {
            long bytes = 0;
            foreach (WeakReference<PageFontFile> read in _read)
                bytes += read.TryGetTarget(out PageFontFile? file) ? file.Bytes : 0;
            return bytes;
        }
    }

    private long _counted;
    private long _waiting;

    /// <summary>Counts what the fonts hold now, and tells the page.</summary>
    internal long Count()
    {
        long held = HeldBytes;
        if (!_isClosed)
        {
            // Set before: to make room the page may have them counted again.
            long by = held + _waiting - _counted;
            _counted += by;
            _memory.Change(by, _isFrame);
        }
        return held;
    }

    private void Wait(Source source, long bytes)
    {
        _waiting += bytes - source.Waits;
        source.Waits = bytes;
        Count();
    }

    /// <summary>The faces of the rules, then those that scripts added.</summary>
    internal IEnumerable<PageFontFace> Faces
    {
        get
        {
            Sync();
            return _ofRules.Concat(_scripted);
        }
    }

    internal bool HasMoved
    {
        get
        {
            Sync();
            // No layout measures with the fonts of a page that loads none, so none would settle them.
            if (!_options.LoadsFonts)
            {
                _movedFaces.Clear();
                _movedFamilies.Clear();
                return false;
            }
            return _movedFaces.Count > 0 || _movedFamilies.Count > 0;
        }
    }

    internal bool IsMoved(string family, FaceRequest request)
    {
        if (_movesAll || _movedFamilies.Contains(family))
            return true;
        if (_movedFaces.Count == 0 || !_next.TryGetValue(family, out List<PageFontFace>? faces))
            return false;
        _meter.Step(faces.Count);
        return _movedFaces.Overlaps(FontMatching.Match(faces, request));
    }

    internal void Settle()
    {
        Sync();
        foreach (PageFontFace face in _movedFaces)
            face.InUse = face.IsReady;
        _movedFaces.Clear();
        Version++;
        _movedFamilies.Clear();
        _movesAll = false;
        Families = _next;
    }

    internal void Step(int count) => _meter.Step(count);

    internal FontLineMetrics Lines(FontLineMetrics metrics) => _options.PageFontLines?.Invoke(metrics) ?? metrics;

    /// <summary>The size that text of a size is measured at.</summary>
    internal float Measured(float size) => _options.PageFontSize?.Invoke(size) ?? size;

    internal static bool IsBroken(PageFontFace face) => face.Status == FontFaceStatus.Error;

    /// <summary>A file that says it is a font and then cannot set the text.</summary>
    internal void Break(PageFontFace face, string reason)
    {
        if (IsBroken(face))
            return;
        Report(PageIssueKind.File, $"Font {face.Family} is not shown: {reason}", face);
        face.Status = FontFaceStatus.Error;
        Move(face);
    }

    /// <summary>
    /// Makes an outline, or null for a glyph that cannot be drawn. A face whose glyphs take the page's time is shown no longer.
    /// </summary>
    internal GraphicsPath? OutlineOf(PageFontFace face, ShapedFont font, ushort glyph)
    {
        if (font.Damaged.Contains(glyph))
            return null;
        long start = Stopwatch.GetTimestamp();
        TimeSpan left = _options.MostSlowGlyphs - _spentOnGlyphs;
        try
        {
            using var late = new CancellationTokenSource(
                left > GlyphTime ? GlyphTime
                : left > UsualGlyphTime ? left
                : UsualGlyphTime
            );
            return font.Painter.GetOutline(glyph, late.Token);
        }
        catch (Exception e) when (e is FileFormatException or OperationCanceledException)
        {
            font.Damaged.Add(glyph);
            return null;
        }
        finally
        {
            if (Stopwatch.GetElapsedTime(start) is var spent && spent > UsualGlyphTime)
            {
                _spentOnGlyphs += spent;
                if (left <= TimeSpan.Zero)
                    Break(face, "Its glyphs take too long to draw.");
            }
        }
    }

    /// <summary>Makes a look of a face's font, or null when it cannot be made.</summary>
    internal ShapedFont? Open(PageFontFace face, Func<PageFontFile, ShapedFont> make)
    {
        if (IsBroken(face))
            return null;
        try
        {
            return make(face.File!);
        }
        catch (FileFormatException e)
        {
            Break(face, e.Message);
            return null;
        }
    }

    /// <summary>Shown text needs a face: an installed font is there at once, and a file is asked for when the layout is done.</summary>
    internal void Ask(PageFontFace face)
    {
        if (face.Status == FontFaceStatus.Loading && face.AskedAt is null)
        {
            face.AskedAt = _host.Now;
            face.Period = face.PeriodAt(_host.Now);
        }
        if (face.Status != FontFaceStatus.Unloaded)
            return;
        if (face.Sources is [CssFunctionValue { Name: "local" }, ..] && TryInstalled(face, 0))
        {
            (face.Status, face.InUse, face.NextSource) = (FontFaceStatus.Loaded, true, 1);
            return;
        }
        face.AskedAt = _host.Now;
        face.Period = face.PeriodAt(_host.Now);
        Begin(face);
    }

    /// <summary>A script asks for a face.</summary>
    internal void Load(PageFontFace face)
    {
        if (face.Status != FontFaceStatus.Unloaded)
            return;
        // As in Chrome what a script gives is there at once, unless it takes long to read.
        if (
            _options.LoadsFonts
            && face.Given is { Length: <= ReadAtOnce } bytes
            && Count() + bytes.Length < _options.Limits.FontMemoryBudget
            && HasMemoryFor(UnpackedShare * (long)bytes.Length)
        )
        {
            (face.File, string? reason) = PageFontFile.Read(bytes, UnpackedShare * ReadAtOnce, TimeAtOnce);
            face.Status = face.File is null ? FontFaceStatus.Error : FontFaceStatus.Loaded;
            if (face.File is { } file)
                Keep(file);
            else
                Report(PageIssueKind.File, $"Font {face.Family} not loaded: {reason}", face);
            StatusMoved?.Invoke(face);
            return;
        }
        Begin(face);
    }

    private const int ReadAtOnce = 1024 * 1024;
    private static readonly TimeSpan TimeAtOnce = TimeSpan.FromMilliseconds(250);

    private void Keep(PageFontFile file)
    {
        _read.RemoveAll(read => !read.TryGetTarget(out _));
        _read.Add(new WeakReference<PageFontFile>(file));
        Count();
    }

    /// <summary>Asks for the files of the faces that were asked for since.</summary>
    internal void LoadAsked()
    {
        if (_asked.Count == 0)
            return;
        PageFontFace[] asked = [.. _asked];
        _asked.Clear();
        foreach (PageFontFace face in asked)
        {
            StatusMoved?.Invoke(face);
            TryNext(face);
        }
    }

    /// <summary>When text that waits for its font goes over to the next period.</summary>
    internal TimeSpan? NextWake
    {
        get
        {
            TimeSpan now = _host.Now;
            if (HasAsked)
                return now;
            TimeSpan? next = null;
            foreach (PageFontFace face in _loading)
            {
                if (face.AskedAt is null)
                    continue;
                TimeSpan? due = face.PeriodAt(now) != face.Period ? now : face.NextPeriodAfter(now);
                if (due is { } at && !(next <= at))
                    next = at;
            }
            return next;
        }
    }

    /// <summary>Takes the periods that began; true when text looks other than before.</summary>
    internal bool Tick()
    {
        bool isOther = false;
        foreach (PageFontFace face in _loading)
        {
            if (face.AskedAt is null || face.PeriodAt(_host.Now) is var period && period == face.Period)
                continue;
            face.Period = period;
            isOther = true;
            // The text stays as it is, also once the font is there.
            if (period == FontPeriod.Failure)
            {
                face.IsLate = true;
                Move(face);
            }
        }
        if (isOther)
            Version++;
        return isOther;
    }

    internal bool Add(PageFontFace face)
    {
        if (face.Rule is not null || _scripted.Contains(face) || _scripted.Count >= MaxFaces)
            return false;
        _scripted.Add(face);
        Regroup();
        return true;
    }

    internal bool Remove(PageFontFace face)
    {
        if (!_scripted.Remove(face))
            return false;
        Regroup();
        return true;
    }

    /// <summary>A script changes what a face says of itself.</summary>
    internal void Changed(PageFontFace face, Action change)
    {
        bool isShown = _ofRules.Contains(face) || _scripted.Contains(face);
        if (isShown)
            MoveFamily(face.Family);
        change();
        if (!isShown)
            return;
        MoveFamily(face.Family);
        Regroup();
    }

    /// <summary>The faces that text in a style needs, as the font shorthand of a script says it.</summary>
    internal List<PageFontFace> FacesFor(IReadOnlyList<string> families, FaceRequest request, string text)
    {
        Sync();
        var found = new List<PageFontFace>();
        foreach (string family in families)
        {
            if (!_next.TryGetValue(family, out List<PageFontFace>? faces))
                continue;
            foreach (PageFontFace face in FontMatching.Match(faces, request))
            foreach (System.Text.Rune character in text.EnumerateRunes())
            {
                _meter.Step(1 + face.RangeCount);
                if (!face.Covers(character.Value))
                    continue;
                found.Add(face);
                break;
            }
        }
        return found;
    }

    internal bool HasFamily(string family)
    {
        Sync();
        return _next.ContainsKey(family);
    }

    internal void Close()
    {
        _isClosed = true;
        _memory.Change(-_counted, _isFrame);
        _counted = 0;
        _asked.Clear();
        _loading.Clear();
        foreach (Source source in _unread)
            source.Unread?.Disk?.Dispose();
        _unread.Clear();
        _sources.Clear();
    }

    // The faces of rules that are as they were keep their files.
    private void Sync()
    {
        IReadOnlyList<CssFontFace> rules = _options.LoadsFonts ? _rules() : [];
        if (ReferenceEquals(rules, _seenRules))
            return;
        _seenRules = rules;
        var known = new Dictionary<object, List<PageFontFace>>(ReferenceEqualityComparer.Instance);
        foreach (PageFontFace face in _ofRules)
            if (face.Rule!.Key is { } key)
                (known.TryGetValue(key, out List<PageFontFace>? same) ? same : known[key] = []).Add(face);
        var faces = new List<PageFontFace>(Math.Min(rules.Count, MaxFaces));
        foreach (CssFontFace rule in rules)
        {
            if (faces.Count == MaxFaces)
            {
                Report(PageIssueKind.Limit, $"The page has more than {MaxFaces} font faces: the rest are left out.", null);
                break;
            }
            PageFontFace? face = null;
            if (rule.Key is { } key && known.TryGetValue(key, out List<PageFontFace>? same))
            {
                int place = same.FindIndex(old => old.Rule!.IsSame(rule));
                Step(1 + (place < 0 ? same.Count : place));
                if (place >= 0)
                {
                    face = same[place];
                    face.Rule = rule;
                    same.RemoveAt(place);
                }
            }
            if ((face ?? PageFontFace.Of(rule)) is { } made)
                faces.Add(made);
        }
        _ofRules = faces;
        Regroup();
    }

    private void Regroup()
    {
        var next = new Dictionary<string, List<PageFontFace>>(StringComparer.OrdinalIgnoreCase);
        foreach (PageFontFace face in _ofRules.Concat(_scripted))
            (next.TryGetValue(face.Family, out List<PageFontFace>? family) ? family : next[face.Family] = []).Add(face);
        foreach ((string name, List<PageFontFace> faces) in next)
            if (!_next.TryGetValue(name, out List<PageFontFace>? before) || !before.SequenceEqual(faces))
                MoveFamily(name);
        foreach (string name in _next.Keys)
            if (!next.ContainsKey(name))
                MoveFamily(name);
        _next = next;
        foreach (PageFontFace face in _ofRules.Concat(_scripted))
            if (face.IsReady && !face.InUse)
                _movedFaces.Add(face);
        if (_movedFamilies.Count > 0)
            _moved();
    }

    // A script may rename a face without end between two layouts.
    private void MoveFamily(string name)
    {
        if (_movedFamilies.Count < MaxFaces)
            _movedFamilies.Add(name);
        else
            _movesAll = true;
    }

    private void Begin(PageFontFace face)
    {
        face.Status = FontFaceStatus.Loading;
        _loading.Add(face);
        _asked.Add(face);
    }

    private bool TryInstalled(PageFontFace face, int source)
    {
        if (
            face.Sources[source] is not CssFunctionValue { Arguments: [var named] }
            || CssFontFace.NameOf(named) is not { } name
            || _options.TextMeasurer.ResolveInstalled(name, 16) is null
        )
            return false;
        face.Installed = name;
        return true;
    }

    // Goes on to the first source that there may be a file of.
    private void TryNext(PageFontFace face)
    {
        if (_isClosed)
            return;
        if (!_options.LoadsFonts)
        {
            End(face, FontFaceStatus.Error);
            return;
        }
        if (face.Given is { } given)
        {
            if (face.NextSource++ > 0)
            {
                End(face, FontFaceStatus.Error);
                return;
            }
            var source = new Source("given by a script", null)
            {
                Unread = new PageFile { Location = "", Content = given },
            };
            source.Waiting.Add(face);
            _unread.Enqueue(source);
            ReadNext();
            return;
        }
        bool wasTried = face.NextSource > 0;
        while (face.NextSource < face.Sources.Count)
        {
            int at = face.NextSource++;
            if (TryInstalled(face, at))
            {
                End(face, FontFaceStatus.Loaded);
                return;
            }
            if (UrlOf(face.Sources[at]) is not { } url)
            {
                wasTried |= face.Sources[at] is CssFunctionValue;
                continue;
            }
            string? sheet = url.Sheet ?? face.Rule?.Source;
            // A file is asked for without the part behind '#', which in a data: address is none of its bytes either.
            int fragment = url.Address.IndexOf('#');
            WebReference resolved = _page.Resolve(fragment > 0 ? url.Address[..fragment] : url.Address, sheet);
            wasTried = true;
            if (!resolved.IsLoadable)
            {
                Report(ReportClassification.Unloaded("font", url.Address, resolved, null), face);
                continue;
            }
            if (_sources.TryGetValue(resolved.Location, out Source? known))
            {
                if (known.HasFailed)
                    continue;
                if (known.File is { } file)
                {
                    face.File = file;
                    End(face, FontFaceStatus.Loaded);
                }
                else
                    known.Waiting.Add(face);
                return;
            }
            if (_sources.Count >= MaxFiles && !Forget())
            {
                Report(PageIssueKind.Limit, $"The page has more than {MaxFiles} font files: the rest are left out.", face);
                continue;
            }
            Request(face, url.Address, resolved, sheet);
            return;
        }
        if (!wasTried)
            Report(PageIssueKind.Css, $"Font {face.Family} not loaded: it has no source of a kind that is read.", face);
        End(face, FontFaceStatus.Error);
    }

    private void Request(PageFontFace face, string address, WebReference resolved, string? sheet)
    {
        var source = new Source(address, resolved);
        source.Waiting.Add(face);
        _sources[resolved.Location] = source;
        // A font is always asked for with its server's leave (CSS Fonts 4 §4.9.2).
        CorsFetch? cors =
            resolved.Kind == WebReferenceKind.Web
                ? new CorsFetch(NetworkCredentials.SameOrigin, _page.ReferrerTo(resolved.Location, null, sheet))
                : null;
        _files.Read(
            resolved,
            NetworkDestination.Font,
            static file =>
            {
                file.Disk?.Use();
                return file;
            },
            file =>
            {
                if (_isClosed)
                {
                    file.Disk?.Dispose();
                    return;
                }
                source.Unread = file;
                if ((file.Reason ?? file.StatusRefusal) is { } reason)
                {
                    Fail(source, reason, file.Failure);
                    return;
                }
                Wait(source, file.Content.Length);
                _unread.Enqueue(source);
                ReadNext();
            },
            sheet: sheet,
            cors: cors,
            most: 0
        );
    }

    private void ReadNext()
    {
        while (!_isReading && !_isClosed && _unread.TryDequeue(out Source? source))
        {
            long room = RoomFor(source);
            long most = UnpackedShare * source.Unread!.Length;
            if ((room <= 0 || !HasMemoryFor(most)) && LetGo())
                room = RoomFor(source);
            // Of all memory the page may have, when its fonts have room among themselves.
            long left = room > 0 ? _memory.MakeRoomForFont(most, _isFrame) : 0;
            bool isPageFull = room > 0 && left < most;
            if (isPageFull)
                Fail(source, "The page holds all the memory it may.");
            else if (room <= 0 || source.Unread.Length > _options.Limits.MaxFontBytes)
                Fail(source, room <= 0 ? "The page's fonts hold all the memory they may." : "The file is too large for a font.");
            else if (_spent > PageTime)
                Fail(source, "Reading the page's fonts took too long.");
            else
                Read(source, (int)Math.Min(Math.Min(room, left), UnpackedShare * (long)_options.Limits.MaxFontBytes));
        }
    }

    private bool HasMemoryFor(long bytes) => _memory.MakeRoomForFont(bytes, _isFrame) >= bytes;

    private long RoomFor(Source source) => _options.Limits.FontMemoryBudget - Count() - source.Unread!.Length;

    // How many times the size of the largest file one may be unpacked.
    private const int UnpackedShare = 3;

    private void Read(Source source, int mostUnpacked)
    {
        _isReading = true;
        PageFile unread = source.Unread!;
        source.Unread = null;
        // From here on the whole file is in memory. What a script gave counts as the script's.
        if (source.Resolved is not null)
            Wait(source, unread.Length);
        _host.RunBackground(() =>
        {
            long start = Stopwatch.GetTimestamp();
            (PageFontFile? file, string? reason) = PageFiles.Make(
                file =>
                {
                    PageFile whole = file.Whole();
                    return whole.Reason is { } lost ? (null, lost) : PageFontFile.Read(whole.Content, mostUnpacked, FileTime);
                },
                unread
            );
            unread.Disk?.Dispose();
            TimeSpan spent = Stopwatch.GetElapsedTime(start);
            _host.Post(() =>
            {
                _isReading = false;
                _spent += spent;
                if (_isClosed)
                    return;
                Wait(source, 0);
                if (file is null)
                    Fail(source, reason!);
                else
                {
                    source.File = file;
                    Keep(file);
                    foreach (PageFontFace face in source.Waiting)
                    {
                        face.File = file;
                        End(face, FontFaceStatus.Loaded);
                    }
                    source.Waiting.Clear();
                }
                ReadNext();
            });
        });
    }

    private void Fail(Source source, string reason, NetworkFailure failure = NetworkFailure.None)
    {
        source.HasFailed = true;
        source.Unread?.Disk?.Dispose();
        source.Unread = null;
        Wait(source, 0);
        PageFontFace[] waiting = [.. source.Waiting];
        source.Waiting.Clear();
        (PageIssueKind Kind, string Message) issue = source.Resolved is { } resolved
            ? ReportClassification.Unloaded("font", source.Shown, resolved, reason, failure)
            : (PageIssueKind.File, $"Font {source.Shown} not loaded: {reason}");
        Report(issue, waiting.FirstOrDefault());
        foreach (PageFontFace face in waiting)
            TryNext(face);
    }

    private void End(PageFontFace face, FontFaceStatus status)
    {
        if (face.AskedAt is not null && face.PeriodAt(_host.Now) == FontPeriod.Failure)
            face.IsLate = true;
        face.Status = status;
        _loading.Remove(face);
        _asked.Remove(face);
        if (!face.IsLate)
            Move(face);
        StatusMoved?.Invoke(face);
        _moved();
    }

    private void Move(PageFontFace face)
    {
        _movedFaces.Add(face);
        _moved();
    }

    // Lets go of the files that no face uses; false when there is none.
    private bool Forget()
    {
        var used = new HashSet<PageFontFile>(Faces.Select(face => face.File).OfType<PageFontFile>());
        List<string> unused =
        [
            .. _sources
                .Where(pair => pair.Value.Waiting.Count == 0 && !(pair.Value.File is { } file && used.Contains(file)))
                .Select(pair => pair.Key),
        ];
        foreach (string location in unused)
            _sources.Remove(location);
        return unused.Count > 0;
    }

    /// <summary>
    /// Lets go of the files that no face uses, and counts what is left; false when there is none. Scripts may still hold a face with
    /// such a file, which only a collection tells. It counts as time spent on the page's fonts, so a page cannot ask for it without end.
    /// </summary>
    internal bool LetGo()
    {
        if (_isClosed || _spent > PageTime || !Forget())
            return false;
        (Measurer as PageFontMeasurer)?.LetGo();
        long start = Stopwatch.GetTimestamp();
        GC.Collect();
        _spent += Stopwatch.GetElapsedTime(start);
        Count();
        return true;
    }

    private void Report(PageIssueKind kind, string message, PageFontFace? face) => Report((kind, message), face);

    private void Report((PageIssueKind Kind, string Message) issue, PageFontFace? face)
    {
        if (_issues.Count < MaxIssues)
            _issues.Add((issue.Kind, issue.Message, face?.Rule?.Source));
    }

    // The address of a source that says nothing of its file that is not read here (CSS Fonts 4 §4.3.3).
    private static CssUrl? UrlOf(CssValue source)
    {
        if (source is CssUrl alone)
            return alone;
        if (source is not CssValueList { Items: [CssUrl url, ..] items })
            return null;
        foreach (CssValue hint in items)
            if (hint is CssFunctionValue { Name: var name, Arguments: var names })
                foreach (CssValue item in names)
                    if (!IsRead(name, CssFontFace.NameOf(item) ?? ""))
                        return null;
        return url;
    }

    private static bool IsRead(string hint, string name) =>
        hint == "format"
            ? name.ToLowerInvariant()
                is "woff2"
                    or "woff"
                    or "truetype"
                    or "opentype"
                    or "collection"
                    or "woff2-variations"
                    or "woff-variations"
                    or "truetype-variations"
                    or "opentype-variations"
            : name
                is "features-opentype"
                    or "variations"
                    or "color-colrv0"
                    or "color-colrv1"
                    or "color-sbix"
                    or "color-cbdt"
                    or "palettes";
}
