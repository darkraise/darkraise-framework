using System.ComponentModel;

namespace Darkraise.Logging.Configurations;

public interface IFileLogConfig : ILogConfig
{
    [DefaultValue(false)]
    bool Archive { get; set; }

    [DefaultValue(false)]
    bool PreFormat { get; set; }

    [DefaultValue(512 * 1024)]
    int MaxBufferSize { get; set; }

    [DefaultValue(500)]
    int WriteInterval { get; set; }

    [DefaultValue(".log")]
    string Extension { get; set; }

    [DefaultValue("{Processname}-{Timestamp:yyyyMMdd}{Extension}")]
    string FilenamePattern { get; set; }

    [DefaultValue(@"%LOCALAPPDATA%\{Processname}")]
    string DirectoryPath { get; set; }

    [DefaultValue("{Processname}-{Timestamp:yyyyMMdd}{Extension}")]
    string ArchiveFilenamePattern { get; set; }

    [DefaultValue(@"%LOCALAPPDATA%\{Processname}")]
    string ArchiveDirectoryPath { get; set; }

    [DefaultValue(".log.gz")]
    string ArchiveExtension { get; set; }

    [DefaultValue(true)]
    bool ArchiveCompress { get; set; }

    [DefaultValue(3)]
    int ArchiveCount { get; set; }
}
