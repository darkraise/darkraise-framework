using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Layout.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Web.Fonts;

namespace Darkraise.Web.Bindings;

// CSS Font Loading: the faces of the document's rules and those that scripts make, over the page's own store of them.
internal sealed partial class DomBindings
{
    // What a FontFace holds after its family: its name in scripts and in rules, and its first value.
    private static readonly (string Name, string Descriptor, string First)[] FontDescriptors =
    [
        ("style", "font-style", "normal"),
        ("weight", "font-weight", "normal"),
        ("stretch", "font-stretch", "normal"),
        ("unicodeRange", "unicode-range", "U+0-10FFFF"),
        ("variant", "font-variant", "normal"),
        ("featureSettings", "font-feature-settings", "normal"),
        ("variationSettings", "font-variation-settings", "normal"),
        ("display", "font-display", "auto"),
        ("ascentOverride", "ascent-override", "normal"),
        ("descentOverride", "descent-override", "normal"),
        ("lineGapOverride", "line-gap-override", "normal"),
        ("sizeAdjust", "size-adjust", "100%"),
    ];

    private static readonly CssProperty FontFamily = CssProperties.Find("font-family")!;
    private static readonly CssProperty FontWeight = CssProperties.Find("font-weight")!;
    private static readonly CssProperty FontStretch = CssProperties.Find("font-stretch")!;
    private static readonly CssProperty FontStyle = CssProperties.Find("font-style")!;

    private readonly List<FontWait> _fontWaits = [];
    private readonly List<PageFontFace> _loadedFaces = [];
    private readonly List<PageFontFace> _failedFaces = [];
    private DomFontSet? _fonts;
    private JsObject? _facePrototype;
    private JsPromise? _fontsReady;
    private bool _hasToldLoading;

    // What a call of load() waits for.
    private sealed class FontWait(JsPromise promise, JsObject faces)
    {
        public JsPromise Promise { get; } = promise;

        public JsObject Faces { get; } = faces;

        public HashSet<PageFontFace> Left { get; } = [];
    }

