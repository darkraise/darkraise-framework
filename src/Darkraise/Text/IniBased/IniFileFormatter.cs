using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Darkraise.Text.IniBased;

public class IniFileFormatter(IniScheme iniScheme = null)
{
    protected IniScheme IniScheme { get; private set; } = iniScheme;

    public string Format(IniFile iniFile)
    {
        if (iniFile == null)
        {
            return string.Empty;
        }

        IniScheme ??= iniFile.Scheme;
        var builder = new StringBuilder();
        WriteProperties(iniFile.GlobalProperties, builder);
        WriteSections(iniFile.Sections, builder);
        WriteComments(iniFile.Comments, builder);

        return builder.ToString();
    }

    protected virtual void WriteBlankLines(int count, StringBuilder builder)
    {
        if (!IniScheme.AllowBlankLines)
        {
            return;
        }

        for (; count > 0; count--)
        {
             builder.AppendLine();
        }
    }

    protected virtual void WriteComment(string comment, StringBuilder builder, int indentLevel = 0)
    {
        ArgumentNullException.ThrowIfNull(builder);

        WriteIndentation(indentLevel, builder);
         builder.AppendLine(string.IsNullOrEmpty(comment) ? "" : $" {IniScheme.Comment} {comment}");
    }

    protected virtual void WriteComments(List<IniComment> comments, StringBuilder builder, int indentLevel = 0)
    {
        if (comments == null)
        {
            return;
        }

        comments.ForEach(c =>
        {
            WriteBlankLines(c.NumberOfBlankLines, builder);
            WriteIndentation(indentLevel, builder);
            WriteComment(c.Value, builder);
        });
    }

    protected virtual void WriteProperty(IniProperty iniProperty, StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(iniProperty);

        ArgumentNullException.ThrowIfNull(builder);

        WriteComments(iniProperty.Comments, builder, 1);
        WriteBlankLines(iniProperty.NumberOfBlankLines, builder);
        if (iniProperty.Parent != null)
        {
            WriteIndentation(1, builder);
        }

         builder.Append($"{iniProperty.Key} {IniScheme.PropertyAssignment} {iniProperty.Value}");
        WriteComment(iniProperty.InlineComment, builder);
    }

    protected virtual void WriteProperties(IniPropertyCollection properties, StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(properties);

        properties.ForEach(p => WriteProperty(p, builder));
    }

    protected virtual void WriteSection(IniSection section, StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(section);

        ArgumentNullException.ThrowIfNull(builder);

        WriteComments(section.Comments, builder);
        WriteBlankLines(section.NumberOfBlankLines, builder);
         builder.Append($"{IniScheme.SectionBegin}{section.SectionName}");
        if (!string.IsNullOrEmpty(section.SectionValue))
        {
             builder.Append($" \"{section.SectionValue}\"");
        }

         builder.Append(IniScheme.SectionEnd);
        WriteComment(section.InlineComment, builder);
        WriteProperties(section.Properties, builder);
    }

    protected virtual void WriteSections(IniSectionCollection sections, StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(sections);

        foreach (var section in sections)
        {
            WriteSection(section, builder);
        }
    }

    protected virtual void WriteIndentation(int level, StringBuilder builder)
    {
        if (!IniScheme.WriteIndentation)
        {
            return;
        }

         builder.Append(
            string.Concat(
                Enumerable.Range(1, level * IniScheme.IndentationMultiply).Select(i => IniScheme.IndentationCharacter)
            )
        );
    }

    public static string Serialize(IniFile iniFile)
    {
        var formatter = new IniFileFormatter(iniFile.Scheme);
        return formatter.Format(iniFile);
    }
}
