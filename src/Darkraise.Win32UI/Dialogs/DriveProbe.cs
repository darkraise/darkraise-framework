namespace Darkraise.Win32UI.Dialogs;

/// <summary>What one drive answered; <see cref="Ready"/> false means the drive has no medium or cannot be reached.</summary>
internal sealed record DriveFacts(bool Ready, string? Label, long? Total, long? Free);

/// <summary>
/// The drive reads the file browser makes. <see cref="Names"/> is cheap; <see cref="Probe"/> can block for many
/// seconds on a dead network share or an empty optical drive, so callers keep it off the UI thread.
/// </summary>
internal interface IDriveProbe
{
    IReadOnlyList<string> Names();

    /// <summary>The drive's facts, or null when reading them failed.</summary>
    DriveFacts? Probe(string name);
}

internal sealed class SystemDriveProbe : IDriveProbe
{
    public static readonly SystemDriveProbe Instance = new();

    public IReadOnlyList<string> Names() => [.. DriveInfo.GetDrives().Select(drive => drive.Name)];

    public DriveFacts? Probe(string name)
    {
        try
        {
            var drive = new DriveInfo(name);
            return drive.IsReady
                ? new DriveFacts(true, drive.VolumeLabel, drive.TotalSize, drive.AvailableFreeSpace)
                : new DriveFacts(false, null, null, null);
        }
        catch (Exception)
        {
            // A drive removed mid-read, or any transient I/O failure: the drive is left out.
            return null;
        }
    }
}
