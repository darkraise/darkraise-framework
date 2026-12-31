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
    private readonly Lazy<PdfDictionary?> _settings = new(() => FindSettings(file.Root.GetDictionary("OCProperties"), work));
    private readonly Dictionary<PdfObject, bool> _known = [];
    private readonly Dictionary<ContentMark, bool> _marks = [];
    private int _depth;

    internal bool IsShown(ContentMark? mark)
    {
        ContentMark? inner = mark?.Layer,
            at = inner;
        bool isShown = true;
        for (; at is not null && isShown; at = at.Around?.Layer)
        {
            if (_marks.TryGetValue(at, out isShown))
                break;
            isShown = IsShown(at.OptionalContent);
        }

        // Many objects may lie in the same marks, so each mark is asked about once.
        for (ContentMark? known = inner; known != at; known = known!.Around?.Layer)
            _marks[known!] = isShown;
        return isShown;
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
    private static bool IsForView(PdfDictionary dictionary, bool otherwise, PdfWork work)
    {
        PdfObject intent = dictionary["Intent"];
        if (intent is PdfNull)
            return otherwise;
        if (intent is not PdfArray several)
            return GetText(intent) is "All" or "View";
        work.Charge(several.Count);
        return several.Items.Any(item => GetText(item.Resolved) is "All" or "View");
    }

    private bool Holds(PdfArray? layers, PdfDictionary layer)
    {
        if (layers is null)
            return false;
        work.Charge(layers.Count);
        return layers.Items.Any(item => ReferenceEquals(item.Resolved, layer));
    }

    // The settings a viewer uses: the first made for one, or else the file's own.
    private static PdfDictionary? FindSettings(PdfDictionary? properties, PdfWork work)
    {
        if (properties?.GetArray("Configs") is { } several)
        {
            work.Charge(several.Count);
            for (int i = 0; i < several.Count; i++)
            {
                if (several.GetDictionary(i) is { } one && IsForView(one, false, work))
                    return one;
            }
        }

        return properties?.GetDictionary("D");
    }

    private bool IsLayerShown(PdfDictionary layer)
    {
        if (!IsForView(layer, true, work))
            return true;
        if (layer.GetDictionary("Usage")?.GetDictionary("View")?["ViewState"] is { } state and not PdfNull)
            return GetText(state) != "OFF";
        if (_properties is null || !Holds(_properties.GetArray("OCGs"), layer) || _settings.Value is not { } settings)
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
        work.Charge(layers.Count);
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
