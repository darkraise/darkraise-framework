namespace Darkraise.Win32UI.Draml;

using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Xml;
using System.Xml.Linq;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

internal static partial class DramlBuilder
{
    [GeneratedRegex(@"^\{(\w+)(\s+(.*))?\}$")]
    private static partial Regex ExtensionSyntax();

    [GeneratedRegex(@"^[A-Za-z_]\w*$")]
    private static partial Regex MemberNameSyntax();

    [RequiresUnreferencedCode("Resolves {Bind ...}/Command=... DataContext members via reflection.")]
    public static DramlView Build(string xml, object? dataContext)
    {
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(
                new StringReader(xml),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }
            );
            document = XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            throw new DramlParseException($"Malformed XML: {ex.Message}", Math.Max(ex.LineNumber, 1), ex.LinePosition);
        }

        var root = document.Root;
        if (root is null || root.Name.LocalName != "View")
            throw Error(root ?? (XObject)document, "draml markup must have a <View> root element.");

        var children = root.Elements().ToArray();
        if (children.Length != 1)
            throw Error(root, $"<View> must contain exactly one root control element, found {children.Length}.");

        var names = new Dictionary<string, Control>(StringComparer.Ordinal);
        ThrowIfAttachedAttributes(children[0]);
        var control = BuildElement(children[0], dataContext, names);
        return new DramlView(control, names);
    }

    /// <summary>Attached attributes are applied by the parent element; anywhere without one they are orphans.</summary>
    private static void ThrowIfAttachedAttributes(XElement element)
    {
        var orphan = element.Attributes().FirstOrDefault(a => !a.IsNamespaceDeclaration && a.Name.LocalName.Contains('.'));
        if (orphan is not null)
            throw Error(element, $"Attached attribute '{orphan.Name.LocalName}' requires a matching parent element.");
    }

    [RequiresUnreferencedCode("Resolves {Bind ...}/Command=... DataContext members via reflection.")]
    private static Control BuildElement(XElement element, object? dataContext, Dictionary<string, Control> names)
    {
        var name = element.Name.LocalName;
        var entry = DramlRegistry.Find(name) ?? throw Error(element, $"Unknown draml element <{name}>.");

        var control = entry.Factory();

        // Children before attributes: index-like attributes (TabControl.ActiveTabIndex validates
        // against the tab count) must see their items, and XML attribute order must never matter.
        XElement? itemTemplate = null;
        bool hasControlChildren = false;
        foreach (var child in element.Elements())
        {
            var childName = child.Name.LocalName;

            if (childName == "ItemTemplate")
            {
                if (itemTemplate is not null)
                    throw Error(child, $"<{name}> declares more than one <ItemTemplate>.");
                var roots = child.Elements().ToArray();
                if (roots.Length != 1)
                    throw Error(child, $"<ItemTemplate> must contain exactly one root control element, found {roots.Length}.");
                ThrowIfAttachedAttributes(roots[0]); // template instances have no attach-capable parent element
                itemTemplate = roots[0];
                continue;
            }

            if (entry.Children?.TryGetValue(childName, out var handler) == true)
            {
                ApplyItemChild(control, name, handler!, child, dataContext, names);
                continue;
            }

            if (!entry.AllowsChildren || control is not ContainerControl container)
                throw Error(
                    child,
                    entry.Children is { Count: > 0 }
                        ? $"<{childName}> is not a valid child of <{name}> — expected {string.Join(", ", entry.Children.Keys.Select(k => $"<{k}>"))}."
                        : $"<{name}> does not accept child elements."
                );

            var builtChild = BuildElement(child, dataContext, names);
            container.Add(builtChild);
            ApplyAttachedAttributes(control, entry, name, builtChild, child);
            hasControlChildren = true;
        }

        foreach (var attribute in element.Attributes())
        {
            var attrName = attribute.Name.LocalName;
            // Dotted names are attached attributes (applied by the parent element); Command,
            // CommandParameter, and ItemsSource pair with other attributes and wire after the loop.
            if (
                attribute.IsNamespaceDeclaration
                || attrName.Contains('.')
                || attrName is "Command" or "CommandParameter" or "ItemsSource"
            )
                continue;
            ApplyAttribute(control, entry, element, attribute, dataContext, names);
        }

        WireItemsSource(control, entry, element, name, itemTemplate, hasControlChildren, dataContext);
        WireCommandAttributes(control, element, dataContext);

        return control;
    }

    [RequiresUnreferencedCode("Resolves the ItemsSource member on the DataContext via reflection.")]
    private static void WireItemsSource(
        Control control,
        DramlRegistry.Element entry,
        XElement element,
        string name,
        XElement? itemTemplate,
        bool hasControlChildren,
        object? dataContext
    )
    {
        var itemsSource = element.Attribute("ItemsSource");
        if (itemsSource is null && itemTemplate is null)
            return;

        if (itemsSource is null)
            throw Error(element, $"<{name}> has an <ItemTemplate> but no ItemsSource=\"{{Bind ...}}\" attribute.");
        if (itemTemplate is not null && hasControlChildren)
            throw Error(element, $"<{name}> cannot mix an <ItemTemplate> with static control children.");

        var match = ExtensionSyntax().Match(itemsSource.Value);
        if (!match.Success || match.Groups[1].Value != "Bind" || !MemberNameSyntax().IsMatch(match.Groups[3].Value))
            throw Error(element, $"ItemsSource on <{name}> must be a {{Bind PropertyName}} expression.");
        if (dataContext is null)
            throw Error(element, $"ItemsSource on <{name}> requires a DataContext.");

        var memberName = match.Groups[3].Value;
        var property =
            dataContext.GetType().GetProperty(memberName)
            ?? throw Error(element, $"DataContext '{dataContext.GetType().Name}' has no property '{memberName}'.");

        Action<System.Collections.IEnumerable?> applyAll;
        if (itemTemplate is not null)
        {
            if (control is not ContainerControl container)
                throw Error(element, $"<{name}> does not support an <ItemTemplate>.");
            applyAll = collection =>
            {
                foreach (var existing in container.Children.ToArray())
                    container.Remove(existing); // disposes each instance's bindings with it
                if (collection is null)
                    return;
                foreach (var item in collection)
                {
                    // Isolated name scope: template Names must not collide across instances
                    // or leak into the view's scope.
                    var instanceNames = new Dictionary<string, Control>(StringComparer.Ordinal);
                    container.Add(BuildElement(itemTemplate, item, instanceNames));
                }
            };
        }
        else
        {
            var site =
                ResolveValueSite(control, entry, "ItemsSource")
                ?? throw Error(element, $"ItemsSource on <{name}> requires an <ItemTemplate> child.");
            applyAll = collection => site.Apply(collection);
        }

        BindingExtensions.Track(control, new DramlItemsBinding(dataContext, property, applyAll));
    }

    private static void ApplyAttachedAttributes(
        Control parent,
        DramlRegistry.Element entry,
        string parentName,
        Control child,
        XElement childElement
    )
    {
        Dictionary<string, string>? values = null;
        foreach (var attribute in childElement.Attributes())
        {
            var attrName = attribute.Name.LocalName;
            if (attribute.IsNamespaceDeclaration || !attrName.Contains('.'))
                continue;

            var parts = attrName.Split('.');
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
                throw Error(childElement, $"Invalid attached attribute '{attrName}' — expected 'Parent.Property'.");
            if (parts[0] != parentName)
                throw Error(childElement, $"Attached attribute '{attrName}' does not match parent <{parentName}>.");
            if (entry.Attached is null)
                throw Error(childElement, $"<{parentName}> does not support attached attributes ('{attrName}').");
            if (!entry.Attached.Attributes.Contains(parts[1]))
                throw Error(childElement, $"Unknown attached attribute '{parts[1]}' on <{parentName}> (via '{attrName}').");

            (values ??= new Dictionary<string, string>(StringComparer.Ordinal))[parts[1]] = attribute.Value;
        }

        if (values is null)
            return;

        try
        {
            entry.Attached!.Apply(parent, child, new DramlAttachedContext(values));
        }
        catch (FormatException ex)
        {
            throw Error(childElement, $"Invalid attached attributes on <{childElement.Name.LocalName}>: {ex.Message}.");
        }
    }

    [RequiresUnreferencedCode("Nested content may resolve {Bind ...}/Command=... DataContext members via reflection.")]
    private static void ApplyItemChild(
        Control control,
        string parentName,
        DramlChildHandler handler,
        XElement child,
        object? dataContext,
        Dictionary<string, Control> names
    )
    {
        var childName = child.Name.LocalName;

        ValidateItemElement(handler, child);

        var context = new DramlChildContext(
            child,
            nested =>
            {
                ThrowIfAttachedAttributes(nested); // item content has no attach-capable parent
                return BuildElement(nested, dataContext, names);
            },
            memberName =>
            {
                if (dataContext is null)
                    throw new FormatException($"Command=\"{memberName}\" requires a DataContext");
                var property =
                    dataContext.GetType().GetProperty(memberName)
                    ?? throw new FormatException($"DataContext '{dataContext.GetType().Name}' has no property '{memberName}'");
                return property.GetValue(dataContext) as ICommand
                    ?? throw new FormatException($"'{memberName}' is not an ICommand");
            }
        );
        try
        {
            handler.Apply(control, context);
        }
        catch (FormatException ex)
        {
            throw Error(child, $"Invalid <{childName}> in <{parentName}>: {ex.Message}.");
        }
    }

    /// <summary>
    /// Structural validation of an item element — unknown attributes and, for recursive item
    /// models, that every nested element repeats the item name — done eagerly, before the
    /// handler runs, so markup mistakes are loud even on subtrees a handler never materializes,
    /// each positioned at its own element.
    /// </summary>
    private static void ValidateItemElement(DramlChildHandler handler, XElement element)
    {
        var name = element.Name.LocalName;
        foreach (var attribute in element.Attributes())
        {
            if (!attribute.IsNamespaceDeclaration && !handler.Attributes.Contains(attribute.Name.LocalName))
                throw Error(element, $"Unknown attribute '{attribute.Name.LocalName}' on <{name}>.");
        }

        if (handler.AllowsNestedItems)
        {
            foreach (var nested in element.Elements())
            {
                if (nested.Name.LocalName != name)
                    throw Error(nested, $"<{nested.Name.LocalName}> is not a valid child of <{name}> — expected <{name}>.");
                ValidateItemElement(handler, nested);
            }
            return;
        }

        if (!handler.AllowsContent && element.Elements().Any())
            throw Error(element, $"<{name}> does not accept child elements.");
    }

    [RequiresUnreferencedCode("Resolves {Bind ...}/Command=... DataContext members via reflection.")]
    private static void ApplyAttribute(
        Control control,
        DramlRegistry.Element entry,
        XElement element,
        XAttribute attribute,
        object? dataContext,
        Dictionary<string, Control> names
    )
    {
        var attrName = attribute.Name.LocalName;
        var value = attribute.Value;

        switch (attrName)
        {
            case "Name":
                if (!names.TryAdd(value, control))
                    throw Error(element, $"Duplicate Name '{value}' — names must be unique within a view.");
                return;
        }

        // "{}" escapes a leading brace so literal "{...}" text is expressible (XAML convention).
        if (value.StartsWith("{}", StringComparison.Ordinal))
        {
            value = value[2..];
        }
        else if (ExtensionSyntax().Match(value) is { Success: true } extension)
        {
            ApplyExtension(control, entry, element, attrName, extension.Groups[1].Value, extension.Groups[3].Value, dataContext);
            return;
        }

        switch (attrName)
        {
            case "Width":
                control.Width = ParseInt(element, attrName, value);
                return;
            case "Height":
                control.Height = ParseInt(element, attrName, value);
                return;
            case "Visible":
                control.Visible = ParseBool(element, attrName, value);
                return;
            case "Enabled":
                control.Enabled = ParseBool(element, attrName, value);
                return;
            case "Margin":
            {
                var (l, t, r, b) = ParseSpacing(element, attrName, value);
                control.Margin = new Margin(l, t, r, b);
                return;
            }
            case "Padding":
            {
                var (l, t, r, b) = ParseSpacing(element, attrName, value);
                control.Padding = new Padding(l, t, r, b);
                return;
            }
            case "BorderColor":
                try
                {
                    control.BorderColor = DramlSetter.ParseColor(value);
                }
                catch (FormatException ex)
                {
                    throw Error(element, $"Invalid value for 'BorderColor' on <{element.Name.LocalName}>: {ex.Message}.");
                }
                return;
            case "CornerRadius":
                control.CornerRadius = ParseInt(element, attrName, value);
                return;
        }

        if (!entry.Setters.TryGetValue(attrName, out var setter))
            throw Error(element, $"Unknown attribute '{attrName}' on <{element.Name.LocalName}>.");

        try
        {
            setter.ApplyText(control, value);
        }
        catch (FormatException ex)
        {
            throw Error(element, $"Invalid value for '{attrName}' on <{element.Name.LocalName}>: {ex.Message}.");
        }
    }

    [RequiresUnreferencedCode("The Bind extension resolves DataContext members via reflection.")]
    private static void ApplyExtension(
        Control control,
        DramlRegistry.Element entry,
        XElement element,
        string attrName,
        string extensionName,
        string argument,
        object? dataContext
    )
    {
        bool knownAttribute =
            attrName is "Width" or "Height" or "Margin" or "Padding" or "Visible" or "Enabled" or "BorderColor" or "CornerRadius"
            || entry.Setters.ContainsKey(attrName);
        if (!knownAttribute)
            throw Error(element, $"Unknown attribute '{attrName}' on <{element.Name.LocalName}>.");

        var site =
            ResolveValueSite(control, entry, attrName)
            ?? throw Error(element, $"Attribute '{attrName}' on <{element.Name.LocalName}> does not support markup extensions.");

        // Bind stays built into the loader (not the extension table) so its reflection lives
        // under this method's RequiresUnreferencedCode instead of leaking trim warnings from
        // a registration site.
        if (extensionName == "Bind")
        {
            if (argument == ".")
            {
                // The DataContext itself — a one-way snapshot for primitive item templates.
                if (dataContext is null)
                    throw Error(element, $"'{attrName}' uses {{Bind .}} but no DataContext was supplied.");
                site.Apply(dataContext);
                return;
            }
            if (!MemberNameSyntax().IsMatch(argument))
                throw Error(element, $"{{Bind}} expects a property name, got '{argument}'.");
            WireBinding(control, site, element, attrName, argument, dataContext);
            return;
        }

        var handler =
            DramlRegistry.FindExtension(extensionName)
            ?? throw Error(
                element,
                $"Unknown markup extension '{{{extensionName}}}' on '{attrName}' — expected one of [{string.Join(", ", DramlRegistry.ExtensionNames)}]."
            );

        var context = new DramlExtensionContext(control, attrName, argument, dataContext, site.Apply);
        try
        {
            handler(context);
        }
        catch (FormatException ex)
        {
            throw Error(element, $"Invalid value for '{attrName}' on <{element.Name.LocalName}>: {ex.Message}.");
        }
    }

    /// <summary>
    /// The typed-value surface of an attribute, when it has one: how extensions push values in,
    /// and (for two-way-capable attributes) how to observe control-side changes.
    /// </summary>
    private static (Action<object?> Apply, Action<Action<object?>>? Subscribe)? ResolveValueSite(
        Control control,
        DramlRegistry.Element entry,
        string attrName
    )
    {
        switch (attrName)
        {
            case "BorderColor":
                return (
                    v =>
                        control.BorderColor = v is Graphics.Color color
                            ? color
                            : throw new FormatException("expected a Color value"),
                    null
                );
            case "Visible":
                return (v => control.Visible = v is true, null);
            case "Enabled":
                return (v => control.Enabled = v is true, null);
            case "Width":
                return (v => control.Width = v is int w ? w : throw new FormatException("expected an int value"), null);
            case "Height":
                return (v => control.Height = v is int h ? h : throw new FormatException("expected an int value"), null);
        }

        if (entry.Setters.TryGetValue(attrName, out var setter) && setter.ApplyValue is { } apply)
            return (v => apply(control, v), setter.SubscribeChanged is { } subscribe ? push => subscribe(control, push) : null);

        return null;
    }

    [RequiresUnreferencedCode("Resolves the bound member on the DataContext via reflection.")]
    private static void WireBinding(
        Control control,
        (Action<object?> Apply, Action<Action<object?>>? Subscribe) site,
        XElement element,
        string attrName,
        string memberName,
        object? dataContext
    )
    {
        if (dataContext is null)
            throw Error(element, $"'{attrName}' uses {{Bind {memberName}}} but no DataContext was supplied.");

        var property =
            dataContext.GetType().GetProperty(memberName)
            ?? throw Error(element, $"DataContext '{dataContext.GetType().Name}' has no property '{memberName}'.");

        var binding = new DramlBinding(dataContext, property, control, (_, v) => site.Apply(v));
        site.Subscribe?.Invoke(binding.WriteBack);
        BindingExtensions.Track(control, binding);
    }

    [RequiresUnreferencedCode("Resolves command and parameter members on the DataContext via reflection.")]
    private static void WireCommandAttributes(Control control, XElement element, object? dataContext)
    {
        var commandAttr = element.Attribute("Command");
        var parameterAttr = element.Attribute("CommandParameter");
        if (commandAttr is null)
        {
            if (parameterAttr is not null)
                throw Error(element, $"CommandParameter on <{element.Name.LocalName}> requires a Command attribute.");
            return;
        }

        var memberName = commandAttr.Value;
        if (dataContext is null)
            throw Error(element, $"Command=\"{memberName}\" requires a DataContext.");

        var property =
            dataContext.GetType().GetProperty(memberName)
            ?? throw Error(element, $"DataContext '{dataContext.GetType().Name}' has no property '{memberName}'.");

        if (property.GetValue(dataContext) is not ICommand command)
            throw Error(element, $"'{memberName}' is not an ICommand.");

        var parameter = BuildParameterGetter(element, parameterAttr, dataContext);

        control.Click += () =>
        {
            if (command.CanExecute(parameter()))
                command.Execute(parameter());
        };
        control.Enabled = command.CanExecute(parameter());

        EventHandler onCanExecuteChanged = (_, _) => control.Enabled = command.CanExecute(parameter());
        command.CanExecuteChanged += onCanExecuteChanged;
        BindingExtensions.Track(control, new DramlDisposable(() => command.CanExecuteChanged -= onCanExecuteChanged));
    }

    /// <summary>Bound parameters are read live at click/CanExecute time, not captured at parse.</summary>
    [RequiresUnreferencedCode("Resolves a bound parameter member on the DataContext via reflection.")]
    private static Func<object?> BuildParameterGetter(XElement element, XAttribute? parameterAttr, object dataContext)
    {
        if (parameterAttr is null)
            return () => null;

        var value = parameterAttr.Value;
        if (value.StartsWith("{}", StringComparison.Ordinal))
        {
            var literal = value[2..];
            return () => literal;
        }

        if (ExtensionSyntax().Match(value) is { Success: true } match)
        {
            if (match.Groups[1].Value != "Bind")
                throw Error(element, $"CommandParameter supports literals and {{Bind ...}}, got '{value}'.");
            var member = match.Groups[3].Value;
            if (member == ".")
                return () => dataContext;
            if (!MemberNameSyntax().IsMatch(member))
                throw Error(element, $"{{Bind}} expects a property name, got '{member}'.");
            var property =
                dataContext.GetType().GetProperty(member)
                ?? throw Error(element, $"DataContext '{dataContext.GetType().Name}' has no property '{member}'.");
            return () => property.GetValue(dataContext);
        }

        return () => value;
    }

    private static int ParseInt(XElement element, string attr, string value) =>
        int.TryParse(value, out var i)
            ? i
            : throw Error(
                element,
                $"Invalid value for '{attr}' on <{element.Name.LocalName}>: expected an integer, got '{value}'."
            );

    private static bool ParseBool(XElement element, string attr, string value) =>
        bool.TryParse(value, out var b)
            ? b
            : throw Error(
                element,
                $"Invalid value for '{attr}' on <{element.Name.LocalName}>: expected true/false, got '{value}'."
            );

    private static (int L, int T, int R, int B) ParseSpacing(XElement element, string attr, string value)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        var numbers = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            numbers[i] = ParseInt(element, attr, parts[i]);
        return numbers.Length switch
        {
            1 => (numbers[0], numbers[0], numbers[0], numbers[0]),
            2 => (numbers[0], numbers[1], numbers[0], numbers[1]),
            4 => (numbers[0], numbers[1], numbers[2], numbers[3]),
            _ => throw Error(element, $"'{attr}' expects 1, 2, or 4 comma-separated integers, got '{value}'."),
        };
    }

    internal static DramlParseException Error(XObject source, string message)
    {
        var info = source as IXmlLineInfo;
        var line = info?.HasLineInfo() == true ? info.LineNumber : 1;
        var column = info?.HasLineInfo() == true ? info.LinePosition : 0;
        return new DramlParseException(message, line, column);
    }
}
