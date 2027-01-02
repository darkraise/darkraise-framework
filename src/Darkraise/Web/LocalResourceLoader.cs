using System.Text;
using Darkraise.IO;

namespace Darkraise.Web;

/// <summary>
/// The default <see cref="IResourceLoader"/> (D12): reads local files and <c>data:</c> URIs, read-only and never a
/// folder. Refused: UNC paths, <c>\\?\</c>, <c>\\.\</c> and <c>\??\</c> device paths, DOS device names (<c>CON</c>, <c>PRN</c>,
/// <c>AUX</c>, <c>NUL</c>, <c>COM1</c>-<c>COM9</c>, <c>LPT1</c>-<c>LPT9</c>, with any extension, in any folder), files
/// on network drives, and any path one of whose components is a link resolving to any of these. The path rules are
/// applied on every system, so a page refused on Windows is refused everywhere.
/// </summary>
internal sealed class LocalResourceLoader : IResourceLoader
{
    internal static LocalResourceLoader Instance { get; } = new(IsNetworkDrive);

    // Links followed while checking one path, after which it is refused as a loop.
    private const int MaxLinkHops = 40;

    private static readonly HashSet<string> DeviceNames = BuildDeviceNames();

    private static readonly string[] UnixDeviceFolders = ["/dev", "/proc", "/sys"];

    private readonly Func<string, bool> _isNetworkDrive;

    internal LocalResourceLoader(Func<string, bool> isNetworkDrive) => _isNetworkDrive = isNetworkDrive;

    public ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(location);
        cancellationToken.ThrowIfCancellationRequested();
        if (location.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return DataUri.Decode(location, maxBytes);
        if (Classify(location) is { } refusal)
            return ResourceLoadResult.Failed(ResourceFailure.Refused, refusal);
        return Read(location, maxBytes, cancellationToken);
    }

    /// <summary>Why a path may not be read, or null when it may: the path rules, then its links, then its drive.</summary>
    internal string? Classify(string path)
    {
        if (RefusalOf(path) is { } refusal)
            return refusal;
        if (!Path.IsPathFullyQualified(path))
            return "The path is not absolute.";
        string current = path;
        for (int hops = 0; ; hops++)
        {
            if (hops > MaxLinkHops)
                return "The path goes through too many links.";
            // Before its components are probed, which would already contact the drive.
            if (_isNetworkDrive(current))
                return "The file is on a network drive.";
            if (FirstLink(current) is not { } link)
                break;
            current = link;
            if (RefusalOf(current) is not null)
                return "The path goes through a link to a network or device path.";
        }
        return null;
    }

    // Why a path's root alone refuses it: a UNC share, or a device prefix. \??\ is the object manager's own, which .NET
    // passes to the system unchanged.
    internal static string? RootRefusalOf(string path)
    {
        string normalized = path.Replace('\\', '/');
        if (
            normalized.StartsWith("//?/", StringComparison.Ordinal)
            || normalized.StartsWith("//./", StringComparison.Ordinal)
            || normalized.StartsWith("/??/", StringComparison.Ordinal)
        )
            return "Device paths are not read.";
        return normalized.StartsWith("//", StringComparison.Ordinal) ? "Network paths are not read." : null;
    }

    // The syntactic rules, which need no file system.
    internal static string? RefusalOf(string path)
    {
        if (RootRefusalOf(path) is { } refusal)
            return refusal;
        string normalized = path.Replace('\\', '/');
        // Unix device and kernel folders: a read there can block or never end.
        if (
            UnixDeviceFolders.Any(folder => normalized == folder || normalized.StartsWith(folder + "/", StringComparison.Ordinal))
        )
            return "Device paths are not read.";
        foreach (string component in normalized.Split('/'))
        {
            if (component.Length == 0)
                continue;
            int dot = component.IndexOf('.');
            string stem = (dot < 0 ? component : component[..dot]).TrimEnd(' ');
            if (DeviceNames.Contains(stem))
                return $"The device name {stem.ToUpperInvariant()} is not read.";
        }
        return null;
    }

