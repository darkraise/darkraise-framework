namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>Coarse file category used to pick a list/preview icon + accent tint.</summary>
internal enum FileCategory
{
    Generic,
    Image,
    Code,
    Document,
    Spreadsheet,
    Archive,
    Audio,
    Video,
    Pdf,
}

/// <summary>Maps a file name (by extension) to a category, a Lucide icon, and a theme-token tint.</summary>
internal static class FileIconMap
{
    public static FileCategory CategoryFor(string fileName)
    {
        var ext = System.IO.Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".tif" or ".tiff" or ".ico" => FileCategory.Image,
            ".cs"
            or ".js"
            or ".ts"
            or ".tsx"
            or ".jsx"
            or ".py"
            or ".go"
            or ".rs"
            or ".java"
            or ".c"
            or ".cpp"
            or ".h"
            or ".json"
            or ".xml"
            or ".yml"
            or ".yaml"
            or ".html"
            or ".css"
            or ".sh"
            or ".ps1" => FileCategory.Code,
            ".txt" or ".md" or ".doc" or ".docx" or ".rtf" or ".odt" => FileCategory.Document,
            ".xls" or ".xlsx" or ".csv" or ".ods" => FileCategory.Spreadsheet,
            ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".bz2" => FileCategory.Archive,
            ".mp3" or ".wav" or ".flac" or ".ogg" or ".m4a" => FileCategory.Audio,
            ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" => FileCategory.Video,
            ".pdf" => FileCategory.Pdf,
            _ => FileCategory.Generic,
        };
    }

    public static IconKind IconFor(FileCategory c) =>
        c switch
        {
            FileCategory.Image => IconKind.FileImage,
            FileCategory.Code => IconKind.FileCode,
            FileCategory.Document => IconKind.FileText,
            FileCategory.Spreadsheet => IconKind.FileSpreadsheet,
            FileCategory.Archive => IconKind.FileArchive,
            FileCategory.Audio => IconKind.FileAudio,
            FileCategory.Video => IconKind.FileVideo,
            FileCategory.Pdf => IconKind.FileText,
            _ => IconKind.File,
        };

    public static Color ColorFor(FileCategory c, ThemeTokens t) =>
        c switch
        {
            FileCategory.Image => t.Success.Base,
            FileCategory.Spreadsheet => t.Success.Base,
            FileCategory.Code => t.Info.Base,
            FileCategory.Archive => t.Warning.Base,
            FileCategory.Audio => t.Primary.Base,
            FileCategory.Video => t.Primary.Base,
            FileCategory.Pdf => t.Destructive.Base,
            _ => t.ForegroundMuted, // Document, Generic
        };

    /// <summary>Convenience: category icon + tint for a file name.</summary>
    public static (IconKind Icon, Color Color) For(string fileName, ThemeTokens t)
    {
        var cat = CategoryFor(fileName);
        return (IconFor(cat), ColorFor(cat, t));
    }
}
