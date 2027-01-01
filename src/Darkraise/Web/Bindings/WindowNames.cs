using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>
/// The object between the window's prototype and EventTarget's that answers for the page's elements by name (HTML
/// §7.2.2.3, named access on the Window object): an element by its id, and an img, form, embed or object by its name too.
/// Anything the window has of its own, a script's variable among it, comes first.
/// </summary>
internal sealed class WindowNames(JsObject prototype, DomBindings dom) : JsObject(prototype)
{
    // A name is looked up again only once the document has changed.
    private readonly Dictionary<string, JsValue?> _found = new(StringComparer.Ordinal);
    private long _version = -1;

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (!key.IsSymbol && Find(key.Name) is { } value)
        {
            descriptor = PropertyDescriptor.Data(value, PropertyFlags.Hidden);
            return true;
        }
        return base.TryGetOwnProperty(key, out descriptor);
    }

    // The elements are the document's: a script cannot define or delete a name here.
    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor) => false;

    public override bool Delete(in PropertyKey key) => key.IsSymbol || Find(key.Name) is null;

    private JsValue? Find(string name)
    {
        if (name.Length == 0)
            return null;
        if (dom.FrameWindow(name) is { } window)
            return window;
        if (!dom.MayBeNamed(name))
            return null;
        if (_version != dom.NameVersion)
        {
            _found.Clear();
            _version = dom.NameVersion;
        }
        if (_found.TryGetValue(name, out JsValue? known))
            return known;
        List<HtmlNode> named = dom.Named(name);
        // A page can ask for names without end while it changes nothing.
        if (_found.Count >= MaxNames)
            _found.Clear();
        return _found[name] = named.Count switch
        {
            0 => (JsValue?)null,
            1 => dom.Wrap(named[0]),
            _ => dom.NamedCollection(name),
        };
    }

    private const int MaxNames = 256;
}
