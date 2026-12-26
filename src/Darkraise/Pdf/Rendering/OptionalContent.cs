// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_occontext.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>Which parts of a file's pages are shown on a screen, as the file sets it.</summary>
/// <param name="file">The file.</param>
/// <param name="work">What finding out counts for.</param>
internal sealed class OptionalContent(PdfFile file, PdfWork work)
{
    private const int MaxDepth = 32;

    private readonly PdfDictionary? _properties = file.Root.GetDictionary("OCProperties");
    private readonly Dictionary<PdfObject, bool> _known = [];
    private int _depth;

    internal bool IsShown(ContentMark? mark)
    {
        for (; mark is not null; mark = mark.Around)
        {
            if (!IsShown(mark.OptionalContent))
                return false;
        }

        return true;
    }

    /// <summary>Whether what belongs to a layer, or to several, is shown.</summary>
    internal bool IsShown(PdfDictionary? layers)
    {
        if (layers is null)
            return true;
        return Find(
            layers,
            true,
            () => layers.GetName("Type") is null or "OCG" ? IsLayerShown(layers) : IsMembershipShown(layers)
        );
    }

    // Finds out once about each layer and expression. One that depends on itself, or lies too deep, has the usual answer.
    private bool Find(PdfObject source, bool usual, Func<bool> find)
    {
        if (_known.TryGetValue(source, out bool known))
            return known;
        if (_depth == MaxDepth)
            return usual;
        work.Charge(1);
        _known[source] = usual;
        _depth++;
        known = find();
        _depth--;
        return _known[source] = known;
    }

    private static string? GetText(PdfObject value) =>
        value switch
        {
            PdfName name => name.Value,
            PdfString text => System.Text.Encoding.Latin1.GetString(text.Bytes),
            _ => null,
        };

    // Whether a layer or a set of layers is for looking at, not only for designing.
    private static bool IsForView(PdfDictionary dictionary, bool otherwise) =>
        dictionary["Intent"] switch
        {
            PdfNull => otherwise,
            PdfArray several => several.Items.Any(item => GetText(item.Resolved) is "All" or "View"),
            var one => GetText(one) is "All" or "View",
        };

    private static bool Holds(PdfArray? layers, PdfDictionary layer) =>
        layers?.Items.Any(item => ReferenceEquals(item.Resolved, layer)) == true;

    private bool IsLayerShown(PdfDictionary layer)
    {
        if (!IsForView(layer, true))
            return true;
        if (layer.GetDictionary("Usage")?.GetDictionary("View")?["ViewState"] is { } state and not PdfNull)
            return GetText(state) != "OFF";
        if (_properties is null || !Holds(_properties.GetArray("OCGs"), layer))
            return true;
        PdfDictionary? settings =
            _properties.GetArray("Configs") is { } several
            && several
                .Items.Select((_, i) => several.GetDictionary(i))
                .FirstOrDefault(one => one is not null && IsForView(one, false))
                is { } found
                ? found
                : _properties.GetDictionary("D");
        if (settings is null)
            return true;
        bool isShown = GetText(settings["BaseState"]) != "OFF";
        if (Holds(settings.GetArray("ON"), layer))
            isShown = true;
        if (Holds(settings.GetArray("OFF"), layer))
            isShown = false;
        return isShown;
    }

    private bool IsMembershipShown(PdfDictionary membership)
    {
        if (membership.GetArray("VE") is { } expression)
            return Evaluate(expression);
        if (membership["OCGs"] is PdfDictionary only)
            return IsShown(only);
        if (membership["OCGs"] is not PdfArray layers)
            return true;
        string policy = GetText(membership["P"]) ?? "AnyOn";
        bool hasLayer = false;
        for (int i = 0; i < layers.Count; i++)
        {
            if (layers.GetDictionary(i) is not { } layer)
                continue;
            hasLayer = true;
            bool isShown = IsShown(layer);
            if (policy == "AnyOn" && isShown || policy == "AnyOff" && !isShown)
                return true;
            if (policy == "AllOn" && !isShown || policy == "AllOff" && isShown)
                return false;
        }

        return !hasLayer || policy is "AllOn" or "AllOff";
    }

    private bool Evaluate(PdfArray expression) => Find(expression, false, () => EvaluateOnce(expression));

    private bool EvaluateOnce(PdfArray expression)
    {
        work.Charge(expression.Count);
        string? operation = GetText(expression[0]);
        if (operation == "Not")
            return expression[1] is PdfDictionary or PdfArray && !EvaluateOperand(expression[1]);
        if (operation is not ("Or" or "And"))
            return false;
        bool value = operation == "And" && expression.Count > 1;
        for (int i = 1; i < expression.Count; i++)
        {
            if (expression[i] is PdfNull)
                continue;
            bool operand = EvaluateOperand(expression[i]);
            value = operation == "Or" ? value || operand : value && operand;
        }

        return value;
    }

    private bool EvaluateOperand(PdfObject operand) =>
        operand switch
        {
            PdfDictionary layer => IsShown(layer),
            PdfArray expression => Evaluate(expression),
            _ => false,
        };
}
