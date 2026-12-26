// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_occontext.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>Which parts of a file's pages are shown on a screen, as the file sets it.</summary>
internal sealed class OptionalContent(PdfFile file)
{
    private const int MaxDepth = 32;

    private readonly PdfDictionary? _properties = file.Root.GetDictionary("OCProperties");
    private readonly Dictionary<PdfDictionary, bool> _known = [];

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
        if (!_known.TryGetValue(layers, out bool isShown))
        {
            isShown = layers.GetName("Type") is null or "OCG" ? IsLayerShown(layers) : IsMembershipShown(layers);
            _known[layers] = isShown;
        }

        return isShown;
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
            return Evaluate(expression, 0);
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

    private bool Evaluate(PdfArray expression, int depth)
    {
        if (depth > MaxDepth)
            return false;
        string? operation = GetText(expression[0]);
        if (operation == "Not")
            return expression[1] is PdfDictionary or PdfArray && !EvaluateOperand(expression[1], depth);
        if (operation is not ("Or" or "And"))
            return false;
        bool value = operation == "And" && expression.Count > 1;
        for (int i = 1; i < expression.Count; i++)
        {
            if (expression[i] is PdfNull)
                continue;
            bool operand = EvaluateOperand(expression[i], depth);
            value = operation == "Or" ? value || operand : value && operand;
        }

        return value;
    }

    private bool EvaluateOperand(PdfObject operand, int depth) =>
        operand switch
        {
            PdfDictionary layer => IsShown(layer),
            PdfArray expression => Evaluate(expression, depth + 1),
            _ => false,
        };
}
