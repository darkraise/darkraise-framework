namespace Darkraise.Web;

/// <summary>A file a page gives the user to save: its bytes, the media type the page says they are and a name to suggest.</summary>
public sealed class WebFileDownload
{
    internal WebFileDownload(string suggestedName, string mediaType, ReadOnlyMemory<byte> content, bool isOfUser)
    {
        SuggestedName = suggestedName;
        MediaType = mediaType;
        Content = content;
        IsOfUser = isOfUser;
    }

    /// <summary>
    /// Gets the name to put into the save dialog. The page chose it, made safe to be a file's name in any folder: it is never
    /// empty, at most 120 characters long, and has no separators, control or text direction characters, no dots or spaces
    /// at its ends and no name Windows keeps for a device.
    /// </summary>
    public string SuggestedName { get; }

    /// <summary>Gets the media type the page gave, which nobody checked against the bytes; may be empty.</summary>
    public string MediaType { get; }

    /// <summary>Gets the file's bytes, which do not change.</summary>
    public ReadOnlyMemory<byte> Content { get; }

    /// <summary>
    /// Gets whether the user clicked the link that gives it; false for a script that used a click or a key press on something else.
    /// </summary>
    public bool IsOfUser { get; }
}
