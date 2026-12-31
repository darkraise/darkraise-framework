using System.Globalization;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// What a script asks a video, an audio and a canvas: they play and draw nothing here, and say so in the way of a browser that
// knows none of the formats and none of the contexts.
internal sealed partial class DomBindings
{
    private void AddMedia(JsObject media, JsObject video, JsObject canvas)
    {
        var constructor = (JsObject)media.Get("constructor").ObjectOrNull!;
        foreach (JsObject holder in new[] { media, constructor })
            AddConstants(
                holder,
                ("NETWORK_EMPTY", 0),
                ("NETWORK_IDLE", 1),
                ("NETWORK_LOADING", 2),
                ("NETWORK_NO_SOURCE", 3),
                ("HAVE_NOTHING", 0),
                ("HAVE_METADATA", 1),
                ("HAVE_CURRENT_DATA", 2),
                ("HAVE_FUTURE_DATA", 3),
                ("HAVE_ENOUGH_DATA", 4)
            );
        Address(media, "src");
        foreach (string name in new[] { "autoplay", "loop", "controls" })
            ReflectBoolean(media, name);
        ReflectBoolean(media, "defaultMuted", "muted");
        Getter(
            media,
            "preload",
            static (_, self, _) =>
                ElementThis(self).GetAttributeValue("preload") is ("none" or "auto") and var given ? given : "metadata",
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                SetAttribute(element, "preload", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        foreach (
            (string name, JsValue value) in new (string, JsValue)[]
            {
                ("paused", true),
                ("ended", false),
                ("seeking", false),
                ("duration", double.NaN),
                ("readyState", 0),
                ("networkState", 0),
                ("error", JsValue.Null),
                ("currentSrc", ""),
            }
        )
            Getter(media, name, (_, _, _) => value);
        AddEmptyRanges(media);
        Setting(media, "currentTime", 0);
        Setting(media, "volume", 1);
        Setting(media, "playbackRate", 1);
        Setting(media, "defaultPlaybackRate", 1);
        Getter(
            media,
            "muted",
            static (_, self, _) =>
                (self.ObjectOrNull as DomNode)?.Settings is { } own && own.TryGetValue("muted", out double muted)
                    ? muted != 0
                    : ElementThis(self).HasAttribute("muted"),
            static (_, self, arguments) =>
            {
                SettingsOf(self)["muted"] = Operations.ToBoolean(Argument(arguments, 0)) ? 1 : 0;
                return JsValue.Undefined;
            }
        );
        Method(
            media,
            "canPlayType",
            1,
            static (_, _, arguments) =>
            {
                RequireArguments(arguments, 1, "canPlayType", "HTMLMediaElement");
                return "";
            }
        );
        Method(
            media,
            "play",
            0,
            static (realm, _, _) =>
                Settled(realm, () => throw realm.DomException("NotSupportedError", "The element has no supported sources."))
        );
        foreach (string name in new[] { "pause", "load" })
            Method(media, name, 0, static (_, _, _) => JsValue.Undefined);

        Constructor(
            _elementPrototypes["audio"],
            "Audio",
            "audio",
            static (realm, arguments, element) =>
            {
                SetAttribute(element, "preload", "auto");
                if (Argument(arguments, 0) is { IsUndefined: false } source)
                    SetAttribute(element, "src", WellFormed(realm, source));
            }
        );

        Address(video, "poster");
        ReflectBoolean(video, "playsInline", "playsinline");
        ReflectNumber(video, "width", "width", static _ => 0);
        ReflectNumber(video, "height", "height", static _ => 0);
        Getter(video, "videoWidth", static (_, _, _) => 0);
        Getter(video, "videoHeight", static (_, _, _) => 0);

        ReflectNumber(canvas, "width", "width", static _ => 300);
        ReflectNumber(canvas, "height", "height", static _ => 150);
        Method(
            canvas,
            "getContext",
            1,
            static (_, _, arguments) =>
            {
                RequireArguments(arguments, 1, "getContext", "HTMLCanvasElement");
                return JsValue.Null;
            }
        );
        // As of a canvas without any pixels.
        Method(canvas, "toDataURL", 0, static (_, _, _) => "data:,");
        Method(
            canvas,
            "toBlob",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "toBlob", "HTMLCanvasElement");
                if (arguments[0].ObjectOrNull is not JsFunction told)
                    throw JsException.Type(
                        "Failed to execute 'toBlob' on 'HTMLCanvasElement': parameter 1 is not of type 'Function'."
                    );
                DomBindings dom = Of(realm);
                if (dom.HasRoomForTask)
                    dom.QueueTask(
                        () =>
                        {
                            if (dom.IsRunnable)
                                dom.Call(told, [JsValue.Null]);
                        },
                        told
                    );
                return JsValue.Undefined;
            }
        );
    }

