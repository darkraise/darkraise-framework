namespace Darkraise.Scripting.Runtime;

// Intl.DateTimeFormat.
internal sealed partial class Realm
{
    private void AddDateTimeFormat(JsObject intl)
    {
        const string Name = "DateTimeFormat";
        JsObject prototype = AddFormat(
            intl,
            Name,
            callable: true,
            static (realm, prototype, locales, options) =>
                new JsDateTimeFormat(
                    prototype,
                    DateTimeFormatOptions.Read(realm, locales, options, DateTimeFormatOptions.Defaults.Any)
                )
        );
        Accessor(
            prototype,
            "format",
            "format",
            static (realm, self, _) =>
            {
                JsDateTimeFormat format = ThisFormat<JsDateTimeFormat>(self, Name, "format");
                DateTimeFormatOptions options = format.Options;
                return (
                    format.Bound ??= new NativeFunction(
                        realm,
                        "",
                        1,
                        (r, _, arguments) => Allocated(options.Format(r.TimeToFormat(Argument(arguments, 0))))
                    )
                ).AsValue();
            }
        );
        Method(
            prototype,
            "formatToParts",
            1,
            static (realm, self, arguments) =>
            {
                JsDateTimeFormat format = ThisFormat<JsDateTimeFormat>(self, Name, "formatToParts");
                double t = realm.TimeToFormat(Argument(arguments, 0));
                return PartsArray(realm, format.Options.FormatToParts(t)).AsValue();
            }
        );
        Method(
            prototype,
            "formatRange",
            2,
            static (realm, self, arguments) =>
            {
                JsDateTimeFormat format = ThisFormat<JsDateTimeFormat>(self, Name, "formatRange");
                (double start, double end) = realm.RangeToFormat(arguments);
                return Allocated(format.Options.FormatRange(start, end));
            }
        );
        Method(
            prototype,
            "formatRangeToParts",
            2,
            static (realm, self, arguments) =>
            {
                JsDateTimeFormat format = ThisFormat<JsDateTimeFormat>(self, Name, "formatRangeToParts");
                (double start, double end) = realm.RangeToFormat(arguments);
                var array = new JsArray(realm.ArrayPrototype);
                foreach ((string type, string value, string source) in format.Options.FormatRangeToParts(start, end))
                {
                    var part = new JsObject(realm.ObjectPrototype);
                    part.CreateDataProperty("type", type);
                    part.CreateDataProperty("value", Allocated(value));
                    part.CreateDataProperty("source", source);
                    array.Append(part.AsValue());
                }
                return array.AsValue();
            }
        );
        Method(
            prototype,
            "resolvedOptions",
            0,
            static (realm, self, _) =>
                ThisFormat<JsDateTimeFormat>(self, Name, "resolvedOptions").Options.Resolved(realm).AsValue()
        );
    }

    private double TimeToFormat(JsValue value) => value.IsUndefined ? Now() : ValidTime(Operations.ToNumber(this, value));

    private (double Start, double End) RangeToFormat(ReadOnlySpan<JsValue> arguments)
    {
        JsValue first = Argument(arguments, 0);
        JsValue last = Argument(arguments, 1);
        if (first.IsUndefined || last.IsUndefined)
            throw JsException.Type("Invalid time value");
        double start = Operations.ToNumber(this, first);
        double end = Operations.ToNumber(this, last);
        return (ValidTime(start), ValidTime(end));
    }

    private static double ValidTime(double t)
    {
        t = DateMath.TimeClip(t);
        return double.IsNaN(t) ? throw JsException.Range("Invalid time value") : t;
    }
}

/// <summary>An Intl.DateTimeFormat: its resolved options.</summary>
internal sealed class JsDateTimeFormat : JsObject
{
    private const int OptionBytes = 200;

    public JsDateTimeFormat(JsObject prototype, DateTimeFormatOptions options)
        : base(prototype)
    {
        Heap.Allocate(OptionBytes);
        Options = options;
    }

    public DateTimeFormatOptions Options { get; }

    // The function the format getter gives, made once.
    public NativeFunction? Bound { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(OptionBytes);
        tracer.Visit(Bound);
    }
}
