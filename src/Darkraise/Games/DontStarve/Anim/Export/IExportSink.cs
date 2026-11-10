namespace Darkraise.Games.DontStarve.Anim.Export;

/// <summary>Where a multi-file export writes its files.</summary>
public interface IExportSink
{
    /// <summary>
    /// A new file at <paramref name="relativePath"/>, which uses forward slashes and is relative to the export root;
    /// the sink creates its folders. The caller disposes the stream.
    /// </summary>
    Stream Create(string relativePath);
}