    // What an element without a medium has of times and of tracks: none.
    private void AddEmptyRanges(JsObject media)
    {
        var times = new JsObject(Realm.ObjectPrototype);
        Interface("TimeRanges", times, null, null);
        Getter(times, "length", static (_, _, _) => 0);
        foreach (string name in new[] { "start", "end" })
            Method(
                times,
                name,
                1,
                (realm, _, arguments) =>
                {
                    RequireArguments(arguments, 1, name, "TimeRanges");
                    uint index = Operations.ToUint32(Operations.ToNumber(realm, arguments[0]));
                    throw realm.DomException(
                        "IndexSizeError",
                        $"Failed to execute '{name}' on 'TimeRanges': The index provided ({index}) is greater than or equal to the maximum bound (0)."
                    );
                }
            );
        JsValue none = new JsObject(times).AsValue();
        foreach (string name in new[] { "buffered", "played", "seekable" })
            Getter(media, name, (_, _, _) => none);

        var tracks = new JsObject(EventTargetPrototype);
        Interface("TextTrackList", tracks, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        Getter(tracks, "length", static (_, _, _) => 0);
        Method(tracks, "getTrackById", 1, static (_, _, _) => JsValue.Null);
        tracks.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
        JsValue noTracks = new ListenerTarget(tracks).AsValue();
        Getter(media, "textTracks", (_, _, _) => noTracks);
    }

    private static Dictionary<string, double> SettingsOf(JsValue self)
    {
        var node = (DomNode)self.ObjectOrNull!;
        if (node.Settings is null)
            Heap.Allocate(2 * Heap.ObjectBytes);
        return node.Settings ??= new Dictionary<string, double>(StringComparer.Ordinal);
    }

    // A number that a script sets, which stays with the element.
    private void Setting(JsObject p, string name, double first) =>
        Getter(
            p,
            name,
            (_, self, _) =>
            {
                return (self.ObjectOrNull as DomNode)?.Settings?.GetValueOrDefault(name, first) ?? first;
            },
            (realm, self, arguments) =>
            {
                double value = Operations.ToNumber(realm, Argument(arguments, 0));
                if (!double.IsFinite(value))
                    throw JsException.Type(
                        $"Failed to set the '{name}' property on 'HTMLMediaElement': The provided double value is non-finite."
                    );
                if (name == "volume" && value is < 0 or > 1)
                    throw Realm.DomException(
                        "IndexSizeError",
                        $"Failed to set the 'volume' property on 'HTMLMediaElement': The volume provided ({value.ToString(CultureInfo.InvariantCulture)}) is outside the range [0, 1]."
                    );
                SettingsOf(self)[name] = value;
                return JsValue.Undefined;
            }
        );

    private void AddEditable()
    {
        Getter(
            HtmlElementPrototype,
            "contentEditable",
            static (_, self, _) => EditableOf(ElementThis(self)) ?? "inherit",
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                string given = Text(realm, Argument(arguments, 0));
                string value = given.ToLowerInvariant();
                if (value is not ("true" or "false" or "plaintext-only" or "inherit"))
                    throw Of(realm)
                        .Realm.DomException(
                            "SyntaxError",
                            $"Failed to set the 'contentEditable' property on 'HTMLElement': The value provided ('{RuntimeIssues.Cut(given)}') is not one of 'true', 'false', 'plaintext-only', or 'inherit'."
                        );
                if (value == "inherit")
                    RemoveAttribute(element, "contenteditable");
                else
                    SetAttribute(element, "contenteditable", value);
                return JsValue.Undefined;
            }
        );
        Getter(
            HtmlElementPrototype,
            "isContentEditable",
            static (_, self, _) =>
            {
                for (HtmlNode? node = ElementThis(self); node is HtmlElement element; node = node.ParentNode)
                {
                    Heap.Step();
                    if (EditableOf(element) is { } own)
                        return own != "false";
                }
                return false;
            }
        );
    }

    private static string? EditableOf(HtmlElement element) =>
        element.GetAttributeValue("contenteditable")?.ToLowerInvariant() switch
        {
            "" or "true" => "true",
            "false" => "false",
            "plaintext-only" => "plaintext-only",
            _ => null,
        };
}