    private void AddFonts(JsObject documents)
    {
        AddFontFace();
        var p = new JsObject(EventTargetPrototype);
        Interface("FontFaceSet", p, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        var fonts = new DomFontSet(p);
        Getter(p, "ready", (_, self, _) => FontsReady(FontsThis(self)).AsValue());
        Getter(p, "status", (_, _, _) => _hasToldLoading || Page.Fonts.IsLoading ? "loading" : "loaded");
        Getter(p, "size", (_, self, _) => FacesThis(self).Count);
        Method(
            p,
            "check",
            1,
            (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "check", "FontFaceSet");
                string font = Text(realm, arguments[0]);
                return (
                    FacesFor(font, arguments.Length > 1 ? Text(realm, arguments[1]) : " ")
                    ?? throw Realm.DomException(
                        "SyntaxError",
                        $"Failed to execute 'check' on 'FontFaceSet': Could not resolve '{font}' as a font."
                    )
                ).TrueForAll(face => face.Status == FontFaceStatus.Loaded);
            }
        );
        Method(p, "load", 1, (realm, _, arguments) => LoadFonts(realm, arguments).AsValue());
        Method(
            p,
            "add",
            1,
            (_, self, arguments) =>
            {
                Page.Fonts.Add(FaceOf(arguments, "add").Face);
                return self;
            }
        );
        Method(p, "delete", 1, (_, _, arguments) => Page.Fonts.Remove(FaceOf(arguments, "delete").Face));
        Method(p, "has", 1, (_, self, arguments) => FacesThis(self).Has(FaceOf(arguments, "has").AsValue()));
        Method(
            p,
            "clear",
            0,
            (_, self, _) =>
            {
                FontsThis(self);
                foreach (PageFontFace face in Page.Fonts.Faces.Where(face => face.Rule is null).ToArray())
                    Page.Fonts.Remove(face);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "forEach",
            1,
            (_, self, arguments) =>
            {
                RequireArguments(arguments, 1, "forEach", "FontFaceSet");
                if (arguments[0].ObjectOrNull is not JsFunction told)
                    throw JsException.Type(
                        "Failed to execute 'forEach' on 'FontFaceSet': The callback provided as parameter 1 is not a function."
                    );
                var cursor = new TableCursor(FacesThis(self));
                while (cursor.MoveNext(out JsValue face, out JsValue _))
                {
                    Heap.Step();
                    told.Call(Argument(arguments, 1), [face, face, self]);
                }
                return JsValue.Undefined;
            }
        );
        foreach (string name in new[] { "keys", "values", "entries" })
            Method(p, name, 0, (realm, self, _) => FacesOf(realm, FacesThis(self), name == "entries"));
        p.Add(Realm.SymbolIterator, p.Get("values"), PropertyFlags.Hidden);
        foreach (string type in new[] { "loading", "loadingdone", "loadingerror" })
            AddHandler(p, type);
        Getter(
            documents,
            "fonts",
            (_, self, _) =>
            {
                if (IsInert(self))
                    return JsValue.Null;
                _fonts ??= fonts;
                return fonts.AsValue();
            }
        );
        Page.Fonts.StatusMoved = FaceMoved;
    }

    private void AddFontFace()
    {
        var p = new JsObject(Realm.ObjectPrototype);
        _facePrototype = p;
        Interface(
            "FontFace",
            p,
            null,
            (realm, arguments, newTarget) =>
            {
                RequireArguments(arguments, 2, "FontFace");
                string family = Text(realm, arguments[0]);
                ReadOnlyMemory<byte>? given = null;
                string source = "";
                if (Realm.TryGetBytes(arguments[1], out ReadOnlySpan<byte> bytes))
                {
                    Heap.Allocate(bytes.Length);
                    given = bytes.ToArray();
                }
                else
                    source = Text(realm, arguments[1]);
                PageFontFace face = PageFontFace.OfScript(family, given);
                var made = new DomFontFace(Realm.PrototypeFor(newTarget, p), face, new JsPromise(realm.PromisePrototype));
                face.Shown = made;
                string? error = null;
                if (given is null)
                {
                    if (CssDescriptors.Parse("src", source) is { } sources)
                        face.Set("src", sources);
                    else
                        error = $"The source provided ('{source}') could not be parsed as a value list.";
                }
                JsObject? options = Options(
                    Argument(arguments, 2),
                    "Failed to construct 'FontFace': The provided value is not of type 'FontFaceDescriptors'."
                );
                foreach ((string name, string descriptor, _) in FontDescriptors)
                    if (
                        options?.Get(name) is { IsUndefined: false } value
                        && Text(realm, value) is var text
                        && !TrySet(face, descriptor, text)
                    )
                        error ??= NotSet(text);
                if (error is not null)
                    Fail(made, "SyntaxError", error);
                else if (given is not null)
                    Page.Fonts.Load(face);
                return made.AsValue();
            },
            length: 2
        );
        Getter(
            p,
            "family",
            static (_, self, _) => FamilyName(FaceThis(self).Face),
            (realm, self, arguments) =>
            {
                PageFontFace face = FaceThis(self).Face;
                string family = Text(realm, Argument(arguments, 0));
                Page.Fonts.Changed(face, () => face.Family = family);
                return JsValue.Undefined;
            }
        );
        foreach ((string name, string descriptor, string first) in FontDescriptors)
            Getter(
                p,
                name,
                (_, self, _) => FaceThis(self).Face.Get(descriptor)?.ToString() ?? first,
                (realm, self, arguments) =>
                {
                    PageFontFace face = FaceThis(self).Face;
                    string text = Text(realm, Argument(arguments, 0));
                    bool isSet = false;
                    Page.Fonts.Changed(face, () => isSet = TrySet(face, descriptor, text));
                    return isSet
                        ? JsValue.Undefined
                        : throw Realm.DomException(
                            "SyntaxError",
                            $"Failed to set the '{name}' property on 'FontFace': {NotSet(text)}"
                        );
                }
            );
        Getter(p, "status", static (_, self, _) => StatusOf(FaceThis(self).Face));
        Getter(p, "loaded", static (_, self, _) => FaceThis(self).Loaded.AsValue());
        Method(
            p,
            "load",
            0,
            (_, self, _) =>
            {
                DomFontFace made = FaceThis(self);
                Page.Fonts.Load(made.Face);
                return made.Loaded.AsValue();
            }
        );
    }

    private static string NotSet(string text) => $"Failed to set '{text}' as a property value.";

    private static bool TrySet(PageFontFace face, string descriptor, string text)
    {
        // It has no effect here, as in Chrome.
        if (descriptor == "font-variant")
            return true;
        if (CssDescriptors.Parse(descriptor, text) is not { } value)
            return false;
        face.Set(descriptor, value);
        return true;
    }

    private static string StatusOf(PageFontFace face) =>
        face.Status switch
        {
            FontFaceStatus.Unloaded => "unloaded",
            FontFaceStatus.Loading => "loading",
            FontFaceStatus.Loaded => "loaded",
            _ => "error",
        };

    private DomFontFace Shown(PageFontFace face)
    {
        if (face.Shown is DomFontFace known)
            return known;
        var made = new DomFontFace(_facePrototype!, face, new JsPromise(Realm.PromisePrototype));
        face.Shown = made;
        if (face.Status == FontFaceStatus.Loaded)
            Realm.ResolvePromise(made.Loaded, made.AsValue());
        else if (face.Status == FontFaceStatus.Error)
            Reject(made, "NetworkError", NoFont);
        return made;
    }

    private const string NoFont = "A network error occurred.";

    private void Fail(DomFontFace made, string name, string message)
    {
        made.Face.Status = FontFaceStatus.Error;
        Reject(made, name, message);
    }

    // Nobody has to hear of it: the face's status says it too.
    private void Reject(DomFontFace made, string name, string message)
    {
        made.Loaded.IsHandled = true;
        Realm.RejectPromise(made.Loaded, Realm.Materialize(Realm.DomException(name, message)));
    }

    // The store tells on the page's thread, in a script's call or between tasks: the page hears of it in a task of its own.
    private void FaceMoved(PageFontFace face)
    {
        if (Engine.StoppedBy is not null || !Page.IsShown)
            return;
        if (face.Status == FontFaceStatus.Loading)
        {
            if (_fontsReady is { State: not PromiseState.Pending })
                _fontsReady = null;
            if (!_hasToldLoading && _fonts is { } fonts)
            {
                _hasToldLoading = true;
                QueueFontTask(() => FireFonts(fonts, "loading", []));
            }
            return;
        }
        if (face.Shown is DomFontFace made)
            QueueFontTask(() => Settle(made));
        if (_fonts is null)
            return;
        (face.Status == FontFaceStatus.Loaded ? _loadedFaces : _failedFaces).Add(face);
        if (!Page.Fonts.IsLoading)
            QueueFontTask(FontsLoaded);
    }

    private void QueueFontTask(Action task) => _requestTasks.Enqueue((() => RunTask(task), HeldList.Of([]), Page.NextArrival()));

    private void Settle(DomFontFace made)
    {
        PageFontFace face = made.Face;
        if (face.Status == FontFaceStatus.Loaded)
            Realm.ResolvePromise(made.Loaded, made.AsValue());
        else if (face.Given is not null)
            Reject(made, "SyntaxError", "Invalid font data in ArrayBuffer.");
        else
            Reject(made, "NetworkError", NoFont);
        foreach (FontWait wait in _fontWaits.ToArray())
        {
            if (!wait.Left.Remove(face) || face.Status == FontFaceStatus.Loaded && wait.Left.Count > 0)
                continue;
            _fontWaits.Remove(wait);
            if (face.Status == FontFaceStatus.Loaded)
                Realm.ResolvePromise(wait.Promise, wait.Faces.AsValue());
            else
                Realm.RejectPromise(wait.Promise, made.Loaded.Result);
        }
    }

    private void FontsLoaded()
    {
        if (Page.Fonts.IsLoading)
            return;
        _hasToldLoading = false;
        PageFontFace[] loaded = [.. _loadedFaces],
            failed = [.. _failedFaces];
        _loadedFaces.Clear();
        _failedFaces.Clear();
        if (_fonts is { } fonts && loaded.Length + failed.Length > 0)
        {
            FireFonts(fonts, "loadingdone", loaded);
            if (failed.Length > 0)
                FireFonts(fonts, "loadingerror", failed);
        }
        SettleReady();
    }

    private void FireFonts(DomFontSet fonts, string type, PageFontFace[] faces) =>
        FireAt(fonts, EventInterface.FontFaceSetLoad, type, ("fontfaces", ArrayOf(faces).AsValue()));

    private JsArray ArrayOf(IReadOnlyCollection<PageFontFace> faces)
    {
        Heap.Allocate((long)faces.Count * Heap.ValueBytes);
        return new JsArray(Realm.ArrayPrototype, [.. faces.Select(face => Shown(face).AsValue())]);
    }

    // Kept until the page has loaded, and its layout asks for no more fonts.
    private JsPromise FontsReady(DomFontSet fonts)
    {
        if (_fontsReady is null)
        {
            _fontsReady = new JsPromise(Realm.PromisePrototype);
            if (_hasLoaded)
                QueueFontTask(SettleReady);
        }
        return _fontsReady;
    }

    private void SettleReady()
    {
        if (_fontsReady is not { State: PromiseState.Pending } ready || _fonts is not { } fonts || !_hasLoaded)
            return;
        if (Page.Fonts.IsLoading)
            return;
        Page.Layout();
        if (!Page.Fonts.IsLoading)
            Realm.ResolvePromise(ready, fonts.AsValue());
    }

    private JsPromise LoadFonts(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        var promise = new JsPromise(realm.PromisePrototype);
        if (arguments.Length == 0)
        {
            Reject(JsException.Type("Failed to execute 'load' on 'FontFaceSet': 1 argument required, but only 0 present."));
            return promise;
        }
        string font = Text(realm, arguments[0]);
        if (FacesFor(font, arguments.Length > 1 ? Text(realm, arguments[1]) : " ") is not { } faces)
        {
            Reject(Realm.DomException("SyntaxError", $"Could not resolve '{font}' as a font."));
            return promise;
        }
        var wait = new FontWait(promise, ArrayOf(faces));
        foreach (PageFontFace face in faces)
        {
            Page.Fonts.Load(face);
            if (face.Status == FontFaceStatus.Loading)
                wait.Left.Add(face);
            else if (face.Status == FontFaceStatus.Error)
            {
                realm.RejectPromise(promise, Shown(face).Loaded.Result);
                return promise;
            }
        }
        if (wait.Left.Count == 0)
            realm.ResolvePromise(promise, wait.Faces.AsValue());
        else
            _fontWaits.Add(wait);
        return promise;

        void Reject(JsException reason) => realm.RejectPromise(promise, realm.Materialize(reason));
    }

    // The faces that text in a font shorthand needs; null when it is none.
    private List<PageFontFace>? FacesFor(string font, string text)
    {
        CssParsedDeclaration parsed = CssDeclarationParser.Parse(
            "font",
            CssParser.ParseComponentValues(font, CssLimits.Default, default)
        );
        if (parsed.Status != CssDeclarationStatus.Valid)
            return null;
        Dictionary<CssProperty, CssValue> values = parsed.Values.ToDictionary(pair => pair.Property, pair => pair.Value);
        if (values[FontFamily] is not CssValueList families)
            return null;
        float weight = values.GetValueOrDefault(FontWeight) switch
        {
            CssKeyword { Name: "bold" or "bolder" } => 700,
            CssKeyword { Name: "lighter" } => 100,
            CssNumeric number when number.IsLiteral(out double set, out _) => (float)set,
            _ => 400,
        };
        float slope = values.GetValueOrDefault(FontStyle) switch
        {
            CssKeyword { Name: "italic" or "oblique" } => PageFontFace.ItalicAngle,
            CssValueList { Items: [_, CssNumeric angle, ..] } => FontTraits.DegreesOf(angle),
            _ => 0,
        };
        float stretch = values.GetValueOrDefault(FontStretch) is { } width
            ? FontTraits.StretchOf(width)
            : FontTraits.NormalStretch;
        Page.Styles.Update();
        return Page.Fonts.FacesFor(
            [.. families.Items.Select(CssFontFace.NameOf).OfType<string>()],
            new FaceRequest(weight, stretch, slope),
            text
        );
    }

    private void TraceFonts(HeapTracer tracer)
    {
        tracer.Visit(_fonts);
        tracer.Visit(_fontsReady);
        tracer.AddOfHost(Page.Fonts.Count());
        foreach (PageFontFace face in Page.Fonts.Faces)
            tracer.Visit(face.Shown as HeapItem);
        foreach (FontWait wait in _fontWaits)
        {
            tracer.Visit(wait.Promise);
            tracer.Visit(wait.Faces);
        }
    }

    // A rule's family is told as it is, and a script's as a string where it is no identifier.
    private static string FamilyName(PageFontFace face) =>
        face.Rule is not null
        || face.Family.Length > 0
            && !face.Family.AsSpan().ContainsAnyExcept(IdentifierCharacters)
            && !char.IsAsciiDigit(face.Family[0])
            ? face.Family
            : $"\"{face.Family}\"";

    private static readonly System.Buffers.SearchValues<char> IdentifierCharacters = System.Buffers.SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"
    );

