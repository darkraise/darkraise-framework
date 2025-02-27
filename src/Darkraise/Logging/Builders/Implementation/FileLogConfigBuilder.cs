using System;
using Darkraise.Logging.Configurations;
using Darkraise.Logging.Configurations.Implementation;

namespace Darkraise.Logging.Builders.Implementation;

internal class FileLogConfigBuilder : LogConfigBuilder<IFileLogConfig, IFileLogConfigBuilder>, IFileLogConfigBuilder
{
    public IFileLogConfigBuilder ArchiveLog(Action<IArchiveFileLogConfigBuilder> archiveConfig)
    {
        Config.Archive = true;
        archiveConfig?.Invoke(new ArchiveFileLogConfigBuilder(Config));

        return this;
    }

    public IFileLogConfigBuilder HasMaxBufferSize(int bufferSize)
    {
        Config.MaxBufferSize = bufferSize;
        return this;
    }

    public IFileLogConfigBuilder PreFormat(bool preFormat)
    {
        Config.PreFormat = preFormat;
        return this;
    }

    public IFileLogConfigBuilder StoreIn(string directoryPattern)
    {
        Config.DirectoryPath = directoryPattern;
        return this;
    }

    public IFileLogConfigBuilder WithFileNamePattern(string pattern)
    {
        Config.FilenamePattern = pattern;
        return this;
    }

    public IFileLogConfigBuilder WithExtension(string extension)
    {
        Config.Extension = extension;
        return this;
    }

    protected override IFileLogConfig CreateLogConfigInstance()
    {
        return new FileLogConfig();
    }

    public IFileLogConfigBuilder WriteEvery(int milliseconds)
    {
        Config.WriteInterval = milliseconds;
        return this;
    }
}

internal class ArchiveFileLogConfigBuilder(IFileLogConfig config) : IArchiveFileLogConfigBuilder
{
    private readonly IFileLogConfig _config = config;

    public IArchiveFileLogConfigBuilder Compress(bool compress)
    {
        _config.ArchiveCompress = compress;
        return this;
    }

    public IArchiveFileLogConfigBuilder LimitTo(int count)
    {
        _config.ArchiveCount = count;
        return this;
    }

    public IArchiveFileLogConfigBuilder StoreIn(string directoryPattern)
    {
        _config.ArchiveDirectoryPath = directoryPattern;
        return this;
    }

    public IArchiveFileLogConfigBuilder WithFileNamePattern(string pattern)
    {
        _config.ArchiveFilenamePattern = pattern;
        return this;
    }

    public IArchiveFileLogConfigBuilder WithExtension(string extension)
    {
        _config.ArchiveExtension = extension;
        return this;
    }
}
