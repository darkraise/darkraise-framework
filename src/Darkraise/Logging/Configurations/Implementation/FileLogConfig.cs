using System;

namespace Darkraise.Logging.Configurations.Implementation;

internal class FileLogConfig : LogConfig, IFileLogConfig
{
    public bool PreFormat { get; set; }

    public int MaxBufferSize { get; set; } = 512 * 1024;

    public int WriteInterval { get; set; } = (int)TimeSpan.FromMilliseconds(500).TotalMilliseconds;

    public string Extension { get; set; } = ".log";

    public string FilenamePattern { get; set; } = "{Timestamp:yyyy_MM_dd}{Extension}"; //"{ProcessName}-{Timestamp:yyyyMMdd}{Extension}";

    public string DirectoryPath { get; set; } = @"{AppDirectory}\Logs"; //@"%LOCALAPPDATA%\{ProcessName}";

    public string ArchiveFilenamePattern { get; set; } = "{Timestamp:yyyy_MM_dd}{Extension}"; //"{ProcessName}-{Timestamp:yyyyMMdd}{Extension}";

    public string ArchiveDirectoryPath { get; set; } = @"{AppDirectory}\Logs"; //@"%LOCALAPPDATA%\{Processname}";

    public string ArchiveExtension { get; set; } = ".log.gz";

    public bool ArchiveCompress { get; set; } = true;

    public int ArchiveCount { get; set; } = 2;

    public bool Archive { get; set; } = false;
}
