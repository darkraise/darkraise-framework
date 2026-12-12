namespace Darkraise.Games.SpaceRanger.Res;

public sealed class ResFormatException : Darkraise.Imaging.FileFormatException
{
    public string FormatName { get; }
    public long Offset { get; }

    public ResFormatException(string formatName, long offset, string message)
        : base(message)
    {
        FormatName = formatName;
        Offset = offset;
    }

    public ResFormatException(string formatName, long offset, string message, System.Exception inner)
        : base(message, inner)
    {
        FormatName = formatName;
        Offset = offset;
    }
}
