using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Logging;

namespace Darkraise.Jobs.Storage;

internal readonly record struct DurableFileOptions(bool Flush, bool RestartEmptyWhenUnrecoverable, ISimpleLogger? Logger);

/// <summary>
/// Reads and writes a store file so that an interrupted write or a corrupt file never loses its last readable
/// content: every write keeps the previous content as <c>&lt;file&gt;.bak</c>, and a read restores it.
/// </summary>
internal static class DurableJsonFile
{
    private static readonly byte[] ByteOrderMark = [0xEF, 0xBB, 0xBF];

    public static async Task<T?> ReadAsync<T>(
        string path,
        JsonTypeInfo<T> typeInfo,
        Func<T, bool> isValid,
        DurableFileOptions options,
        CancellationToken cancellationToken
    )
        where T : class
    {
        var backupPath = path + ".bak";
        var bytes = await TryReadBytesAsync(path, cancellationToken);

        if (bytes is not null)
        {
            var value = TryDeserialize(bytes, typeInfo, isValid);
            if (value is not null)
            {
                return value;
            }

            var copyPath = await KeepCopyAsync(path, bytes, cancellationToken);
            var unreadableBackup = await TryReadBytesAsync(backupPath, cancellationToken);
            if (unreadableBackup is not null)
            {
                var backup = TryDeserialize(unreadableBackup, typeInfo, isValid);
                if (backup is not null)
                {
                    await RestoreAsync(path, unreadableBackup, cancellationToken);
                    options.Logger?.Warning(
                        $"Job storage file '{path}' was unreadable and was restored from '{backupPath}'; the unreadable copy is kept as '{copyPath}'. The last change to the file is lost."
                    );
                    return backup;
                }

                await KeepCopyAsync(backupPath, unreadableBackup, cancellationToken);
            }

            return Unrecoverable<T>(path, path, copyPath, options);
        }

        var backupBytes = await TryReadBytesAsync(backupPath, cancellationToken);
        if (backupBytes is null)
        {
            return null;
        }

        var restored = TryDeserialize(backupBytes, typeInfo, isValid);
        if (restored is not null)
        {
            await RestoreAsync(path, backupBytes, cancellationToken);
            options.Logger?.Warning(
                $"Job storage file '{path}' was missing and was restored from '{backupPath}': a write was interrupted or the file was removed. The last change to the file may be lost."
            );
            return restored;
        }

        var backupCopyPath = await KeepCopyAsync(backupPath, backupBytes, cancellationToken);
        return Unrecoverable<T>(path, backupPath, backupCopyPath, options);
    }

    public static async Task WriteAsync<T>(
        string path,
        T value,
        JsonTypeInfo<T> typeInfo,
        DurableFileOptions options,
        CancellationToken cancellationToken
    )
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        var tempPath = path + ".tmp";

        await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await stream.WriteAsync(ByteOrderMark, cancellationToken);
            await stream.WriteAsync(json, cancellationToken);
            if (options.Flush)
            {
                stream.Flush(flushToDisk: true);
            }
        }

        if (File.Exists(path))
        {
            File.Move(path, path + ".bak", overwrite: true);
        }

        File.Move(tempPath, path);
    }

    private static async Task<byte[]?> TryReadBytesAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllBytesAsync(path, cancellationToken);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static T? TryDeserialize<T>(byte[] bytes, JsonTypeInfo<T> typeInfo, Func<T, bool> isValid)
        where T : class
    {
        ReadOnlySpan<byte> json = bytes;
        if (json.StartsWith(ByteOrderMark))
        {
            json = json[ByteOrderMark.Length..];
        }

        try
        {
            var value = JsonSerializer.Deserialize(json, typeInfo);
            return value is not null && isValid(value) ? value : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<string> KeepCopyAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        var copyPath = path + ".corrupted-" + Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];
        if (!File.Exists(copyPath))
        {
            var tempPath = copyPath + ".tmp";
            await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken);
            File.Move(tempPath, copyPath);
        }

        return copyPath;
    }

    private static async Task RestoreAsync(string path, byte[] backupBytes, CancellationToken cancellationToken)
    {
        var tempPath = path + ".tmp";
        await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await stream.WriteAsync(backupBytes, cancellationToken);
            stream.Flush(flushToDisk: true);
        }

        File.Move(tempPath, path, overwrite: true);
    }

    private static T? Unrecoverable<T>(string path, string unreadablePath, string copyPath, DurableFileOptions options)
        where T : class
    {
        if (!options.RestartEmptyWhenUnrecoverable)
        {
            throw new JobStorageCorruptedException(unreadablePath, copyPath);
        }

        File.Delete(path);
        File.Delete(path + ".bak");
        options.Logger?.Warning(
            $"Job history file '{path}' was unreadable and has no readable backup; it restarts empty. The unreadable copies are kept beside it."
        );
        return null;
    }
}
