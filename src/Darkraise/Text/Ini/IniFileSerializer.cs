using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Darkraise.Text.Ini.Core;

namespace Darkraise.Text.Ini;

public class IniFileSerializer(IniScheme? iniScheme = null)
{
    public string Serialize(IniFile iniFile)
    {
        if (iniFile == null)
        {
            return string.Empty;
        }

        var scheme = iniScheme ?? iniFile.Scheme;
        var builder = new StringBuilder();
        WriteProperties(builder, iniFile.Properties, scheme);
        WriteSections(builder, iniFile.Sections, scheme);
        WriteComments(builder, iniFile.Comments, 0, scheme);

        return builder.ToString();
    }

    private static void WriteBlankLines(StringBuilder builder, int count, IniScheme scheme)
    {
        if (!scheme.AllowBlankLines)
        {
            return;
        }

        for (; count > 0; count--)
        {
            builder.AppendLine();
        }
    }

    private static void WriteComment(StringBuilder builder, string? comment, bool inline, IniScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (string.IsNullOrEmpty(comment))
        {
            builder.AppendLine();
            return;
        }

        if (inline)
            builder.AppendLine(CultureInfo.InvariantCulture, $" {scheme.Comment} {comment}");
        else
            builder.AppendLine(CultureInfo.InvariantCulture, $"{scheme.Comment} {comment}");
    }

    private static void WriteComments(StringBuilder builder, List<IniComment> comments, int indentLevel, IniScheme scheme)
    {
        if (comments == null)
        {
            return;
        }

        comments.ForEach(c =>
        {
            WriteBlankLines(builder, c.NumberOfBlankLines, scheme);
            WriteIndentation(builder, indentLevel, scheme);
            WriteComment(builder, c.Value, false, scheme);
        });
    }

    private static void WriteProperty(StringBuilder builder, IniProperty iniProperty, IniScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(iniProperty);

        ArgumentNullException.ThrowIfNull(builder);

        WriteComments(builder, iniProperty.Comments, 1, scheme);
        WriteBlankLines(builder, iniProperty.NumberOfBlankLines, scheme);
        if (iniProperty.Parent != null)
        {
            WriteIndentation(builder, 1, scheme);
        }

        builder.Append(CultureInfo.InvariantCulture, $"{iniProperty.Key} {scheme.PropertyAssignment} {iniProperty.Value}");
        WriteComment(builder, iniProperty.InlineComment, true, scheme);
    }

    private static void WriteProperties(StringBuilder builder, IniPropertyCollection properties, IniScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(properties);

        properties.ForEach(p => WriteProperty(builder, p, scheme));
    }

    private static void WriteSection(StringBuilder builder, IniSection section, IniScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(section);

        ArgumentNullException.ThrowIfNull(builder);

        WriteComments(builder, section.Comments, 0, scheme);
        WriteBlankLines(builder, section.NumberOfBlankLines, scheme);
        builder.Append(CultureInfo.InvariantCulture, $"{scheme.SectionBegin}{section.SectionName}");
        if (!string.IsNullOrEmpty(section.SectionValue))
        {
            builder.Append(CultureInfo.InvariantCulture, $" \"{section.SectionValue}\"");
        }

        builder.Append(scheme.SectionEnd);
        WriteComment(builder, section.InlineComment, true, scheme);
        WriteProperties(builder, section.Properties, scheme);
    }

    private static void WriteSections(StringBuilder builder, IniSectionCollection sections, IniScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(sections);

        foreach (var section in sections)
        {
            WriteSection(builder, section, scheme);
        }
    }

    private static void WriteIndentation(StringBuilder builder, int level, IniScheme scheme)
    {
        if (!scheme.WriteIndentation)
        {
            return;
        }

        builder.Append(
            string.Concat(Enumerable.Range(1, level * scheme.IndentationMultiply).Select(i => scheme.IndentationCharacter))
        );
    }
}
