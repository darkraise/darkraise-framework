namespace Darkraise.Web;

/// <summary>How far a page's load is.</summary>
public enum WebLoadStage
{
    /// <summary>Nothing loads: before the first load, and after one that ended, failed or was stopped.</summary>
    Idle,

    /// <summary>The server or the disk was asked and has not answered.</summary>
    Waiting,

    /// <summary>The document arrives.</summary>
    Receiving,

    /// <summary>The document is there and its style sheets, scripts and images are read.</summary>
    LoadingFiles,
}

/// <summary>A page's load as a host shows it.</summary>
/// <param name="Stage">How far it is.</param>
/// <param name="Address">The address or local path that loads, after the redirects known so far; empty while nothing loads.</param>
/// <param name="BytesReceived">The bytes of the document so far.</param>
/// <param name="BytesExpected">The document's size, or null while it is not known.</param>
/// <param name="FilesRead">The files of the page that were read or failed.</param>
/// <param name="FilesAsked">The files the page has asked for so far; it may ask for more.</param>
public readonly record struct WebLoadProgress(
    WebLoadStage Stage,
    string Address,
    long BytesReceived,
    long? BytesExpected,
    int FilesRead,
    int FilesAsked
)
{
    /// <summary>The progress while nothing loads.</summary>
    public static WebLoadProgress None { get; } = new(WebLoadStage.Idle, "", 0, null, 0, 0);
}
