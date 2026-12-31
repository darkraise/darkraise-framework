using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// CSS Font Loading. No font file is read here: the document's own faces are never on their way, and one that a script makes
// fails to load as one that its server does not give.
internal sealed partial class DomBindings
{
    // What a FontFace holds after its family, each with its first value.
    private static readonly (string Name, string First)[] FontDescriptors =
    [
        ("style", "normal"),
        ("weight", "normal"),
        ("stretch", "normal"),
        ("unicodeRange", "U+0-10FFFF"),
        ("variant", "normal"),
        ("featureSettings", "normal"),
        ("display", "auto"),
        ("ascentOverride", "normal"),
        ("descentOverride", "normal"),
        ("lineGapOverride", "normal"),
        ("sizeAdjust", "100%"),
    ];

    private void AddFonts(JsObject documents)
    {
        AddFontFace();
        var p = new JsObject(EventTargetPrototype);
        Interface("FontFaceSet", p, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        var fonts = new DomFontSet(p);
        var ready = new JsPromise(Realm.PromisePrototype);
        Realm.ResolvePromise(ready, fonts.AsValue());
        Getter(p, "ready", (_, _, _) => ready.AsValue());
        Getter(p, "status", static (_, _, _) => "loaded");
        Getter(p, "size", static (_, self, _) => FontsThis(self).Count);
        Method(
            p,
            "check",
            1,
            static (_, _, arguments) =>
            {
                RequireArguments(arguments, 1, "check", "FontFaceSet");
                return true;
            }
        );
        Method(
            p,
            "load",
            1,
            static (realm, _, arguments) =>
            {
                var promise = new JsPromise(realm.PromisePrototype);
                if (arguments.Length > 0)
                    realm.ResolvePromise(promise, new JsArray(realm.ArrayPrototype, []).AsValue());
                else
                    realm.RejectPromise(
                        promise,
                        realm.Materialize(
                            JsException.Type(
                                "Failed to execute 'load' on 'FontFaceSet': 1 argument required, but only 0 present."
                            )
                        )
                    );
                return promise.AsValue();
            }
        );
        Method(
            p,
            "add",
            1,
            static (_, self, arguments) =>
            {
                FontsThis(self).Set(FaceOf(arguments, "add").AsValue(), JsValue.Undefined);
                return self;
            }
        );
        Method(p, "delete", 1, static (_, self, arguments) => FontsThis(self).Delete(FaceOf(arguments, "delete").AsValue()));
        Method(p, "has", 1, static (_, self, arguments) => FontsThis(self).Has(FaceOf(arguments, "has").AsValue()));
        Method(
            p,
            "clear",
            0,
            static (_, self, _) =>
            {
                FontsThis(self).Clear();
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "forEach",
            1,
            static (_, self, arguments) =>
            {
                RequireArguments(arguments, 1, "forEach", "FontFaceSet");
                if (arguments[0].ObjectOrNull is not JsFunction told)
                    throw JsException.Type(
                        "Failed to execute 'forEach' on 'FontFaceSet': The callback provided as parameter 1 is not a function."
                    );
                var cursor = new TableCursor(FontsThis(self));
                while (cursor.MoveNext(out JsValue face, out JsValue _))
                {
                    Heap.Step();
                    told.Call(Argument(arguments, 1), [face, face, self]);
                }
                return JsValue.Undefined;
            }
        );
        foreach (string name in new[] { "keys", "values", "entries" })
            Method(p, name, 0, (realm, self, _) => FacesOf(realm, FontsThis(self), name == "entries"));
        p.Add(Realm.SymbolIterator, p.Get("values"), PropertyFlags.Hidden);
        foreach (string type in new[] { "loading", "loadingdone", "loadingerror" })
            AddHandler(p, type);
        Getter(documents, "fonts", (_, self, _) => IsInert(self) ? JsValue.Null : fonts.AsValue());
    }

    private void AddFontFace()
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface(
            "FontFace",
            p,
            null,
            (realm, arguments, newTarget) =>
            {
                RequireArguments(arguments, 2, "FontFace");
                var values = new string[FontDescriptors.Length + 1];
                values[0] = FamilyName(Text(realm, arguments[0]));
                Text(realm, arguments[1]);
                JsObject? given = Options(
                    Argument(arguments, 2),
                    "Failed to construct 'FontFace': The provided value is not of type 'FontFaceDescriptors'."
                );
                for (int i = 0; i < FontDescriptors.Length; i++)
                    values[i + 1] = given?.Get(FontDescriptors[i].Name) is { IsUndefined: false } value
                        ? Text(realm, value)
                        : FontDescriptors[i].First;
                Heap.Allocate(Heap.ObjectBytes + (long)values.Length * Heap.ValueBytes);
                return new DomFontFace(Realm.PrototypeFor(newTarget, p), values, new JsPromise(realm.PromisePrototype)).AsValue();
            },
            length: 2
        );
        for (int i = 0; i <= FontDescriptors.Length; i++)
        {
            int at = i;
            Getter(
                p,
                at == 0 ? "family" : FontDescriptors[at - 1].Name,
                (_, self, _) => FaceThis(self).Values[at],
                (realm, self, arguments) =>
                {
                    string value = Text(realm, Argument(arguments, 0));
                    FaceThis(self).Values[at] = at == 0 ? FamilyName(value) : value;
                    return JsValue.Undefined;
                }
            );
        }
        Getter(p, "status", static (_, self, _) => FaceThis(self).Status);
        Getter(p, "loaded", static (_, self, _) => FaceThis(self).Loaded.AsValue());
        Method(
            p,
            "load",
            0,
            static (realm, self, _) =>
            {
                DomFontFace face = FaceThis(self);
                DomBindings dom = Of(realm);
                if (face.Status == "unloaded" && dom.HasRoomForTask)
                {
                    face.Status = "loading";
                    dom.QueueTask(() => dom.RunTask(() => dom.Fail(face)), face);
                }
                return face.Loaded.AsValue();
            }
        );
    }

    private void Fail(DomFontFace face)
    {
        face.Status = "error";
        Realm.RejectPromise(face.Loaded, Realm.Materialize(Realm.DomException("NetworkError", "A network error occurred.")));
    }

    // A family as CSS writes it: a name that is no identifier is a string.
    private static string FamilyName(string name)
    {
        name = name.Trim();
        return
            name.Length == 0
            || name[0] is '"' or '\''
            || !name.AsSpan().ContainsAnyExcept(IdentifierCharacters) && !char.IsAsciiDigit(name[0])
            ? name
            : $"\"{name}\"";
    }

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

    private static OrderedTable FontsThis(JsValue self) =>
        self.ObjectOrNull is DomFontSet fonts ? fonts.Faces : throw JsException.Type("Illegal invocation");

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

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Faces);
    }
}

internal sealed class DomFontFace(JsObject prototype, string[] values, JsPromise loaded) : JsObject(prototype)
{
    public string[] Values { get; } = values;

    public JsPromise Loaded { get; } = loaded;

    public string Status { get; set; } = "unloaded";

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Heap.ObjectBytes + (long)Values.Length * Heap.ValueBytes);
        foreach (string value in Values)
            tracer.VisitReference(value);
        tracer.Visit(Loaded);
    }
}
