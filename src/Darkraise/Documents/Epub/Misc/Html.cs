using System;
using System.Net;
using System.Text.RegularExpressions;

namespace Darkraise.Documents.Epub;

internal static partial class Html
{
    private static readonly RegexOptions RegexOptions =
        RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace | RegexOptions.ExplicitCapture;
    private static readonly RegexOptions RegexOptionsIgnoreCase = RegexOptions.IgnoreCase | RegexOptions;
    private static readonly RegexOptions RegexOptionsIgnoreCaseSingleLine = RegexOptions.Singleline | RegexOptionsIgnoreCase;
    private static readonly RegexOptions RegexOptionsIgnoreCaseMultiLine = RegexOptions.Multiline | RegexOptionsIgnoreCase;

    public static string GetContentAsPlainText(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            throw new ArgumentNullException(nameof(html));
        }

        html = html.Trim();
        html = NewLineRegex().Replace(html, "");
        var match = Regex.Match(html, @"<body[^>]*>.+</body>", RegexOptionsIgnoreCaseSingleLine);
        return match.Success ? ClearText(match.Value)?.Trim(' ', '\r', '\n') ?? "" : "";
    }

    private static string? ClearText(string? text)
    {
        if (text == null)
        {
            return null;
        }

        var result = ReplaceBlockTagsWithNewLines(text);
        result = RemoveHtmlTags(result);
        result = DecodeHtmlSymbols(result);
        return result;
    }

    private static string? RemoveHtmlTags(string? text)
    {
        return text == null ? null : Regex.Replace(text, @"</?(\w+|\s*!--)[^>]*>", " ", RegexOptions);
    }

    private static string? ReplaceBlockTagsWithNewLines(string? text)
    {
        return text == null
            ? null
            : Regex.Replace(text, @"(?<!^\s*)<(p|div|h1|h2|h3|h4|h5|h6)[^>]*>", "\n", RegexOptionsIgnoreCaseMultiLine);
    }

    private static string? DecodeHtmlSymbols(string? text)
    {
        if (text == null)
        {
            return null;
        }

        var regex = new Regex(
            @"(?<defined>(&nbsp|&quot|&mdash|&ldquo|&rdquo|\&\#8211|\&\#8212|&\#8230|\&\#171|&laquo|&raquo|&amp);?)|(?<other>\&\#\d+;?)",
            RegexOptionsIgnoreCase
        );
        text = Regex.Replace(regex.Replace(text, SpecialSymbolsEvaluator), @"\ {2,}", " ", RegexOptions);
        text = WebUtility.HtmlDecode(text);
        return text;
    }

    private static string SpecialSymbolsEvaluator(Match m)
    {
        return !m.Groups["defined"].Success
            ? " "
            : m.Groups["defined"].Value.ToLowerInvariant() switch
            {
                "&nbsp;" => " ",
                "&nbsp" => " ",
                "&quot;" => "\"",
                "&quot" => "\"",
                "&mdash;" => " ",
                "&mdash" => " ",
                "&ldquo;" => "\"",
                "&ldquo" => "\"",
                "&rdquo;" => "\"",
                "&rdquo" => "\"",
                "&#8211;" => "-",
                "&#8211" => "-",
                "&#8212;" => "-",
                "&#8212" => "-",
                "&#8230" => "...",
                "&#171;" => "\"",
                "&#171" => "\"",
                "&laquo;" => "\"",
                "&laquo" => "\"",
                "&raquo;" => "\"",
                "&raquo" => "\"",
                "&amp;" => "&",
                "&amp" => "&",
                _ => " ",
            };
    }

    [GeneratedRegex(@"\r\n?|\n")]
    private static partial Regex NewLineRegex();
}
