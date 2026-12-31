namespace Darkraise.Scripting.Runtime;

// Intl.Locale and Intl.getCanonicalLocales.
internal sealed partial class Realm
{
    private static readonly (string Name, string Key)[] s_keywords =
    [
        ("calendar", "ca"),
        ("collation", "co"),
        ("hourCycle", "hc"),
        ("caseFirst", "kf"),
        ("numeric", "kn"),
        ("numberingSystem", "nu"),
    ];

    private void AddLocale(JsObject intl)
    {
        Method(
            intl,
            "getCanonicalLocales",
            1,
            static (realm, _, arguments) =>
            {
                var list = new JsArray(realm.ArrayPrototype);
                foreach (string tag in Locales(realm, Argument(arguments, 0)))
                    list.Append(Allocated(tag));
                return list.AsValue();
            }
        );

        var prototype = new JsObject(ObjectPrototype);
        _intlPrototypes.Add(prototype);
        var constructor = new NativeFunction(
            this,
            "Locale",
            1,
            static (_, _, _) => throw JsException.Type("Constructor Intl.Locale requires 'new'"),
            (realm, arguments, newTarget) =>
                new JsLocale(PrototypeFor(newTarget, prototype), ReadLocale(realm, arguments)).AsValue()
        );
        constructor.Add("prototype", prototype.AsValue(), PropertyFlags.None);
        prototype.Add("constructor", constructor.AsValue(), PropertyFlags.Hidden);
        prototype.Add(SymbolToStringTag, "Intl.Locale", PropertyFlags.Configurable);
        intl.Add("Locale", constructor.AsValue(), PropertyFlags.Hidden);
        Method(prototype, "toString", 0, static (_, self, _) => ThisFormat<JsLocale>(self, "Locale", "toString").Tag);
        Part("baseName", static id => id.BaseName);
        Part("language", static id => id.Language);
        Part("script", static id => id.Script);
        Part("region", static id => id.Region);
        foreach ((string name, string key) in s_keywords)
            Accessor(
                prototype,
                name,
                name,
                (_, self, _) =>
                {
                    string? value = LocaleKeyword(ThisFormat<JsLocale>(self, "Locale", name).Tag, key);
                    return key == "kn" ? value is "" or "true"
                        : value is null ? JsValue.Undefined
                        : value;
                }
            );
        Method(
            prototype,
            "getTextInfo",
            0,
            static (realm, self, _) =>
            {
                string language = ThisFormat<JsLocale>(self, "Locale", "getTextInfo").Id.Language;
                var info = new JsObject(realm.ObjectPrototype);
                info.CreateDataProperty(
                    "direction",
                    language is "ar" or "he" or "fa" or "ur" or "yi" or "ps" or "sd" ? "rtl" : "ltr"
                );
                return info.AsValue();
            }
        );

        void Part(string name, Func<LanguageTag, string> read) =>
            Accessor(
                prototype,
                name,
                name,
                (_, self, _) =>
                    read(ThisFormat<JsLocale>(self, "Locale", name).Id) is { Length: > 0 } text
                        ? Allocated(text)
                        : JsValue.Undefined
            );
    }

    // The tag, with what the options say in place of its own.
    private static string ReadLocale(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        JsValue given = Argument(arguments, 0);
        if (!given.IsString && !given.IsObject)
            throw JsException.Type("First argument to Intl.Locale constructor can't be empty or missing");
        string tag = given.ObjectOrNull is JsLocale known ? known.Tag : CheckLocale(Operations.ToString(realm, given));
        if (Argument(arguments, 1) is { IsUndefined: true })
            return tag;
        JsObject options = Operations.ToObject(realm, arguments[1]);
        LanguageTag id = LanguageTag.Parse(tag);
        string language = Read("language") ?? id.Language;
        string script = Read("script") ?? id.Script;
        string region = Read("region") ?? id.Region;
        string changed = CheckLocale(LanguageTag.Joined(language, script, region, id.Variants));
        var keywords = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach ((string name, string key) in s_keywords)
        {
            string? value = LocaleKeyword(tag, key);
            JsValue option = options.Get(name);
            if (!option.IsUndefined)
                value =
                    key != "kn" ? Operations.ToString(realm, option)
                    : Operations.ToBoolean(option) ? ""
                    : "false";
            if (value is not null)
                keywords[key] = value == "true" ? "" : value;
        }
        string extension = string.Concat(
            keywords.Select(static pair => pair.Value.Length == 0 ? $"-{pair.Key}" : $"-{pair.Key}-{pair.Value}")
        );
        return CheckLocale(extension.Length == 0 ? changed : $"{changed}-u{extension}");

        string? Read(string name) => options.Get(name) is { IsUndefined: false } value ? Operations.ToString(realm, value) : null;
    }
}

/// <summary>An Intl.Locale: a language tag in its canonical form.</summary>
internal sealed class JsLocale : JsObject
{
    public JsLocale(JsObject prototype, string tag)
        : base(prototype)
    {
        Heap.Allocate(Heap.StringBytes(tag.Length) * 2);
        (Tag, Id) = (tag, LanguageTag.Parse(tag));
    }

    public string Tag { get; }

    public LanguageTag Id { get; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(Tag);
        tracer.Add(Heap.StringBytes(Tag.Length));
    }
}