    // The path with its first link component replaced by the link's target, or null when no component is a link.
    private static string? FirstLink(string path)
    {
        string root = Path.GetPathRoot(path) ?? "";
        string[] parts = path[root.Length..]
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        string prefix = root;
        for (int i = 0; i < parts.Length; i++)
        {
            string next = Path.Combine(prefix, parts[i]);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            if (info.LinkTarget is { } target)
            {
                // As it is: normalizing one may already ask the server it names.
                if (RootRefusalOf(target) is not null)
                    return target;
                if (OperatingSystem.IsWindows() && MayNameDevice(target) && !IsRelative(info, target, prefix))
                {
                    if (!IsMountedVolume(target))
                        return @"\\?\" + target;
                    // The same path goes on inside the volume.
                    prefix = next;
                    continue;
                }
                string resolved = Path.GetFullPath(target, prefix);
                return parts.Length == i + 1 ? resolved : Path.Combine([resolved, .. parts[(i + 1)..]]);
            }
            prefix = next;
        }
        return null;
    }

    // Whether a Windows link's target may be a device path: .NET drops the \??\ an absolute target starts with, so a link
    // to \\?\GLOBALROOT\Device reads "GLOBALROOT\Device", as a relative one would, and a crafted link can hold an object
    // manager path such as \Device\Mup\server\share. Only drive paths, . and .. are surely neither; a target with two
    // leading separators is left to RefusalOf.
    internal static bool MayNameDevice(string target)
    {
        string normalized = target.Replace('\\', '/');
        if (normalized.StartsWith("//", StringComparison.Ordinal))
            return false;
        if (normalized.Length > 2 && char.IsAsciiLetter(normalized[0]) && normalized[1..3] == ":/")
            return false;
        return normalized.Split('/')[0] is not ("." or "..");
    }

