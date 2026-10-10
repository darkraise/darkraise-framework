using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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

    public string Serialize<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T instance)
    {
        if (instance == null)
        {
            return string.Empty;
        }
        var scheme = IniScheme.Default;
        var builder = new StringBuilder();
        var properties = typeof(T).GetProperties();
        foreach (var property in properties)
        {
            var value = property.GetValue(instance);
            if (value is IHasProperties section)
            {
                WriteSection(builder, new IniSection(property.Name) { Properties = section.Properties }, scheme);
                continue;
            }
            var iniProperty = new IniProperty(property.Name, value?.ToString());
            WriteProperty(builder, iniProperty, scheme);
        }
        return builder.ToString();
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2072",
        Justification = "Section target types are obtained from PropertyInfo.PropertyType at runtime and cannot carry "
            + "DynamicallyAccessedMembers annotations. Consumers of this reflection-based INI mapper must preserve their "
            + "configuration model types under trimming."
    )]
    public T Deserialize<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            T
    >(IniFile iniFile)
    {
        var targetType = typeof(T);
        var targetInstance = Activator.CreateInstance(targetType);
        if (targetInstance == null)
        {
            throw new InvalidOperationException($"Cannot create an instance of {targetType.Name}");
        }
        var properties = targetType.GetProperties();
        foreach (var property in properties)
        {
            var section = iniFile.Sections[property.Name];
            if (section != null)
            {
                var value = DeserializeSection(section, property.PropertyType);
                property.SetValue(targetInstance, value);
                continue;
            }

            var propertyValue = iniFile.Properties[property.Name];
            if (propertyValue != null)
            {
                var value = Convert.ChangeType(propertyValue, property.PropertyType, CultureInfo.InvariantCulture);
                property.SetValue(targetInstance, value);
            }
        }

        return (T)targetInstance;
    }

    private static object? DeserializeSection(
        IniSection section,
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            Type targetType
    )
    {
        var targetInstance = Activator.CreateInstance(targetType);
        var properties = targetType.GetProperties();
        foreach (var property in properties)
        {
            var iniProperty = section.Properties.FirstOrDefault(p =>
                p.Key.Equals(property.Name, StringComparison.OrdinalIgnoreCase)
            );
            if (iniProperty != null)
            {
                var value = Convert.ChangeType(iniProperty.Value, property.PropertyType, CultureInfo.InvariantCulture);
                property.SetValue(targetInstance, value);
            }
        }

        return targetInstance;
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
