using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Extensions;
using Darkraise.Logging.Configurations;

namespace Darkraise.Logging.Writers;

internal class FileLogWriter(LogLevel logLevels) : LogWriterBase<IFileLogConfig>(logLevels), IDisposable
{
    private static readonly Logger Logger = new();
    private static readonly byte[] Bom = Encoding.UTF8.GetPreamble();
    private readonly UTF8Encoding _bomFreeUtf8Encoding = new(false);
    private readonly ConcurrentQueue<Tuple<LogInfo, string, object[]?>> _logItems = new();
    private readonly CancellationTokenSource _backgroundCancellationTokenSource = new();
    private string? _previousFilePath;
    private Dictionary<string, object> _previousVariables = [];
    private Task<bool>? _backgroundTask;
    private readonly List<Task> _archiveTaskList = [];

    public string ProcessName { get; private set; } = string.Empty;
    public IList<string> ArchiveHistory { get; private set; } = new List<string>();

    protected override void WriteLog(LogInfo logInfo, string messageTemplate, params object[] logParameters)
    {
        if (_backgroundCancellationTokenSource.IsCancellationRequested)
        {
            throw new OperationCanceledException(
                "FileLogger has been disposed!",
                _backgroundCancellationTokenSource.Token
            );
        }
        if (Configuration.PreFormat)
        {
            _logItems.Enqueue(
                new Tuple<LogInfo, string, object[]?>(logInfo, Format(logInfo, messageTemplate, logParameters), null)
            );
        }
        else
        {
            _logItems.Enqueue(new Tuple<LogInfo, string, object[]?>(logInfo, messageTemplate, logParameters));
        }
    }

    private void SetProcessname()
    {
        if (Configuration == null)
        {
            return;
        }
        using var process = Process.GetCurrentProcess();
        ProcessName = Path.GetFileNameWithoutExtension(process.MainModule?.FileName) ?? "";
    }

    public override void Configure(IFileLogConfig config)
    {
        base.Configure(config);
        // Start the processing in the background
        _backgroundTask = Task.Run(
            async () => await BackgroundAsync(_backgroundCancellationTokenSource.Token).ConfigureAwait(false)
        );
        SetProcessname();
    }

    #region Background processing