    // Whether an absolute target is a volume mounted in a folder, which is a disk of this computer: Volume{…}\.
    internal static bool IsMountedVolume(string target) =>
        target.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase)
        && Guid.TryParseExact(target.AsSpan("Volume".Length).TrimEnd('\\'), "B", out _);

    // Whether a link's target is one relative to the link's folder or drive: .NET joins such a target to that folder, and
    // gives an absolute one as LinkTarget does.
    private static bool IsRelative(FileSystemInfo link, string target, string folder)
    {
        try
        {
            return link.ResolveLinkTarget(returnFinalTarget: false)?.ToString() == Path.Join(folder, target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsNetworkDrive(string path)
    {
        if (!OperatingSystem.IsWindows() || Path.GetPathRoot(path) is not { Length: > 0 } root)
            return false;
        try
        {
            return new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ResourceLoadResult Read(string path, int maxBytes, CancellationToken cancellationToken)
    {
        if (Directory.Exists(path))
            return ResourceLoadResult.Failed(ResourceFailure.Refused, "The path is a folder.");
        try
        {
            using var stream = new FileStream(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.Open,
                    Access = FileAccess.Read,
                    Share = FileShare.ReadWrite | FileShare.Delete,
                }
            );
            if (stream.CanSeek && stream.Length > maxBytes)
                return TooLarge(maxBytes);
            var content = new MemoryStream(stream.CanSeek ? (int)stream.Length : 0);
            byte[] buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (content.Length + read > maxBytes)
                    return TooLarge(maxBytes);
                content.Write(buffer, 0, read);
            }
            return ResourceLoadResult.Loaded(content.GetBuffer().AsMemory(0, (int)content.Length));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return ResourceLoadResult.Failed(ResourceFailure.NotFound, "The file does not exist.");
        }
        catch (UnauthorizedAccessException)
        {
            return ResourceLoadResult.Failed(ResourceFailure.Unreadable, "Access to the file is denied.");
        }
        catch (IOException e)
        {
            return ResourceLoadResult.Failed(ResourceFailure.Unreadable, $"The file could not be read: {e.Message}");
        }
    }

    private static ResourceLoadResult TooLarge(int maxBytes) =>
        ResourceLoadResult.Failed(ResourceFailure.TooLarge, $"The file is larger than {maxBytes} bytes.");

    // Whether Windows takes a file name's part before the first dot for a device.
    internal static bool IsDeviceName(string stem) => DeviceNames.Contains(stem);

    private static HashSet<string> BuildDeviceNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" };
        // Windows also takes the superscript digits ¹ ² ³ as port numbers.
        foreach (
            string digit in (ReadOnlySpan<string>)["1", "2", "3", "4", "5", "6", "7", "8", "9", "\u00B9", "\u00B2", "\u00B3"]
        )
        {
            names.Add("COM" + digit);
            names.Add("LPT" + digit);
        }
        return names;
    }
}

/// <summary>A <c>data:</c> URI's bytes (RFC 2397, as the Fetch standard reads it).</summary>
internal static class DataUri
{
    internal static ResourceLoadResult Decode(string uri, int maxBytes)
    {
        int comma = uri.IndexOf(',');
        if (comma < 0)
            return Unreadable("The data: URI has no comma.");
        string header = uri[5..comma];
        string payload = uri[(comma + 1)..];
        bool base64 = false;
        string trimmedHeader = header.TrimEnd(' ');
        if (trimmedHeader.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
        {
            base64 = true;
            header = trimmedHeader[..^";base64".Length];
        }
        string mediaType = header.Trim(' ');
        if (mediaType.Length == 0 || mediaType.StartsWith(';'))
            mediaType = "text/plain" + mediaType;
        byte[] bytes = PercentDecode(payload);
        if (base64)
        {
            string text = Encoding.Latin1.GetString(bytes);
            text = string.Concat(text.Where(c => c is not (' ' or '\t' or '\n' or '\f' or '\r')));
            if (text.Length % 4 == 0 && text.EndsWith("==", StringComparison.Ordinal))
                text = text[..^2];
            else if (text.Length % 4 == 0 && text.EndsWith('='))
                text = text[..^1];
            if (text.Length % 4 == 1)
                return Unreadable("The data: URI's base64 is not valid.");
            text = text.PadRight(text.Length + (4 - text.Length % 4) % 4, '=');
            var data = new byte[text.Length / 4 * 3];
            if (!LenientBase64.TryDecode(text, data, out int count))
                return Unreadable("The data: URI's base64 is not valid.");
            bytes = data[..count];
        }
        if (bytes.Length > maxBytes)
            return ResourceLoadResult.Failed(ResourceFailure.TooLarge, $"The data: URI is larger than {maxBytes} bytes.");
        return ResourceLoadResult.Loaded(bytes, mediaType);
    }

    private static ResourceLoadResult Unreadable(string reason) => ResourceLoadResult.Failed(ResourceFailure.Unreadable, reason);

    // %XX escapes become their bytes; every other character is written as UTF-8.
    private static byte[] PercentDecode(string text)
    {
        var bytes = new List<byte>(text.Length);
        Span<byte> utf8 = stackalloc byte[4];
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && i + 2 < text.Length && char.IsAsciiHexDigit(text[i + 1]) && char.IsAsciiHexDigit(text[i + 2]))
            {
                bytes.Add(Convert.ToByte(text.Substring(i + 1, 2), 16));
                i += 2;
                continue;
            }
            if (text[i] < 0x80)
            {
                bytes.Add((byte)text[i]);
                continue;
            }
            int units = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
            int written = Encoding.UTF8.GetBytes(text.AsSpan(i, units), utf8);
            for (int b = 0; b < written; b++)
                bytes.Add(utf8[b]);
            i += units - 1;
        }
        return [.. bytes];
    }
}
