using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary>Where a command gets its reference pictures from: a file that holds the views, or pictures named one by one.</summary>
internal sealed class References
{
    private readonly string? _file;
    private readonly List<(string Name, string Path, double Turn)> _pictures = [];

    private References(string? file, IEnumerable<(string View, string Path, double? Turn)> pictures)
    {
        _file = file;
        foreach ((string view, string path, double? turn) in pictures)
            _pictures.Add(
                (
                    view,
                    path,
                    turn
                        ?? ReferenceView.UsualTurn(view)
                        ?? throw new ArgumentsException(
                            $"the turn of the view '{view}' is missing: {view}@45={path} for a view from halfway between front and its own left"
                        )
                )
            );
    }

    /// <summary>Whether the pictures are named one by one, so that a height has to give them their scale.</summary>
    public bool NeedHeight => _file is null;

    public static References Of(Arguments arguments, string? file)
    {
        if (file is null && arguments.Pictures.Count == 0)
            throw new ArgumentsException("the pictures are missing: --views <file>, or front=<picture> left=<picture> …");
        if (file is not null && arguments.Pictures.Count > 0)
            throw new ArgumentsException("give either a file with the views or pictures, not both");
        return new References(file, arguments.Pictures);
    }

    public ReferenceSet Read(double height, CancellationToken cancellationToken) =>
        _file is not null
            ? ReferenceSet.Read(_file, null, cancellationToken)
            : ReferenceSet.FromPictures(
                [
                    .. _pictures.Select(picture => new ReferencePicture(
                        picture.Name,
                        picture.Path.Replace('\\', '/'),
                        InputFile.ReadAll(picture.Path, ReferenceLimits.Default.MaxPictureBytes),
                        picture.Turn
                    )),
                ],
                height,
                null,
                cancellationToken
            );
}