    private async Task<bool> BackgroundAsync(CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            // ReSharper disable once MethodSupportsCancellation
            await ProcessLinesAsync(cancellationToken).ConfigureAwait(false);
            // Wait a while before we process the next items
            await Task.Delay(Configuration.WriteInterval, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }

    private async Task ProcessLinesAsync(CancellationToken cancellationToken = default)
    {
        if (_logItems.IsEmpty)
        {
            return;
        }
        var variables = new Dictionary<string, object>
        {
            { "ProcessName", ProcessName },
            { "Timestamp", DateTimeOffset.Now },
            { "Extension", Configuration.Extension },
            { "AppDirectory", AppDomain.CurrentDomain.BaseDirectory }
        };
        var expandedFilename = Environment.ExpandEnvironmentVariables(Configuration.FilenamePattern);
        var directory = Environment.ExpandEnvironmentVariables(Configuration.DirectoryPath).FormatWith(variables);

        // Filename of the file to write to.
        var filename = expandedFilename.FormatWith(variables);
        var filepath = Path.Combine(directory, filename);

        var isFilepathChange = !filepath.Equals(_previousFilePath);

        if (_previousFilePath != null && isFilepathChange && Configuration.Archive)
        {
            // Archive!!
            //try
            //{
            // Create the archive task
            var archiveTask = ArchiveFileAsync(_previousFilePath, _previousVariables, cancellationToken);
            // Add it to the list of current archive tasks
            lock (_archiveTaskList)
            {
                _archiveTaskList.Add(archiveTask);
            }
            // Create a continue, so the task can be removed from the list, we do not use a CancellationToken or use the variable.
            var ignoreThis = archiveTask.ContinueWith(async x =>
            {
                await x.ConfigureAwait(false);
                lock (_archiveTaskList)
                {
                    _archiveTaskList.Remove(x);
                }
            });
            //}
            //catch (Exception ex)
            //{
            //    Log.Error().WriteLine(ex, "Error archiving {0}", _previousFilePath);
            //}
        }

        // check if the last file we wrote to is not the same.
        if (_previousFilePath is null || isFilepathChange)
        {
            // Store the current variables, so we can use them next time for the archiving
            _previousFilePath = filepath;
            _previousVariables = variables;
        }

        using var streamWriter = new StreamWriter(new MemoryStream(), _bomFreeUtf8Encoding);
        streamWriter.AutoFlush = true;
        // Loop as long as there are items available
        while (_logItems.TryDequeue(out var logItem))
        {
            //try
            //{
            var line = Configuration.PreFormat
                ? logItem.Item2
                : Format(logItem.Item1, logItem.Item2, logItem.Item3 ?? []);
            await streamWriter.WriteAsync(line).ConfigureAwait(false);
            // Check if we exceeded our buffer
            if (streamWriter.BaseStream.Length > Configuration.MaxBufferSize)
            {
                break;
            }
            //}
            //catch (Exception ex)
            //{
            //    Log.Error().WriteLine(ex, "Couldn't format passed log information, maybe this was owned by the UI?", null);
            //    Log.Warn().WriteLine("LogInfo and messageTemplate for the problematic log information: {0} {1}", logItem.Item1, logItem.Item2);
            //}
        }
        // Check if we wrote anything, if so store it to the file
        if (streamWriter.BaseStream.Length > 0)
        {
            //try
            //{
            if (!Directory.Exists(directory))
            {
                //Log.Info().WriteLine("Created directory {0}", directory);
                Directory.CreateDirectory(directory);
            }
            streamWriter.BaseStream.Seek(0, SeekOrigin.Begin);
            using var fileStream = new FileStream(filepath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            // Write UTF-8 BOM when it's a new file, this is detected by the length == 0
            if (fileStream.Length == 0)
            {
                await fileStream.WriteAsync(Bom, cancellationToken);
            }
            await streamWriter.BaseStream.CopyToAsync(fileStream, cancellationToken).ConfigureAwait(false);
            //}
            //catch (Exception ex)
            //{
            //    Log.Error().WriteLine(ex, "Error writing to logfile {0}", filepath);
            //}
        }
    }

    private async Task ArchiveFileAsync(
        string oldFile,
        IDictionary<string, object> oldVariables,
        CancellationToken cancellationToken = default
    )
    {
        var expandedArchiveFilename = Environment.ExpandEnvironmentVariables(Configuration.ArchiveFilenamePattern);
        oldVariables["Extension"] = Configuration.ArchiveExtension;
        var archiveDirectory = Environment
            .ExpandEnvironmentVariables(Configuration.ArchiveDirectoryPath)
            .FormatWith(oldVariables);

        // Filename of the file to write to.
        var archiveFilename = expandedArchiveFilename.FormatWith(oldVariables);
        var archiveFilepath = Path.Combine(archiveDirectory, archiveFilename);

        //Log.Info().WriteLine("Archiving {0} to {1}", oldFile, archiveFilepath);

        if (!Directory.Exists(archiveDirectory))
        {
            Directory.CreateDirectory(archiveDirectory);
        }
        ArchiveHistory.Add(archiveFilepath);
        if (!Configuration.ArchiveCompress)
        {
            await Task.Run(() => File.Move(oldFile, archiveFilepath), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            using (
                var targetFileStream = new FileStream(
                    archiveFilepath + ".tmp",
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.Read
                )
            )
            using (var sourceFileStream = new FileStream(oldFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                using var compressionStream = new GZipStream(targetFileStream, CompressionMode.Compress);
                await sourceFileStream.CopyToAsync(compressionStream, cancellationToken).ConfigureAwait(false);
            }
            // As the previous code didn't throw, we can now safely delete the old file
            File.Delete(oldFile);
            // And rename the .tmp file.
            File.Move(archiveFilepath + ".tmp", archiveFilepath);
        }

        while (ArchiveHistory.Count > Configuration.ArchiveCount)
        {
            var fileToRemove = ArchiveHistory[0];
            ArchiveHistory.RemoveAt(0);
            File.Delete(fileToRemove);
        }
    }

    #endregion

    #region IDisposable

    private bool _disposedValue;

    private void Dispose(bool disposing)
    {
        if (_disposedValue)
        {
            return;
        }

        if (disposing)
        {
            _backgroundCancellationTokenSource.Cancel();
            try
            {
                _backgroundTask?.GetAwaiter().GetResult();
            }
            catch (TaskCanceledException)
            {
                // Expected!
                Logger.Warn("Background task cancelled");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Exception in background task.");
            }

            // Process leftovers
            try
            {
                ProcessLinesAsync().Wait();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Exception in cleanup.");
            }
            // Wait for archiving
            try
            {
                List<Task> archiveTasksToWaitFor;
                lock (_archiveTaskList)
                {
                    archiveTasksToWaitFor = [.. _archiveTaskList];
                }
                Task.WhenAll(archiveTasksToWaitFor).Wait();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Exception in archiving.");
            }
            _backgroundCancellationTokenSource.Dispose();
        }

        _disposedValue = true;
    }

    void IDisposable.Dispose()
    {
        // Do not change this code. Put cleanup code in Dispose(bool disposing) above.
        Dispose(true);
    }

    #endregion
}
