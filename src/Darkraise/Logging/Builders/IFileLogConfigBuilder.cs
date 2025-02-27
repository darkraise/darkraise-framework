using Darkraise.Logging.Configurations;
using System;

namespace Darkraise.Logging.Builders;

public interface IFileLogConfigBuilder : ILogConfigBuilder<IFileLogConfig, IFileLogConfigBuilder>
{
    IFileLogConfigBuilder PreFormat(bool preFormat);
    IFileLogConfigBuilder HasMaxBufferSize(int bufferSize);
    IFileLogConfigBuilder WithExtension(string extension);
    IFileLogConfigBuilder WithFileNamePattern(string pattern);
    IFileLogConfigBuilder StoreIn(string directoryPattern);
    IFileLogConfigBuilder WriteEvery(int milliseconds);

    IFileLogConfigBuilder ArchiveLog(Action<IArchiveFileLogConfigBuilder> archiveConfig);
}

public interface IArchiveFileLogConfigBuilder
{
    IArchiveFileLogConfigBuilder WithFileNamePattern(string pattern);
    IArchiveFileLogConfigBuilder StoreIn(string directoryPattern);
    IArchiveFileLogConfigBuilder WithExtension(string extension);
    IArchiveFileLogConfigBuilder Compress(bool compress);
    IArchiveFileLogConfigBuilder LimitTo(int count);
}