    private static JsValue FacesOf(Realm realm, OrderedTable faces, bool inPairs)
    {
        Heap.Step(faces.Count);
        Heap.Allocate((long)faces.Count * (inPairs ? Heap.ObjectBytes : Heap.ValueBytes));
        var found = new List<JsValue>(faces.Count);
        var cursor = new TableCursor(faces);
        while (cursor.MoveNext(out JsValue face, out JsValue _))
            found.Add(inPairs ? new JsArray(realm.ArrayPrototype, [face, face]).AsValue() : face);
        return ((JsFunction)realm.ArrayValues.ObjectOrNull!).Call(new JsArray(realm.ArrayPrototype, [.. found]).AsValue(), []);
    }

    private static DomFontSet FontsThis(JsValue self) =>
        self.ObjectOrNull as DomFontSet ?? throw JsException.Type("Illegal invocation");

    // The faces there are now, with those that stayed in their places.
    private OrderedTable FacesThis(JsValue self)
    {
        DomFontSet fonts = FontsThis(self);
        Page.Styles.Update();
        PageFontFace[] faces = [.. Page.Fonts.Faces];
        if (fonts.Known.AsSpan().SequenceEqual(faces))
            return fonts.Faces;
        Heap.Step(faces.Length);
        foreach (PageFontFace gone in fonts.Known.Except(faces))
            fonts.Faces.Delete(Shown(gone).AsValue());
        foreach (PageFontFace face in faces)
            fonts.Faces.Set(Shown(face).AsValue(), JsValue.Undefined);
        fonts.Known = faces;
        return fonts.Faces;
    }

    private static DomFontFace FaceThis(JsValue self) =>
        self.ObjectOrNull as DomFontFace ?? throw JsException.Type("Illegal invocation");

    private static DomFontFace FaceOf(ReadOnlySpan<JsValue> arguments, string method)
    {
        RequireArguments(arguments, 1, method, "FontFaceSet");
        return arguments[0].ObjectOrNull as DomFontFace
            ?? throw JsException.Type($"Failed to execute '{method}' on 'FontFaceSet': parameter 1 is not of type 'FontFace'.");
    }
}

internal sealed class DomFontSet(JsObject prototype) : ListenerTarget(prototype)
{
    public OrderedTable Faces { get; } = new(withValues: false);

    public PageFontFace[] Known { get; set; } = [];

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Faces);
    }
}

internal sealed class DomFontFace(JsObject prototype, PageFontFace face, JsPromise loaded) : JsObject(prototype)
{
    public PageFontFace Face { get; } = face;

    public JsPromise Loaded { get; } = loaded;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Heap.ObjectBytes + 2L * Face.Family.Length + (Face.Given?.Length ?? 0));
        tracer.Visit(Loaded);
    }
}
