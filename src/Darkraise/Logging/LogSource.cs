using System;
using System.Collections.Generic;
using System.Linq;

namespace Darkraise.Logging;

public class LogSource
{
    private static readonly char[] Dot = ['.'];
    public Type? SourceType { get; private set; }

    public string ShortSource { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public LogSource(Type callerType)
    {
        SetSourceFromType(callerType);
    }

    public LogSource(string? sourceFilePath = null)
    {
        ArgumentNullException.ThrowIfNull(sourceFilePath);

        var directorySeparatorChar = sourceFilePath.Contains('/') ? '/' : '\\';

        var pathParts = sourceFilePath.Split(directorySeparatorChar);

        var typeName = GetFilenameWithoutExtension(pathParts);

        var nameSpace = GetFilename(GetDirectory(pathParts));

        var fqTypeName = $"{nameSpace}.{typeName}";

        var type = Type.GetType(fqTypeName, false);
        if (type != null)
        {
            SetSourceFromType(type);
        }
        else
        {
            SetSourceFromString(fqTypeName);
        }
    }

    private void SetSourceFromString(string source)
    {
        Source = source;
        var parts = Source.Split(Dot);
        ShortSource =
            parts.Length > 0
                ? string.Join(
                    ".",
                    parts.Take(parts.Length - 1).Select(s => s[..1].ToLowerInvariant()).Concat(new[] { parts.Last() })
                )
                : Source;
    }

    private void SetSourceFromType(Type sourceType)
    {
        SourceType = sourceType ?? throw new ArgumentNullException(nameof(sourceType));
        SetSourceFromString(sourceType?.FullName ?? string.Empty);
    }

    private static string GetFilenameWithoutExtension(IEnumerable<string> filePath)
    {
        var filenameParts = GetFilename(filePath).Split(Dot).ToList();
        filenameParts.RemoveAt(filenameParts.Count - 1);
        return string.Join(".", filenameParts);
    }

    private static string GetFilename(IEnumerable<string> filePath)
    {
        return filePath.Last();
    }

    private static List<string> GetDirectory(IEnumerable<string> filePath)
    {
        var fileParts = filePath.ToList();
        fileParts.RemoveAt(fileParts.Count - 1);
        return fileParts;
    }
}
