using System.Globalization;

namespace Darkraise.Documents.Office.Packaging;

/// <summary>Reads what a file says about itself: the core, the application's and the custom properties.</summary>
internal static class OfficePropertiesReader
{
    internal static OfficeProperties Read(OfficePackage package) =>
        ReadCore(package, ReadApplication(package, new OfficeProperties { Custom = ReadCustom(package) }));

    // Some writers forget to say where they are.
    private static string? PathOf(OfficePackage package, string type, string usual) =>
        package.Relate("", type) ?? (package.Has(usual) ? usual : null);

    private static OfficeProperties ReadCore(OfficePackage package, OfficeProperties read)
    {
        using PartReader? xml = package.OpenXml(PathOf(package, "core-properties", "docProps/core.xml"));
        if (xml is null)
            return read;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            string name = xml.Name;
            if (xml.ReadText().Trim() is not { Length: > 0 } text)
                continue;
            read = name switch
            {
                "title" => read with { Title = text },
                "subject" => read with { Subject = text },
                "creator" => read with { Creator = text },
                "keywords" => read with { Keywords = text },
                "description" => read with { Description = text },
                "category" => read with { Category = text },
                "contentStatus" => read with { Status = text },
                "language" => read with { Language = text },
                "lastModifiedBy" => read with { LastModifiedBy = text },
                "revision" => read with { Revision = text },
                "version" => read with { Version = text },
                "created" => read with { Created = ReadTime(text) },
                "modified" => read with { Modified = ReadTime(text) },
                "lastPrinted" => read with { LastPrinted = ReadTime(text) },
                _ => read,
            };
        }

        return read;
    }

    private static OfficeProperties ReadApplication(OfficePackage package, OfficeProperties read)
    {
        using PartReader? xml = package.OpenXml(PathOf(package, "extended-properties", "docProps/app.xml"));
        if (xml is null)
            return read;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name is not ("Application" or "Company" or "Manager"))
                continue;
            string name = xml.Name;
            if (xml.ReadText().Trim() is not { Length: > 0 } text)
                continue;
            read = name switch
            {
                "Application" => read with { Application = text },
                "Company" => read with { Company = text },
                _ => read with { Manager = text },
            };
        }

        return read;
    }

    private static Dictionary<string, object> ReadCustom(OfficePackage package)
    {
        var custom = new Dictionary<string, object>();
        using PartReader? xml = package.OpenXml(PathOf(package, "custom-properties", "docProps/custom.xml"));
        if (xml is null)
            return custom;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "property" || xml.Get("name") is not { } name)
                continue;
            package.Count();
            int inner = xml.Depth;
            while (xml.NextChild(inner))
            {
                string type = xml.Name;
                if (ReadValue(type, xml.ReadText()) is { } value)
                    custom.TryAdd(name, value);
            }
        }

        return custom;
    }

    /// <summary>Whether values of a type are read.</summary>
    internal static bool IsRead(string type) =>
        type is "lpwstr" or "lpstr" or "bstr" || ReadValue(type, "0") is not null || type is "filetime" or "date";

    private static object? ReadValue(string type, string text) =>
        type switch
        {
            "lpwstr" or "lpstr" or "bstr" => text,
            "bool" => text.Trim() is "true" or "1",
            "filetime" or "date" => ReadTime(text),
            "i1" or "i2" or "i4" or "i8" or "int" or "ui1" or "ui2" or "ui4" or "uint" => long.TryParse(
                text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out long whole
            )
                ? whole
                : null,
            "r4" or "r8" or "decimal" => double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double number
            )
                ? number
                : null,
            _ => null,
        };

    /// <summary>Reads a time; one without a zone is that of Greenwich.</summary>
    internal static DateTimeOffset? ReadTime(string? text) =>
        DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces,
            out DateTimeOffset time
        )
            ? time
            : null;
}
