using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Darkraise.Win32UI.Generators;

[Generator]
public class DruiGenerator : IIncrementalGenerator
{
    public static readonly DiagnosticDescriptor XmlParseFailure = new(
        id: "DRUI001",
        title: "Invalid .drui XML",
        messageFormat: "Failed to parse .drui file: {0}",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnknownElement = new(
        id: "DRUI002",
        title: "Unknown .drui element",
        messageFormat: "Unknown element '{0}' in .drui markup",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MissingRequiredAttribute = new(
        id: "DRUI003",
        title: "Missing required .drui attribute",
        messageFormat: "Element '{0}' is missing required attribute '{1}'",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor EmptyView = new(
        id: "DRUI004",
        title: "Empty .drui view",
        messageFormat: "View '{0}' does not declare a root control element",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnknownAttribute = new(
        id: "DRUI005",
        title: "Unknown .drui attribute",
        messageFormat: "Unknown attribute '{0}' on element '{1}'",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ViewModelNotFound = new(
        id: "DRUI006",
        title: "ViewModel type not found",
        messageFormat: "ViewModel type '{0}' was not found in the compilation",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor PropertyNotFound = new(
        id: "DRUI007",
        title: "ViewModel property not found",
        messageFormat: "'{0}' has no accessible property '{1}'",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor RuntimeOnlyFeature = new(
        id: "DRUI008",
        title: "Feature not supported in compiled draml views",
        messageFormat: "'{0}' is not supported in compiled views — load this view at runtime with DramlView.Parse/LoadFile",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidValue = new(
        id: "DRUI009",
        title: "Invalid .drui attribute value",
        messageFormat: "Invalid value for '{0}' on '{1}': {2}",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor BindNotSupported = new(
        id: "DRUI010",
        title: "Attribute does not support {Bind}",
        messageFormat: "Attribute '{0}' on '{1}' does not support {{Bind}}",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CommandParameterRequiresCommand = new(
        id: "DRUI011",
        title: "CommandParameter without Command",
        messageFormat: "'CommandParameter' on '{0}' requires a 'Command' attribute",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ViewModelNotDarkraiseScreen = new(
        id: "DRUI012",
        title: "ViewModel does not derive from DarkraiseScreen",
        messageFormat: "ViewModel type '{0}' must derive from Darkraise.Mvvm.DarkraiseScreen",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidContent = new(
        id: "DRUI013",
        title: "Invalid .drui element content",
        messageFormat: "'{0}' must contain at most one control element",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CommandPropertyNotICommand = new(
        id: "DRUI014",
        title: "Command property is not an ICommand",
        messageFormat: "Property '{1}' on '{0}' does not implement System.Windows.Input.ICommand",
        category: "Drui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>Attached-attribute names each attach-capable container recognizes on its children.</summary>
    private static readonly Dictionary<string, string[]> AttachedNames = new(StringComparer.Ordinal)
    {
        ["GridPanel"] = new[] { "Row", "Column", "RowSpan", "ColumnSpan" },
        ["DockPanel"] = new[] { "Dock" },
    };

    /// <summary>Name of the markup-parsing pipeline step, so tests can assert it is cached.</summary>
    internal const string ParseStepName = "DruiMarkupParse";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Reading and parsing the markup happens in its OWN pipeline step, keyed on the file
        // alone. The output step below has to be combined with the compilation — it resolves
        // ViewModel symbols — and that combination changes on every keystroke anywhere in the
        // project. Doing the read and the XML parse there meant every .drui file in the
        // solution was re-parsed on each edit; now an unchanged file returns its cached parse.
        var parsedMarkup = context
            .AdditionalTextsProvider.Where(static file =>
                file.Path.EndsWith(".drui", StringComparison.OrdinalIgnoreCase)
                || file.Path.EndsWith(".draml", StringComparison.OrdinalIgnoreCase)
            )
            .Select(static (file, ct) => ParsedMarkup.Read(file, ct))
            .WithTrackingName(ParseStepName);

        context.RegisterSourceOutput(
            parsedMarkup.Combine(context.CompilationProvider),
            static (ctx, pair) =>
            {
                var (parsed, compilation) = pair;
                if (parsed is null)
                    return;

                if (parsed.ParseError is { } error)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            XmlParseFailure,
                            LocationAt(parsed.FilePath, parsed.Text, error.Line, error.Column),
                            error.Message
                        )
                    );
                    return;
                }

                var generated = GenerateViewCode(ctx, parsed, compilation);
                if (generated is null)
                    return;

                var fileName = Path.GetFileNameWithoutExtension(parsed.FilePath) + ".g.cs";
                ctx.AddSource(fileName, SourceText.From(generated, Encoding.UTF8));
            }
        );
    }

    /// <summary>
    /// A markup file that has already been read and parsed. Produced by a pipeline step that
    /// depends only on the file, so the parse survives edits elsewhere in the project.
    /// </summary>
    private sealed class ParsedMarkup
    {
        private ParsedMarkup(string filePath, SourceText text, XDocument? document, MarkupError? parseError)
        {
            FilePath = filePath;
            Text = text;
            Document = document;
            ParseError = parseError;
        }

        public string FilePath { get; }
        public SourceText Text { get; }
        public XDocument? Document { get; }
        public MarkupError? ParseError { get; }

        public static ParsedMarkup? Read(AdditionalText file, CancellationToken cancellationToken)
        {
            var text = file.GetText(cancellationToken);
            if (text is null)
                return null;

            try
            {
                var document = XDocument.Parse(text.ToString(), LoadOptions.SetLineInfo);
                return new ParsedMarkup(file.Path, text, document, null);
            }
            catch (XmlException ex)
            {
                // The exception itself is not retained: holding it would keep parser state
                // alive in the generator cache for the lifetime of the compilation.
                return new ParsedMarkup(file.Path, text, null, new MarkupError(ex.LineNumber, ex.LinePosition, ex.Message));
            }
        }
    }

    private readonly struct MarkupError(int line, int column, string message)
    {
        public int Line { get; } = line;
        public int Column { get; } = column;
        public string Message { get; } = message;
    }

    private static string? GenerateViewCode(SourceProductionContext ctx, ParsedMarkup parsed, Compilation compilation)
    {
        var filePath = parsed.FilePath;
        var text = parsed.Text;
        var root = parsed.Document!.Root;
        if (root is null)
        {
            ctx.ReportDiagnostic(
                Diagnostic.Create(XmlParseFailure, LocationAt(filePath, text, 1, 1), "the document has no root element")
            );
            return null;
        }

        if (root.Name.LocalName != "View")
        {
            ctx.ReportDiagnostic(Diagnostic.Create(UnknownElement, LocationOf(filePath, text, root), root.Name.LocalName));
            return null;
        }

        var vmTypeName = root.Attribute("ViewModel")?.Value;
        if (vmTypeName is null)
        {
            ctx.ReportDiagnostic(
                Diagnostic.Create(MissingRequiredAttribute, LocationOf(filePath, text, root), "View", "ViewModel")
            );
            return null;
        }

        var vmSymbol = compilation.GetTypeByMetadataName(vmTypeName);
        if (vmSymbol is null)
        {
            ctx.ReportDiagnostic(Diagnostic.Create(ViewModelNotFound, LocationOf(filePath, text, root), vmTypeName));
            return null;
        }

        var screenBase = compilation.GetTypeByMetadataName("Darkraise.Mvvm.DarkraiseScreen");
        var derives = false;
        for (var t = vmSymbol.BaseType; t is not null; t = t.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(t, screenBase))
            {
                derives = true;
                break;
            }
        }

        if (!derives)
        {
            ctx.ReportDiagnostic(Diagnostic.Create(ViewModelNotDarkraiseScreen, LocationOf(filePath, text, root), vmTypeName));
            return null;
        }

        var viewName = ToIdentifier(Path.GetFileNameWithoutExtension(filePath));
        var firstChild = root.Elements().FirstOrDefault();
        if (firstChild is null)
        {
            ctx.ReportDiagnostic(Diagnostic.Create(EmptyView, LocationOf(filePath, text, root), viewName));
            return null;
        }

        var commandSymbol = compilation.GetTypeByMetadataName("System.Windows.Input.ICommand");
        var state = new EmitState(ctx, filePath, text, commandSymbol);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine($"public partial class {viewName} : Darkraise.Win32UI.Mvvm.ViewBase<{vmTypeName}>");
        sb.AppendLine("{");
        sb.AppendLine($"    protected override Darkraise.Win32UI.Controls.Control BuildView({vmTypeName} vm)");
        sb.AppendLine("    {");

        var counter = 0;
        var guardCounter = 0;
        EmitElement(state, sb, firstChild, "vm", vmSymbol, ref counter, ref guardCounter, out var rootLocal);
        sb.AppendLine($"        return {rootLocal};");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        return state.HasErrors ? null : sb.ToString();
    }

    private sealed class EmitState(
        SourceProductionContext context,
        string filePath,
        SourceText text,
        INamedTypeSymbol? commandSymbol
    )
    {
        public bool HasErrors { get; private set; }

        public INamedTypeSymbol? CommandSymbol { get; } = commandSymbol;

        public void Report(DiagnosticDescriptor descriptor, XElement element, params object[] messageArgs)
        {
            context.ReportDiagnostic(Diagnostic.Create(descriptor, LocationOf(filePath, text, element), messageArgs));
            HasErrors = true;
        }

        public void Report(DiagnosticDescriptor descriptor, XElement element, XAttribute attribute, params object[] messageArgs)
        {
            context.ReportDiagnostic(Diagnostic.Create(descriptor, LocationOf(filePath, text, attribute), messageArgs));
            HasErrors = true;
        }
    }

    private static Location LocationOf(string filePath, SourceText text, XElement element)
    {
        var lineInfo = (IXmlLineInfo)element;
        return lineInfo.HasLineInfo() ? LocationAt(filePath, text, lineInfo.LineNumber, lineInfo.LinePosition) : Location.None;
    }

    private static Location LocationOf(string filePath, SourceText text, XAttribute attribute)
    {
        var lineInfo = (IXmlLineInfo)attribute;
        return lineInfo.HasLineInfo() ? LocationAt(filePath, text, lineInfo.LineNumber, lineInfo.LinePosition) : Location.None;
    }

    private static Location LocationAt(string filePath, SourceText text, int line, int column)
    {
        var position = new LinePosition(Math.Max(line - 1, 0), Math.Max(column - 1, 0));
        var span =
            position.Line < text.Lines.Count
                ? new TextSpan(Math.Min(text.Lines[position.Line].Start + position.Character, text.Length), 0)
                : default;
        return Location.Create(filePath, span, new LinePositionSpan(position, position));
    }

    private static bool IsBindExpression(string value) =>
        value.StartsWith("{", StringComparison.Ordinal) && !value.StartsWith("{}", StringComparison.Ordinal);

    /// <summary>
    /// Extracts the extension name from a <c>{Name ...}</c> markup-extension-shaped value (mirrors the regex
    /// <c>^\{(\w+)</c>), or <see langword="null"/> if <paramref name="value"/> isn't shaped like one.
    /// </summary>
    private static string? GetExtensionName(string value)
    {
        if (value.Length < 2 || value[0] != '{')
            return null;
        var i = 1;
        while (i < value.Length && (char.IsLetterOrDigit(value[i]) || value[i] == '_'))
            i++;
        return i > 1 ? value.Substring(1, i - 1) : null;
    }

    /// <summary>Strips a leading <c>{}</c> escape (XAML convention for a literal value starting with a brace).</summary>
    private static string StripEscape(string value) =>
        value.StartsWith("{}", StringComparison.Ordinal) ? value.Substring(2) : value;

    private static void EmitElement(
        EmitState state,
        StringBuilder sb,
        XElement element,
        string vmVar,
        INamedTypeSymbol vmSymbol,
        ref int counter,
        ref int guardCounter,
        out string local
    )
    {
        local = $"__c{counter++}";
        var name = element.Name.LocalName;
        if (name is "DataGrid" or "ImageView")
        {
            // Real runtime draml elements, deliberately kept out of the compiled schema.
            state.Report(RuntimeOnlyFeature, element, name);
            return;
        }
        if (!DramlEmitSchema.Elements.TryGetValue(name, out var spec))
        {
            state.Report(UnknownElement, element, name);
            return;
        }

        sb.AppendLine($"        var {local} = new {spec.TypeName}();");

        foreach (var attribute in element.Attributes())
        {
            var attrName = attribute.Name.LocalName;
            if (attribute.IsNamespaceDeclaration || attrName.IndexOf('.') >= 0)
                continue; // dotted = attached, handled when the parent adds this child
            if (attrName == "ItemsSource")
            {
                state.Report(RuntimeOnlyFeature, element, attribute, "ItemsSource");
                continue;
            }
            if (attrName is "Name" or "Command" or "CommandParameter")
                continue; // Name has no compiled meaning; Command/CommandParameter are wired by EmitCommand below
            if (IsBindExpression(attribute.Value))
                continue; // EmitBindings (below) consumes {Bind ...} and rejects other extensions as DRUI008
            var value = StripEscape(attribute.Value); // "{}" escapes a leading brace for a literal value
            if (name == "GridPanel" && attrName is "Rows" or "Columns")
            {
                EmitGridDefinitions(state, sb, element, attribute, value, local);
                continue;
            }
            if (TryEmitCommonAttribute(state, sb, element, attribute, value, local))
                continue;
            if (!spec.Attrs.TryGetValue(attrName, out var attr))
            {
                state.Report(UnknownAttribute, element, attribute, attrName, name);
                continue;
            }
            EmitTypedAssignment(state, sb, element, attribute, value, local, name, attr);
        }

        EmitBindings(state, sb, element, spec, local, vmVar, vmSymbol, ref guardCounter);
        EmitCommand(state, sb, element, local, vmVar, vmSymbol);

        foreach (var child in element.Elements())
        {
            var childName = child.Name.LocalName;
            if (childName == "ItemTemplate")
            {
                state.Report(RuntimeOnlyFeature, child, "ItemTemplate");
                continue;
            }
            if (name == "SegmentedControl" && childName == "Segment")
            {
                EmitSegment(state, sb, local, child);
                continue;
            }
            if (name == "TabControl" && childName == "Tab")
            {
                EmitTab(state, sb, local, child, vmVar, vmSymbol, ref counter, ref guardCounter);
                continue;
            }
            if (name == "AvatarGroup" && childName == "Avatar")
            {
                EmitGroupAvatar(state, sb, local, child);
                continue;
            }
            if (name == "StatusBar" && childName == "Cells")
            {
                EmitStatusBarCells(state, sb, local, child, vmVar, vmSymbol, ref counter, ref guardCounter);
                continue;
            }
            if (!spec.Container)
            {
                state.Report(UnknownElement, child, childName);
                continue;
            }
            EmitElement(state, sb, child, vmVar, vmSymbol, ref counter, ref guardCounter, out var childLocal);
            sb.AppendLine($"        {local}.Add({childLocal});");
            EmitAttached(state, sb, name, local, childLocal, child);
        }
    }

    /// <summary>
    /// Emits INPC-backed bindings for every <c>{Bind X}</c> attribute value on <paramref name="element"/>.
    /// One-way always re-pushes on <c>PropertyChanged</c>; two-way additionally wires the control's
    /// <see cref="AttrSpec.TwoWayEvent"/> back into the vm property, guarded against re-entrant loops.
    /// </summary>
    private static void EmitBindings(
        EmitState state,
        StringBuilder sb,
        XElement element,
        ElementSpec spec,
        string local,
        string vmVar,
        INamedTypeSymbol vmSymbol,
        ref int guardCounter
    )
    {
        var elementName = element.Name.LocalName;
        foreach (var attribute in element.Attributes())
        {
            var attrName = attribute.Name.LocalName;
            if (attribute.IsNamespaceDeclaration || attrName.IndexOf('.') >= 0)
                continue; // attached — not a bindable element attribute
            if (attrName is "Name" or "Command" or "CommandParameter" or "ItemsSource")
                continue; // Command wiring is handled by EmitCommand; ItemsSource is already reported by the caller
            if (!IsBindExpression(attribute.Value))
                continue; // literal value

            if (!TryParseBindPath(attribute.Value, out var path))
            {
                var extensionName = GetExtensionName(attribute.Value);
                if (extensionName is not null && extensionName != "Bind")
                    state.Report(RuntimeOnlyFeature, element, attribute, extensionName);
                continue;
            }

            var isCommonBindable = attrName is "Visible" or "Enabled" or "Width" or "Height";
            AttrSpec? schemaAttr = null;
            var eligible = isCommonBindable || (spec.Attrs.TryGetValue(attrName, out schemaAttr) && schemaAttr.Bindable);
            if (!eligible || path == ".")
            {
                state.Report(BindNotSupported, element, attribute, attrName, elementName);
                continue;
            }

            var property = FindBindableProperty(vmSymbol, path);
            if (property is null)
            {
                state.Report(PropertyNotFound, element, attribute, vmSymbol.Name, path);
                continue;
            }

            var targetProperty = isCommonBindable ? attrName : schemaAttr!.Property;
            var twoWayEvent = isCommonBindable ? null : schemaAttr!.TwoWayEvent;
            var twoWay = twoWayEvent is not null && HasAccessibleSetter(property);

            var g = guardCounter++;
            var pathLiteral = SymbolDisplay.FormatLiteral(path, quote: true);
            sb.AppendLine($"        {local}.{targetProperty} = {vmVar}.{path};");
            sb.AppendLine("        {");
            sb.AppendLine($"            var __g{g} = false;");
            sb.AppendLine($"            void __h{g}(object? __s, System.ComponentModel.PropertyChangedEventArgs __e)");
            sb.AppendLine("            {");
            sb.AppendLine($"                if (__e.PropertyName == {pathLiteral} && !__g{g})");
            sb.AppendLine(
                $"                    Darkraise.Win32UI.Draml.DramlRuntime.Marshal(() => {{ __g{g} = true; try {{ {local}.{targetProperty} = {vmVar}.{path}; }} finally {{ __g{g} = false; }} }});"
            );
            sb.AppendLine("            }");
            sb.AppendLine($"            {vmVar}.PropertyChanged += __h{g};");
            sb.AppendLine(
                $"            Darkraise.Win32UI.Draml.DramlRuntime.Track({local}, new Darkraise.Win32UI.Draml.DramlRuntime.Subscription(() => {vmVar}.PropertyChanged -= __h{g}));"
            );
            if (twoWay && schemaAttr!.TwoWayReadsControlProperty)
                sb.AppendLine(
                    $"            {local}.{twoWayEvent} += () => {{ if (!__g{g}) {{ __g{g} = true; try {{ {vmVar}.{path} = {local}.{targetProperty}; }} finally {{ __g{g} = false; }} }} }};"
                );
            else if (twoWay)
                sb.AppendLine(
                    $"            {local}.{twoWayEvent} += __v => {{ if (!__g{g}) {{ __g{g} = true; try {{ {vmVar}.{path} = __v; }} finally {{ __g{g} = false; }} }} }};"
                );
            sb.AppendLine("        }");
        }
    }

    /// <summary>
    /// Emits Click/Enabled/CanExecuteChanged wiring for a <c>Command</c> attribute. Mirrors the runtime's
    /// <c>DramlBuilder.WireCommandAttributes</c>, which wires unconditionally through the base
    /// <c>Darkraise.Win32UI.Controls.Control</c> Click event and Enabled property rather than through
    /// <c>Button</c>'s own Command/CommandParameter properties — so this applies to every element, not just Button.
    /// </summary>
    private static void EmitCommand(
        EmitState state,
        StringBuilder sb,
        XElement element,
        string local,
        string vmVar,
        INamedTypeSymbol vmSymbol
    )
    {
        var elementName = element.Name.LocalName;
        var commandAttr = element.Attribute("Command");
        var parameterAttr = element.Attribute("CommandParameter");
        if (commandAttr is null)
        {
            if (parameterAttr is not null)
                state.Report(CommandParameterRequiresCommand, element, parameterAttr, elementName);
            return;
        }

        var commandName = commandAttr.Value;
        var commandProperty = FindBindableProperty(vmSymbol, commandName);
        if (commandProperty is null)
        {
            state.Report(PropertyNotFound, element, commandAttr, vmSymbol.Name, commandName);
            return;
        }
        if (!ImplementsICommand(state.CommandSymbol, commandProperty.Type))
        {
            state.Report(CommandPropertyNotICommand, element, commandAttr, vmSymbol.Name, commandName);
            return;
        }

        if (!TryBuildParameterExpression(state, element, parameterAttr, vmVar, vmSymbol, out var parameterExpression))
            return;

        // Keyed by this element's own __c{n} suffix rather than a separate counter, so nested
        // {Bind} guard locals (__g{n}) and this element's command locals never collide.
        var index = local.Substring(3);
        sb.AppendLine("        {");
        sb.AppendLine($"            var __cmd{index} = {vmVar}.{commandName};");
        sb.AppendLine($"            System.Func<object?> __p{index} = () => {parameterExpression};");
        sb.AppendLine(
            $"            {local}.Click += () => {{ if (__cmd{index}.CanExecute(__p{index}())) __cmd{index}.Execute(__p{index}()); }};"
        );
        sb.AppendLine($"            {local}.Enabled = __cmd{index}.CanExecute(__p{index}());");
        sb.AppendLine(
            $"            System.EventHandler __ce{index} = (__s, __e) => {local}.Enabled = __cmd{index}.CanExecute(__p{index}());"
        );
        sb.AppendLine($"            __cmd{index}.CanExecuteChanged += __ce{index};");
        sb.AppendLine(
            $"            Darkraise.Win32UI.Draml.DramlRuntime.Track({local}, new Darkraise.Win32UI.Draml.DramlRuntime.Subscription(() => __cmd{index}.CanExecuteChanged -= __ce{index}));"
        );
        sb.AppendLine("        }");
    }

    private static bool ImplementsICommand(INamedTypeSymbol? commandSymbol, ITypeSymbol propertyType) =>
        commandSymbol is not null
        && (
            SymbolEqualityComparer.Default.Equals(propertyType, commandSymbol)
            || propertyType.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, commandSymbol))
        );

    /// <summary>
    /// Builds the <c>() =&gt; ...</c> body for a <c>CommandParameter</c>: a <c>{Bind X}</c> reads the vm property
    /// live at click/CanExecute time; a <c>{}</c>-escaped or plain value is a string literal; absent means null.
    /// </summary>
    private static bool TryBuildParameterExpression(
        EmitState state,
        XElement element,
        XAttribute? parameterAttr,
        string vmVar,
        INamedTypeSymbol vmSymbol,
        out string expression
    )
    {
        if (parameterAttr is null)
        {
            expression = "null";
            return true;
        }

        var value = parameterAttr.Value;
        if (value.StartsWith("{}", StringComparison.Ordinal))
        {
            expression = SymbolDisplay.FormatLiteral(StripEscape(value), quote: true);
            return true;
        }

        if (IsBindExpression(value))
        {
            if (TryParseBindPath(value, out var path))
            {
                var property = FindBindableProperty(vmSymbol, path);
                if (property is null)
                {
                    state.Report(PropertyNotFound, element, parameterAttr, vmSymbol.Name, path);
                    expression = "";
                    return false;
                }
                expression = $"{vmVar}.{path}";
                return true;
            }

            var extensionName = GetExtensionName(value);
            if (extensionName is not null && extensionName != "Bind")
            {
                state.Report(RuntimeOnlyFeature, element, parameterAttr, extensionName);
                expression = "";
                return false;
            }
        }

        expression = SymbolDisplay.FormatLiteral(value, quote: true);
        return true;
    }

    /// <summary>Parses a <c>{Bind X}</c> markup extension value, returning the raw path text (e.g. <c>"X"</c> or <c>"."</c>).</summary>
    private static bool TryParseBindPath(string value, out string path)
    {
        path = "";
        if (value.Length < 2 || value[0] != '{' || value[value.Length - 1] != '}')
            return false;

        var inner = value.Substring(1, value.Length - 2).Trim();
        if (!inner.StartsWith("Bind", StringComparison.Ordinal))
            return false;

        var rest = inner.Substring(4);
        if (rest.Length > 0 && !char.IsWhiteSpace(rest[0]))
            return false; // reject e.g. "{Bindable X}" matching only on the "Bind" prefix

        path = rest.Trim();
        return true;
    }

    /// <summary>Walks <paramref name="vmSymbol"/> and its base types for an accessible, readable instance property.</summary>
    private static IPropertySymbol? FindBindableProperty(INamedTypeSymbol vmSymbol, string name)
    {
        for (var type = (INamedTypeSymbol?)vmSymbol; type is not null; type = type.BaseType)
        {
            foreach (var member in type.GetMembers(name))
            {
                if (member is not IPropertySymbol property || property.IsStatic || property.Parameters.Length > 0)
                    continue;
                if (property.GetMethod is null || !IsAccessibleMember(property.DeclaredAccessibility))
                    continue;
                return property;
            }
        }
        return null;
    }

    private static bool HasAccessibleSetter(IPropertySymbol property) =>
        // init-only setters are only assignable from an object initializer or the declaring type's own
        // constructor (CS8852), so they can't back a two-way write-back lambda even though SetMethod is non-null.
        property.SetMethod
            is { IsInitOnly: false } set
        && IsAccessibleMember(set.DeclaredAccessibility);

    private static bool IsAccessibleMember(Accessibility accessibility) =>
        accessibility is Accessibility.Public or Accessibility.Internal;

    /// <summary>Attribute names inherited from Control that every element supports regardless of its schema entry.</summary>
    private static bool TryEmitCommonAttribute(
        EmitState state,
        StringBuilder sb,
        XElement element,
        XAttribute attribute,
        string value,
        string local
    )
    {
        var attrName = attribute.Name.LocalName;
        var elementName = element.Name.LocalName;

        switch (attrName)
        {
            case "Width":
            case "Height":
            case "CornerRadius":
                if (!int.TryParse(value, out var intValue))
                {
                    state.Report(InvalidValue, element, attribute, attrName, elementName, $"expected an integer, got '{value}'");
                    return true;
                }
                sb.AppendLine($"        {local}.{attrName} = {intValue};");
                return true;

            case "Visible":
            case "Enabled":
                if (!bool.TryParse(value, out var boolValue))
                {
                    state.Report(InvalidValue, element, attribute, attrName, elementName, $"expected true/false, got '{value}'");
                    return true;
                }
                sb.AppendLine($"        {local}.{attrName} = {(boolValue ? "true" : "false")};");
                return true;

            case "Margin":
            case "Padding":
                if (!TryParseSpacing(value, out var l, out var t, out var r, out var b))
                {
                    state.Report(
                        InvalidValue,
                        element,
                        attribute,
                        attrName,
                        elementName,
                        $"expected 1, 2, or 4 comma-separated integers, got '{value}'"
                    );
                    return true;
                }
                sb.AppendLine($"        {local}.{attrName} = new Darkraise.Win32UI.Layout.{attrName}({l}, {t}, {r}, {b});");
                return true;

            case "BorderColor":
                if (!TryParseColorLiteral(value, out var colorLiteral))
                {
                    state.Report(
                        InvalidValue,
                        element,
                        attribute,
                        attrName,
                        elementName,
                        $"expected a #RGB/#RRGGBB/#AARRGGBB color, got '{value}'"
                    );
                    return true;
                }
                sb.AppendLine($"        {local}.BorderColor = {colorLiteral};");
                return true;

            default:
                return false;
        }
    }

    private static void EmitTypedAssignment(
        EmitState state,
        StringBuilder sb,
        XElement element,
        XAttribute attribute,
        string value,
        string local,
        string elementName,
        AttrSpec attr
    )
    {
        var attrName = attribute.Name.LocalName;

        // Bold is declared as AttrKind.Bool in the schema (so the parity test can confirm the
        // runtime setter exists), but its emitted shape is an int, not a bool — special-cased here.
        if (elementName == "Label" && attrName == "Bold")
        {
            if (!bool.TryParse(value, out var bold))
            {
                state.Report(InvalidValue, element, attribute, attrName, elementName, $"expected true/false, got '{value}'");
                return;
            }
            sb.AppendLine($"        {local}.{attr.Property} = {(bold ? 700 : 400)};");
            return;
        }

        switch (attr.Kind)
        {
            case AttrKind.String:
                sb.AppendLine($"        {local}.{attr.Property} = {SymbolDisplay.FormatLiteral(value, quote: true)};");
                return;

            case AttrKind.Int:
                if (!int.TryParse(value, out var i))
                {
                    state.Report(InvalidValue, element, attribute, attrName, elementName, $"expected an integer, got '{value}'");
                    return;
                }
                sb.AppendLine($"        {local}.{attr.Property} = {i};");
                return;

            case AttrKind.Double:
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                {
                    state.Report(InvalidValue, element, attribute, attrName, elementName, $"expected a number, got '{value}'");
                    return;
                }
                sb.AppendLine($"        {local}.{attr.Property} = {d.ToString(CultureInfo.InvariantCulture)}d;");
                return;

            case AttrKind.Bool:
                if (!bool.TryParse(value, out var boolValue))
                {
                    state.Report(InvalidValue, element, attribute, attrName, elementName, $"expected true/false, got '{value}'");
                    return;
                }
                sb.AppendLine($"        {local}.{attr.Property} = {(boolValue ? "true" : "false")};");
                return;

            case AttrKind.Enum:
                sb.AppendLine($"        {local}.{attr.Property} = {attr.EnumType}.{value};");
                return;

            case AttrKind.Date:
                if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    state.Report(InvalidValue, element, attribute, attrName, elementName, $"expected a date, got '{value}'");
                    return;
                }
                var ctor =
                    date.Hour != 0 || date.Minute != 0 || date.Second != 0
                        ? $"new System.DateTime({date.Year}, {date.Month}, {date.Day}, {date.Hour}, {date.Minute}, {date.Second})"
                        : $"new System.DateTime({date.Year}, {date.Month}, {date.Day})";
                sb.AppendLine($"        {local}.{attr.Property} = {ctor};");
                return;

            case AttrKind.Items:
                foreach (var entry in value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    sb.AppendLine($"        {local}.{attr.Property}.Add({SymbolDisplay.FormatLiteral(entry, quote: true)});");
                return;
        }
    }

    private static void EmitGridDefinitions(
        EmitState state,
        StringBuilder sb,
        XElement element,
        XAttribute attribute,
        string value,
        string local
    )
    {
        var method = attribute.Name.LocalName == "Rows" ? "AddRow" : "AddColumn";
        foreach (var rawPart in value.Split(new[] { ',' }, StringSplitOptions.None))
        {
            var part = rawPart.Trim();
            var definition = ParseGridDefinitionLiteral(part);
            if (definition is null)
            {
                state.Report(
                    InvalidValue,
                    element,
                    attribute,
                    attribute.Name.LocalName,
                    element.Name.LocalName,
                    $"expected Auto, *, N*, or a pixel size, got '{part}'"
                );
                continue;
            }
            sb.AppendLine($"        {local}.{method}({definition});");
        }
    }

    private static string? ParseGridDefinitionLiteral(string part)
    {
        if (part == "Auto")
            return "Darkraise.Win32UI.Layout.GridDefinition.Auto";
        if (part == "*")
            return "Darkraise.Win32UI.Layout.GridDefinition.Star()";
        if (part.EndsWith("*", StringComparison.Ordinal))
        {
            var weightText = part.Substring(0, part.Length - 1);
            return float.TryParse(weightText, NumberStyles.Float, CultureInfo.InvariantCulture, out var weight)
                ? $"Darkraise.Win32UI.Layout.GridDefinition.Star({FormatFloat(weight)})"
                : null;
        }
        return float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var pixels)
            ? $"Darkraise.Win32UI.Layout.GridDefinition.Pixel({FormatFloat(pixels)})"
            : null;
    }

    private static string FormatFloat(float value) => value.ToString(CultureInfo.InvariantCulture) + "f";

    private static void EmitAttached(
        EmitState state,
        StringBuilder sb,
        string parentName,
        string parentLocal,
        string childLocal,
        XElement child
    )
    {
        Dictionary<string, XAttribute>? values = null;
        foreach (var attribute in child.Attributes())
        {
            var attrName = attribute.Name.LocalName;
            var dot = attrName.IndexOf('.');
            if (attribute.IsNamespaceDeclaration || dot < 0)
                continue;

            var owner = attrName.Substring(0, dot);
            var suffix = attrName.Substring(dot + 1);
            if (owner != parentName || !AttachedNames.TryGetValue(parentName, out var known) || Array.IndexOf(known, suffix) < 0)
            {
                state.Report(UnknownAttribute, child, attribute, attrName, child.Name.LocalName);
                continue;
            }

            (values ??= new Dictionary<string, XAttribute>(StringComparer.Ordinal))[suffix] = attribute;
        }

        if (values is null)
            return;

        switch (parentName)
        {
            case "GridPanel":
                var row = ReadAttachedInt(state, child, values, "Row", 0);
                var column = ReadAttachedInt(state, child, values, "Column", 0);
                var rowSpan = ReadAttachedInt(state, child, values, "RowSpan", 1);
                var columnSpan = ReadAttachedInt(state, child, values, "ColumnSpan", 1);
                sb.AppendLine($"        {parentLocal}.SetCell({childLocal}, {row}, {column}, {rowSpan}, {columnSpan});");
                break;

            case "DockPanel":
                if (values.TryGetValue("Dock", out var dockAttr))
                    sb.AppendLine(
                        $"        {parentLocal}.SetDock({childLocal}, Darkraise.Win32UI.Layout.DockPosition.{dockAttr.Value});"
                    );
                break;
        }
    }

    private static int ReadAttachedInt(
        EmitState state,
        XElement child,
        Dictionary<string, XAttribute> values,
        string key,
        int fallback
    )
    {
        if (!values.TryGetValue(key, out var attribute))
            return fallback;
        if (int.TryParse(attribute.Value, out var value))
            return value;
        state.Report(InvalidValue, child, attribute, key, child.Name.LocalName, $"expected an integer, got '{attribute.Value}'");
        return fallback;
    }

    private static void EmitSegment(EmitState state, StringBuilder sb, string parentLocal, XElement child)
    {
        var textAttr = child.Attribute("Text");
        if (textAttr is null)
        {
            state.Report(MissingRequiredAttribute, child, "Segment", "Text");
            return;
        }

        var hasError = false;
        foreach (var attribute in child.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
                continue;
            var attrName = attribute.Name.LocalName;
            if (attrName is not ("Text" or "Icon"))
            {
                state.Report(UnknownAttribute, child, attribute, attrName, "Segment");
                continue;
            }
            if (!IsBindExpression(attribute.Value))
                continue;
            if (TryParseBindPath(attribute.Value, out _))
            {
                state.Report(BindNotSupported, child, attribute, attrName, "Segment");
                hasError = true;
            }
            else if (GetExtensionName(attribute.Value) is { } extensionName && extensionName != "Bind")
            {
                state.Report(RuntimeOnlyFeature, child, attribute, extensionName);
                hasError = true;
            }
        }
        if (hasError)
            return;

        var textLiteral = SymbolDisplay.FormatLiteral(StripEscape(textAttr.Value), quote: true);
        var iconAttr = child.Attribute("Icon");
        sb.AppendLine(
            iconAttr is null
                ? $"        {parentLocal}.AddItem({textLiteral});"
                : $"        {parentLocal}.AddItem({textLiteral}, Darkraise.Win32UI.Controls.IconKind.{iconAttr.Value});"
        );
    }

    private static void EmitTab(
        EmitState state,
        StringBuilder sb,
        string parentLocal,
        XElement child,
        string vmVar,
        INamedTypeSymbol vmSymbol,
        ref int counter,
        ref int guardCounter
    )
    {
        var headerAttr = child.Attribute("Header");
        if (headerAttr is null)
        {
            state.Report(MissingRequiredAttribute, child, "Tab", "Header");
            return;
        }

        var hasError = false;
        foreach (var attribute in child.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
                continue;
            var attrName = attribute.Name.LocalName;
            if (attrName != "Header")
            {
                state.Report(UnknownAttribute, child, attribute, attrName, "Tab");
                continue;
            }
            if (!IsBindExpression(attribute.Value))
                continue;
            if (TryParseBindPath(attribute.Value, out _))
            {
                state.Report(BindNotSupported, child, attribute, attrName, "Tab");
                hasError = true;
            }
            else if (GetExtensionName(attribute.Value) is { } extensionName && extensionName != "Bind")
            {
                state.Report(RuntimeOnlyFeature, child, attribute, extensionName);
                hasError = true;
            }
        }
        if (hasError)
            return;

        var headerLiteral = SymbolDisplay.FormatLiteral(StripEscape(headerAttr.Value), quote: true);
        var contentChildren = child.Elements().ToList();
        if (contentChildren.Count == 0)
        {
            sb.AppendLine($"        {parentLocal}.AddTab(new Darkraise.Win32UI.Controls.Tabs.TabItem({headerLiteral}));");
            return;
        }
        if (contentChildren.Count > 1)
        {
            state.Report(InvalidContent, contentChildren[1], "Tab");
            return;
        }

        EmitElement(state, sb, contentChildren[0], vmVar, vmSymbol, ref counter, ref guardCounter, out var contentLocal);
        sb.AppendLine(
            $"        {parentLocal}.AddTab(new Darkraise.Win32UI.Controls.Tabs.TabItem({headerLiteral}, {contentLocal}));"
        );
    }

    /// <summary>
    /// Emits an <c>AddAvatar</c> call for an <c>&lt;Avatar&gt;</c> nested in an <c>&lt;AvatarGroup&gt;</c>.
    /// The group renders a private slot list rather than <c>Children</c>, so the generic container path would
    /// compile to a disc the group never paints; this mirrors the runtime registry's named child slot, down to
    /// the attribute set (the group owns the size, so <c>Initials</c> is all a slot carries).
    /// </summary>
    private static void EmitGroupAvatar(EmitState state, StringBuilder sb, string parentLocal, XElement child)
    {
        var hasError = false;
        foreach (var attribute in child.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
                continue;
            var attrName = attribute.Name.LocalName;
            if (attrName != "Initials")
            {
                state.Report(UnknownAttribute, child, attribute, attrName, "Avatar");
                continue;
            }
            if (!IsBindExpression(attribute.Value))
                continue;
            if (TryParseBindPath(attribute.Value, out _))
            {
                state.Report(BindNotSupported, child, attribute, attrName, "Avatar");
                hasError = true;
            }
            else if (GetExtensionName(attribute.Value) is { } extensionName && extensionName != "Bind")
            {
                state.Report(RuntimeOnlyFeature, child, attribute, extensionName);
                hasError = true;
            }
        }
        if (hasError)
            return;

        var initialsAttr = child.Attribute("Initials");
        var initials = SymbolDisplay.FormatLiteral(StripEscape(initialsAttr?.Value ?? ""), quote: true);
        sb.AppendLine($"        {parentLocal}.AddAvatar(new Darkraise.Win32UI.Controls.Avatar {{ Initials = {initials} }});");
    }

    /// <summary>
    /// Emits an <c>AddCell</c> call for a <c>&lt;Cells&gt;</c> nested in a <c>&lt;StatusBar&gt;</c>. The bar docks
    /// its cells into a trailing zone of its own rather than exposing <c>Children</c>, so the generic container
    /// path would compile to a control the bar never lays out; this mirrors the runtime registry's named slot,
    /// including its one-control-per-slot rule (wrap several cells in a container).
    /// </summary>
    private static void EmitStatusBarCells(
        EmitState state,
        StringBuilder sb,
        string parentLocal,
        XElement child,
        string vmVar,
        INamedTypeSymbol vmSymbol,
        ref int counter,
        ref int guardCounter
    )
    {
        foreach (var attribute in child.Attributes())
        {
            if (!attribute.IsNamespaceDeclaration)
                state.Report(UnknownAttribute, child, attribute, attribute.Name.LocalName, "Cells");
        }

        var contentChildren = child.Elements().ToList();
        if (contentChildren.Count == 0)
            return;
        if (contentChildren.Count > 1)
        {
            state.Report(InvalidContent, contentChildren[1], "Cells");
            return;
        }

        EmitElement(state, sb, contentChildren[0], vmVar, vmSymbol, ref counter, ref guardCounter, out var cellLocal);
        sb.AppendLine($"        {parentLocal}.AddCell({cellLocal});");
    }

    /// <summary>1/2/4-number shorthand: 1 = all sides, 2 = (horizontal, vertical), 4 = (left, top, right, bottom).</summary>
    private static bool TryParseSpacing(string value, out int left, out int top, out int right, out int bottom)
    {
        left = top = right = bottom = 0;
        var parts = value.Split(new[] { ',' }, StringSplitOptions.None);
        var numbers = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i].Trim(), out numbers[i]))
                return false;
        }

        switch (numbers.Length)
        {
            case 1:
                left = top = right = bottom = numbers[0];
                return true;
            case 2:
                left = numbers[0];
                top = numbers[1];
                right = numbers[0];
                bottom = numbers[1];
                return true;
            case 4:
                left = numbers[0];
                top = numbers[1];
                right = numbers[2];
                bottom = numbers[3];
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Parses <c>#RGB</c>, <c>#RRGGBB</c>, or <c>#AARRGGBB</c> — mirrors
    /// <c>DramlSetter.ParseColor</c> in Darkraise.Win32UI (the generator cannot reference that
    /// assembly, so the algorithm is duplicated here using Substring instead of Span, since
    /// netstandard2.0 has no built-in Span support).
    /// </summary>
    private static bool TryParseColorLiteral(string value, out string literal)
    {
        literal = "";
        switch (value.Length)
        {
            case 4 when value[0] == '#':
                if (!TryHex(value, 1, 1, out var r4) || !TryHex(value, 2, 1, out var g4) || !TryHex(value, 3, 1, out var b4))
                    return false;
                literal = $"new Darkraise.Win32UI.Graphics.Color({r4}, {g4}, {b4})";
                return true;

            case 7 when value[0] == '#':
                if (!TryHex(value, 1, 2, out var r7) || !TryHex(value, 3, 2, out var g7) || !TryHex(value, 5, 2, out var b7))
                    return false;
                literal = $"new Darkraise.Win32UI.Graphics.Color({r7}, {g7}, {b7})";
                return true;

            case 9 when value[0] == '#':
                if (
                    !TryHex(value, 3, 2, out var r9)
                    || !TryHex(value, 5, 2, out var g9)
                    || !TryHex(value, 7, 2, out var b9)
                    || !TryHex(value, 1, 2, out var a9)
                )
                    return false;
                literal =
                    a9 == 255
                        ? $"new Darkraise.Win32UI.Graphics.Color({r9}, {g9}, {b9})"
                        : $"new Darkraise.Win32UI.Graphics.Color({r9}, {g9}, {b9}, {a9})";
                return true;

            default:
                return false;
        }

        static bool TryHex(string s, int index, int length, out byte result)
        {
            if (!byte.TryParse(s.Substring(index, length), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result))
                return false;
            if (length == 1)
                result = (byte)(result * 17);
            return true;
        }
    }

    /// <summary>
    /// Turns a file name into a valid C# identifier. A .drui file named with a dash, a space or
    /// a leading digit otherwise produced a class declaration that does not compile, and the
    /// error surfaced in generated code the author never wrote.
    /// </summary>
    private static string ToIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name))
            return "GeneratedView";

        var builder = new StringBuilder(name.Length + 1);

        foreach (var c in name)
            builder.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');

        if (!char.IsLetter(builder[0]) && builder[0] != '_')
            builder.Insert(0, '_');

        return builder.ToString();
    }
}
