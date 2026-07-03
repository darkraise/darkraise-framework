using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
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

    public static readonly DiagnosticDescriptor ViewModelNotFound = new(
        id: "DRUI006",
        title: "ViewModel type not found",
        messageFormat: "ViewModel type '{0}' was not found in the compilation",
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

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var markupFiles = context.AdditionalTextsProvider.Where(static file =>
            file.Path.EndsWith(".drui", StringComparison.OrdinalIgnoreCase)
            || file.Path.EndsWith(".draml", StringComparison.OrdinalIgnoreCase)
        );

        context.RegisterSourceOutput(
            markupFiles.Combine(context.CompilationProvider),
            static (ctx, pair) =>
            {
                var (file, compilation) = pair;
                var text = file.GetText(ctx.CancellationToken);
                if (text is null)
                    return;

                var generated = GenerateViewCode(ctx, file.Path, text, compilation);
                if (generated is null)
                    return;

                var fileName = Path.GetFileNameWithoutExtension(file.Path) + ".g.cs";
                ctx.AddSource(fileName, SourceText.From(generated, Encoding.UTF8));
            }
        );
    }

    private static string? GenerateViewCode(
        SourceProductionContext ctx,
        string filePath,
        SourceText text,
        Compilation compilation
    )
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(text.ToString(), LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            ctx.ReportDiagnostic(
                Diagnostic.Create(XmlParseFailure, LocationAt(filePath, text, ex.LineNumber, ex.LinePosition), ex.Message)
            );
            return null;
        }

        var root = doc.Root;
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

        var viewName = Path.GetFileNameWithoutExtension(filePath);
        var firstChild = root.Elements().FirstOrDefault();
        if (firstChild is null)
        {
            ctx.ReportDiagnostic(Diagnostic.Create(EmptyView, LocationOf(filePath, text, root), viewName));
            return null;
        }

        var state = new EmitState(ctx, filePath, text);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("// Auto-generated from .drui file — do not edit manually.");
        sb.AppendLine("using Darkraise.Win32UI.Builder;");
        sb.AppendLine("using Darkraise.Win32UI.Controls;");
        sb.AppendLine("using Darkraise.Win32UI.Layout;");
        sb.AppendLine("using Darkraise.Win32UI.Theming;");
        sb.AppendLine("using Darkraise.Win32UI.Mvvm;");
        sb.AppendLine();
        sb.AppendLine($"public partial class {viewName} : ViewBase<{vmTypeName}>");
        sb.AppendLine("{");
        sb.AppendLine($"    protected override Control BuildView({vmTypeName} vm)");
        sb.AppendLine("    {");
        sb.Append("        return ");
        GenerateElement(state, sb, firstChild, "vm", 2);
        sb.AppendLine(";");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        return state.HasErrors ? null : sb.ToString();
    }

    private sealed class EmitState(SourceProductionContext context, string filePath, SourceText text)
    {
        public bool HasErrors { get; private set; }

        public void Report(DiagnosticDescriptor descriptor, XElement element, params object[] messageArgs)
        {
            context.ReportDiagnostic(Diagnostic.Create(descriptor, LocationOf(filePath, text, element), messageArgs));
            HasErrors = true;
        }
    }

    private static Location LocationOf(string filePath, SourceText text, XElement element)
    {
        var lineInfo = (IXmlLineInfo)element;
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

    private static void GenerateElement(EmitState state, StringBuilder sb, XElement element, string vmVar, int indent)
    {
        var name = element.Name.LocalName;
        var prefix = new string(' ', indent * 4);

        switch (name)
        {
            case "Stack":
                EmitStack(state, sb, element, vmVar, indent, prefix);
                break;

            case "Label":
                EmitLabel(sb, element);
                break;

            case "TextBox":
                EmitTextBox(sb, element, vmVar);
                break;

            case "Button":
                EmitButton(sb, element, vmVar);
                break;

            case "CheckBox":
                EmitCheckBox(sb, element, vmVar);
                break;

            case "Icon":
                EmitIcon(state, sb, element);
                break;

            case "Panel":
                EmitPanel(state, sb, element, vmVar, indent, prefix);
                break;

            case "Divider":
                sb.Append("View.Divider()");
                break;

            case "Spacer":
                var size = element.Attribute("Size")?.Value ?? "0";
                sb.Append($"View.Spacer({size})");
                break;

            default:
                state.Report(UnknownElement, element, name);
                return;
        }

        // Common attributes
        EmitCommonAttributes(sb, element);
    }

    private static void EmitStack(EmitState state, StringBuilder sb, XElement element, string vmVar, int indent, string prefix)
    {
        var orientation = element.Attribute("Orientation")?.Value ?? "Vertical";
        var spacing = element.Attribute("Spacing")?.Value;

        if (spacing is not null)
            sb.Append($"View.Stack(Orientation.{orientation}, {spacing}");
        else
            sb.Append($"View.Stack(Orientation.{orientation}");

        foreach (var child in element.Elements())
        {
            sb.AppendLine(",");
            sb.Append(prefix + "    ");
            GenerateElement(state, sb, child, vmVar, indent + 1);
        }

        sb.Append(")");
    }

    private static void EmitLabel(StringBuilder sb, XElement element)
    {
        var text = element.Attribute("Text")?.Value ?? "";
        sb.Append($"View.Label(\"{EscapeString(text)}\")");

        if (element.Attribute("FontSize") is { } fs)
            sb.Append($".FontSize(FontSize.{fs.Value})");

        var fontWeight = element.Attribute("FontWeight")?.Value;
        if (fontWeight == "Bold")
            sb.Append(".Bold()");
        else if (fontWeight == "Medium")
            sb.Append(".Medium()");

        if (element.Attribute("Muted")?.Value == "true")
            sb.Append(".Muted()");
    }

    private static void EmitTextBox(StringBuilder sb, XElement element, string vmVar)
    {
        sb.Append("View.TextBox()");

        if (element.Attribute("Bind") is { } bind)
            sb.Append($".Bind({vmVar}, v => v.{bind.Value})");
        if (element.Attribute("Placeholder") is { } ph)
            sb.Append($".Placeholder(\"{EscapeString(ph.Value)}\")");
        if (element.Attribute("Password")?.Value == "true")
            sb.Append(".Password()");
    }

    private static void EmitButton(StringBuilder sb, XElement element, string vmVar)
    {
        var btnText = element.Attribute("Text")?.Value ?? "";
        sb.Append($"View.Button(\"{EscapeString(btnText)}\")");

        if (element.Attribute("Variant") is { } v)
            sb.Append($".Variant(ButtonVariant.{v.Value})");
        if (element.Attribute("Command") is { } cmd)
            sb.Append($".Command({vmVar}.{cmd.Value})");
    }

    private static void EmitCheckBox(StringBuilder sb, XElement element, string vmVar)
    {
        var cbText = element.Attribute("Text")?.Value ?? "";
        sb.Append($"View.CheckBox(\"{EscapeString(cbText)}\")");

        if (element.Attribute("Bind") is { } cbBind)
            sb.Append($".Bind({vmVar}, v => v.{cbBind.Value})");
    }

    private static void EmitIcon(EmitState state, StringBuilder sb, XElement element)
    {
        if (element.Attribute("Kind") is not { } kind)
        {
            state.Report(MissingRequiredAttribute, element, "Icon", "Kind");
            return;
        }

        sb.Append($"View.Icon(IconKind.{kind.Value})");

        if (element.Attribute("Size") is { } iconSize)
            sb.Append($".Size({iconSize.Value})");
    }

    private static void EmitPanel(EmitState state, StringBuilder sb, XElement element, string vmVar, int indent, string prefix)
    {
        sb.Append("View.Panel(");

        var first = true;
        foreach (var child in element.Elements())
        {
            if (!first)
            {
                sb.AppendLine(",");
                sb.Append(prefix + "    ");
            }
            GenerateElement(state, sb, child, vmVar, indent + 1);
            first = false;
        }

        sb.Append(")");
    }

    private static void EmitCommonAttributes(StringBuilder sb, XElement element)
    {
        if (element.Attribute("Width") is { } w)
            sb.Append($".Width({w.Value})");
        if (element.Attribute("Height") is { } h)
            sb.Append($".Height({h.Value})");
        if (element.Attribute("Margin") is { } m)
            sb.Append($".Margin({m.Value})");
    }

    private static string EscapeString(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
