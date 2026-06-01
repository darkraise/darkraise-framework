namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Button that writes a byte[] (or string) to a file on click — mirrors
/// the web template's <c>&lt;DownloadTrigger&gt;</c>. The web version
/// uses URL.createObjectURL + a hidden anchor; desktop equivalent writes
/// to the user-selected file path via the Win32 Save-File dialog.
/// </summary>
/// <remarks>
/// File-path resolution is application-side. <see cref="DownloadTrigger"/>
/// raises <see cref="DownloadRequested"/> with the suggested filename + data
/// payload; the app picks a real path (e.g. via the Darkraise.Automation
/// dialog helpers) and calls <c>System.IO.File.WriteAllBytes(path, data)</c>.
/// Win32UI doesn't bundle a save-file dialog dependency directly.
/// </remarks>
public class DownloadTrigger : Button
{
    public DownloadTrigger()
        : base() { }

    public byte[] Data { get; set; } = [];
    public string FileName { get; set; } = "download.bin";
    public string MimeType { get; set; } = "application/octet-stream";

    /// <summary>Fired on click. Subscribers should write Data to a user-chosen path.</summary>
    public event System.Action<string, byte[]>? DownloadRequested;

    protected internal override void OnClick()
    {
        base.OnClick();
        DownloadRequested?.Invoke(FileName, Data);
    }
}
