using System.Text;

namespace Darkraise.Logging;

/// <summary>
/// A simple log sink that writes to a file with optional size-based rotation.
/// </summary>
public sealed class SimpleFileSink : ILogSink
{
    private readonly ILogFormatter _formatter;
    private readonly string _filePath;
    private readonly string _fileDirectory;
    private readonly string _fileNameWithoutExtension;
    private readonly string _fileExtension;
    private readonly Encoding _encoding;
    private readonly long _fileSizeLimitBytes;
    private readonly int _retainedFileCountLimit;
    private readonly object _lock = new();
    private StreamWriter? _writer;
    private long _currentFileSize;
    private volatile bool _disposed;

    /// <summary>
    /// Creates a new simple file sink with the specified path and options.
    /// </summary>
    /// <param name="filePath">The path to the log file.</param>
    /// <param name="minimumLevel">The minimum log level to write.</param>
    /// <param name="formatter">The formatter to use. Defaults to SimpleTextFormatter.</param>
    /// <param name="encoding">The encoding to use. Defaults to UTF8.</param>
    /// <param name="fileSizeLimitBytes">Maximum file size before rotation. 0 = no limit. Default is 10MB.</param>
    /// <param name="retainedFileCountLimit">Number of rotated files to keep. 0 = unlimited. Default is 5.</param>
    /// <param name="append">Whether to append to existing file. Default is true.</param>
    public SimpleFileSink(
        string filePath,
        LogLevel minimumLevel = LogLevel.Information,
        ILogFormatter? formatter = null,
        Encoding? encoding = null,
        long fileSizeLimitBytes = 10 * 1024 * 1024,
        int retainedFileCountLimit = 5,
        bool append = true
    )
    {
        _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        MinimumLevel = minimumLevel;
        _formatter = formatter ?? new SimpleTextFormatter();
        _encoding = encoding ?? Encoding.UTF8;
        _fileSizeLimitBytes = fileSizeLimitBytes;
        _retainedFileCountLimit = retainedFileCountLimit;

        // Parse file path components for rotation
        _fileDirectory = Path.GetDirectoryName(filePath) ?? ".";
        _fileNameWithoutExtension = Path.GetFileNameWithoutExtension(filePath);
        _fileExtension = Path.GetExtension(filePath);

        // Ensure directory exists
        if (!string.IsNullOrEmpty(_fileDirectory) && !Directory.Exists(_fileDirectory))
        {
            Directory.CreateDirectory(_fileDirectory);
        }

        // Get current file size if appending
        _currentFileSize = append && File.Exists(filePath) ? new FileInfo(filePath).Length : 0;

        _writer = new StreamWriter(filePath, append, _encoding) { AutoFlush = false };
    }

    /// <inheritdoc />
    public string Name => "File";

    /// <inheritdoc />
    public LogLevel MinimumLevel { get; set; }

    /// <summary>
    /// Gets or sets whether to auto-flush after each write.
    /// </summary>
    public bool AutoFlush { get; set; } = false;

    /// <inheritdoc />
    public void Emit(LogEvent logEvent)
    {
        if (_disposed || logEvent.Level < MinimumLevel)
            return;

        var message = _formatter.Format(logEvent);
        var messageBytes = _encoding.GetByteCount(message) + _encoding.GetByteCount(Environment.NewLine);

        lock (_lock)
        {
            if (_disposed || _writer == null)
                return;

            // Check if rotation is needed
            if (_fileSizeLimitBytes > 0 && _currentFileSize + messageBytes > _fileSizeLimitBytes)
            {
                RotateFile();
            }

            _writer.WriteLine(message);
            _currentFileSize += messageBytes;

            if (AutoFlush || logEvent.Level >= LogLevel.Error)
                _writer.Flush();
        }
    }

    /// <inheritdoc />
    public ValueTask EmitAsync(LogEvent logEvent, CancellationToken cancellationToken = default)
    {
        // For simplicity, use synchronous emit with rotation logic
        Emit(logEvent);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Flush()
    {
        lock (_lock)
        {
            _writer?.Flush();
        }
    }

    /// <inheritdoc />
    public ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        Flush();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        lock (_lock)
        {
            _disposed = true;
            _writer?.Flush();
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void RotateFile()
    {
        // Close current writer
        _writer?.Flush();
        _writer?.Dispose();
        _writer = null;

        try
        {
            // Delete oldest files if limit exceeded
            if (_retainedFileCountLimit > 0)
            {
                for (int i = _retainedFileCountLimit; ; i++)
                {
                    var oldFile = GetRotatedFilePath(i);
                    if (File.Exists(oldFile))
                    {
                        try
                        {
                            File.Delete(oldFile);
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Trace.TraceWarning($"Log rotation: failed to delete {oldFile}: {ex.Message}");
                        }
                    }
                    else
                    {
                        break;
                    }
                }
            }

            // Shift existing rotated files
            for (int i = _retainedFileCountLimit > 0 ? _retainedFileCountLimit - 1 : 999; i >= 1; i--)
            {
                var source = GetRotatedFilePath(i);
                var target = GetRotatedFilePath(i + 1);

                if (File.Exists(source))
                {
                    try
                    {
                        if (File.Exists(target))
                            File.Delete(target);
                        File.Move(source, target);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.TraceWarning($"Log rotation: failed to move {source} -> {target}: {ex.Message}");
                    }
                }
            }

            // Move current file to .001
            if (File.Exists(_filePath))
            {
                var firstRotated = GetRotatedFilePath(1);
                try
                {
                    if (File.Exists(firstRotated))
                        File.Delete(firstRotated);
                    File.Move(_filePath, firstRotated);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning($"Log rotation: failed to rotate {_filePath}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Log rotation: failed for {_filePath}: {ex.Message}");
        }
        finally
        {
            _writer = new StreamWriter(_filePath, append: true, _encoding) { AutoFlush = false };

            // Read the size back rather than assuming zero: if the rotation move failed the
            // file is still full, and a zeroed counter would suppress rotation until the sink
            // had written a second full file's worth on top of it.
            _currentFileSize = TryGetFileSize(_filePath);
        }
    }

    private string GetRotatedFilePath(int index)
    {
        return Path.Combine(_fileDirectory, $"{_fileNameWithoutExtension}.{index:D3}{_fileExtension}");
    }

    private static long TryGetFileSize(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
