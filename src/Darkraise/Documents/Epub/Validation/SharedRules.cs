using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>Identifiers of elements.</summary>
internal static class Identifiers
{
    /// <summary>The elements by their identifiers; every element of an identifier that is there twice is reported.</summary>
    internal static Dictionary<string, XElement> Check(ValidationContext context, string path, XElement root)
    {
        var ids = new Dictionary<string, XElement>(StringComparer.Ordinal);
        var doubles = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement element in root.DescendantsAndSelf())
        {
            if (((string?)element.Attribute("id"))?.Trim() is not { Length: > 0 } id || ids.TryAdd(id, element))
                continue;
            if (doubles.Add(id))
                context.Schema(path, ids[id], $"Duplicate ID \"{id}\"");
            context.Schema(path, element, $"Duplicate ID \"{id}\"");
        }

        return ids;
    }
}

/// <summary>Language tags of BCP 47.</summary>
internal static partial class Languages
{
    internal static void Check(ValidationContext context, string path, XObject at, string tag, bool mayBeEmpty)
    {
        if ((tag.Length != 0 || !mayBeEmpty) && !IsValid(tag))
            context.Error("OPF-092", path, at, $"The language tag '{tag}' is not well-formed.");
    }

    internal static bool IsValid(string tag) => TagPattern().IsMatch(tag);

    /// <summary>Whether text in the language is written from right to left: as its script says, or else as is usual for it.</summary>
    internal static bool IsRightToLeft(string? tag)
    {
        string[] parts = tag?.ToLowerInvariant().Split('-') ?? [];
        string? script = parts
            .Skip(1)
            .TakeWhile(part => part.Length > 1)
            .FirstOrDefault(part => part.Length == 4 && char.IsAsciiLetter(part[0]));
        return script is null
            ? parts
                is ["ar" or "ckb" or "dv" or "fa" or "he" or "iw" or "ji" or "ps" or "sd" or "syr" or "ug" or "ur" or "yi", ..]
            : script is "arab" or "aran" or "hebr" or "syrc" or "thaa" or "nkoo";
    }

    [GeneratedRegex(
        @"^(?:(?:[a-z]{2,3}(?:-[a-z]{3}){0,3}|[a-z]{4,8})(?:-[a-z]{4})?(?:-(?:[a-z]{2}|[0-9]{3}))?(?:-(?:[a-z0-9]{5,8}|[0-9][a-z0-9]{3}))*(?:-[a-wyz0-9](?:-[a-z0-9]{2,8})+)*(?:-x(?:-[a-z0-9]{1,8})+)?|x(?:-[a-z0-9]{1,8})+|i-[a-z]{3,8}|en-GB-oed|sgn-(?:BE-FR|BE-NL|CH-DE)|zh-min(?:-nan)?|art-lojban|cel-gaulish|no-(?:bok|nyn))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex TagPattern();
}

/// <summary>The names of files in the archive.</summary>
internal static class FileNames
{
    private const string Forbidden = "\"*:<>?\\|";

    /// <summary>Checks a name once: with the archive, or with the manifest when there is none.</summary>
    internal static void Check(ValidationContext context, string path, bool isAlone = true)
    {
        if (!isAlone)
            return;
        var wrong = new List<string>();
        bool hasSpace = false,
            isAscii = true;
        foreach (Rune one in path.EnumerateRunes())
        {
            isAscii &= one.IsAscii;
            hasSpace |= Rune.IsWhiteSpace(one);
            if (!IsAllowed(one))
            {
                string text = one.IsAscii && one.Value > 0x20 ? $"U+{one.Value:X4} ({one})" : $"U+{one.Value:X4}";
                if (!wrong.Contains(text))
                    wrong.Add(text);
            }
        }

        if (wrong.Count > 0)
            context.Add(
                new(
                    "PKG-009",
                    EpubSeverity.Error,
                    $"The name has characters that are not allowed: {string.Join(", ", wrong)}.",
                    path
                )
            );
        if (hasSpace)
            context.Add(new("PKG-010", EpubSeverity.Warning, "The name has spaces; it is better without them.", path));
        if (path.Split('/').Any(part => part.EndsWith('.')))
            context.Add(new("PKG-011", EpubSeverity.Error, "A name may not end with a full stop.", path));
        if (!isAscii)
            context.Add(new("PKG-012", EpubSeverity.Usage, "The name has characters other than ASCII.", path));
    }

    /// <summary>Whether a name in an EPUB may have a character.</summary>
    internal static bool IsAllowed(Rune one) =>
        !(
            (one.IsAscii && Forbidden.Contains((char)one.Value, StringComparison.Ordinal))
            || one.Value is < 0x20 or 0x7F or (>= 0x80 and < 0xA0) or (>= 0xE000 and < 0xF900) or (>= 0xFFF0 and <= 0xFFFF)
            || one.Value is (>= 0xFDD0 and <= 0xFDEF) or (>= 0xE0000 and not (>= 0xE0020 and <= 0xE007F))
        );

    /// <summary>A name with its letters and marks composed, as names are compared.</summary>
    internal static string Normalize(string path)
    {
        try
        {
            return path.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // It has something that is no character.
            return path;
        }
    }

    /// <summary>What two names have in common that some systems take for the same.</summary>
    internal static string Fold(string path)
    {
        string text = Normalize(path).ToUpperInvariant().ToLowerInvariant();
        return Normalize(
            text.Replace("ß", "ss", StringComparison.Ordinal)
                .Replace("ς", "σ", StringComparison.Ordinal)
                .Replace("ﬀ", "ff", StringComparison.Ordinal)
                .Replace("ﬁ", "fi", StringComparison.Ordinal)
                .Replace("ﬂ", "fl", StringComparison.Ordinal)
        );
    }

    internal static string ExtensionOf(string path) =>
        path[(path.LastIndexOf('/') + 1)..] is var name && name.LastIndexOf('.') is >= 0 and var dot
            ? name[(dot + 1)..].ToLower(CultureInfo.InvariantCulture)
            : "";
}
