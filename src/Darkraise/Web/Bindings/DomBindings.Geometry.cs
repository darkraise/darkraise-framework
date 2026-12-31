using Darkraise.Layout;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// DOMRect and DOMRectReadOnly (Geometry Interfaces §3).
internal sealed partial class DomBindings
{
    private static readonly (string Name, Func<DomRectangle, double> Read, Action<DomRectangle, double>? Write)[] RectMembers =
    [
        ("x", static rect => rect.X, static (rect, value) => rect.X = value),
        ("y", static rect => rect.Y, static (rect, value) => rect.Y = value),
        ("width", static rect => rect.Width, static (rect, value) => rect.Width = value),
        ("height", static rect => rect.Height, static (rect, value) => rect.Height = value),
        ("top", static rect => Lesser(rect.Y, rect.Y + rect.Height), null),
        ("right", static rect => Greater(rect.X, rect.X + rect.Width), null),
        ("bottom", static rect => Greater(rect.Y, rect.Y + rect.Height), null),
        ("left", static rect => Lesser(rect.X, rect.X + rect.Width), null),
    ];

    private static double Lesser(double a, double b) => double.IsNaN(a) || double.IsNaN(b) ? double.NaN : Math.Min(a, b);

    private static double Greater(double a, double b) => double.IsNaN(a) || double.IsNaN(b) ? double.NaN : Math.Max(a, b);

    private void AddGeometry()
    {
        var fixedRects = new JsObject(Realm.ObjectPrototype);
        NativeFunction parent = RectInterface("DOMRectReadOnly", fixedRects, null);
        _rectPrototype = new JsObject(fixedRects);
        RectInterface("DOMRect", _rectPrototype, parent);
        foreach ((string name, Func<DomRectangle, double> read, Action<DomRectangle, double>? write) in RectMembers)
        {
            NativeCall get = (_, self, _) => read(Receiver<DomRectangle>(self));
            Getter(fixedRects, name, get);
            if (write is not null)
                Getter(
                    _rectPrototype,
                    name,
                    get,
                    (realm, self, arguments) =>
                    {
                        DomRectangle rect = Receiver<DomRectangle>(self);
                        write(rect, Operations.ToNumber(realm, Argument(arguments, 0)));
                        return JsValue.Undefined;
                    }
                );
        }
        Method(
            fixedRects,
            "toJSON",
            0,
            static (realm, self, _) =>
            {
                DomRectangle rect = Receiver<DomRectangle>(self);
                var json = new JsObject(realm.ObjectPrototype);
                foreach ((string name, Func<DomRectangle, double> read, Action<DomRectangle, double>? _) in RectMembers)
                    json.Add(name, read(rect), PropertyFlags.Default);
                return json.AsValue();
            }
        );
    }

    private NativeFunction RectInterface(string name, JsObject p, JsObject? parent)
    {
        NativeFunction constructor = Interface(
            name,
            p,
            parent,
            (realm, arguments, newTarget) =>
            {
                var rect = new DomRectangle(Realm.PrototypeFor(newTarget, p));
                for (int i = 0; i < 4; i++)
                    if (Argument(arguments, i) is { IsUndefined: false } given)
                        RectMembers[i].Write!(rect, Operations.ToNumber(realm, given));
                return rect.AsValue();
            }
        );
        Method(
            constructor,
            "fromRect",
            0,
            (realm, _, arguments) =>
            {
                var rect = new DomRectangle(p);
                JsObject? given = Options(
                    Argument(arguments, 0),
                    $"Failed to execute 'fromRect' on '{name}': The provided value is not of type 'DOMRectInit'."
                );
                for (int i = 0; i < 4; i++)
                    if (given?.Get(RectMembers[i].Name) is { IsUndefined: false } value)
                        RectMembers[i].Write!(rect, Operations.ToNumber(realm, value));
                return rect.AsValue();
            }
        );
        return constructor;
    }

    private JsValue Rect(LayoutRect box) =>
        new DomRectangle(_rectPrototype)
        {
            X = box.X,
            Y = box.Y,
            Width = box.Width,
            Height = box.Height,
        }.AsValue();
}

internal sealed class DomRectangle : JsObject
{
    public DomRectangle(JsObject prototype)
        : base(prototype) => Heap.Allocate(2 * Heap.ValueBytes);

    public double X { get; set; }

    public double Y { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(2 * Heap.ValueBytes);
    }
}
