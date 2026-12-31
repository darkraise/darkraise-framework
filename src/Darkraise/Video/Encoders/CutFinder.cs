namespace Darkraise.Video.Encoders;

/// <summary>Finds the pictures with which another scene begins.</summary>
internal sealed class CutFinder(int depth)
{
    // More than this of a picture is new after a cut, and more than it was usual: noise is new in every picture.
    private const double Limit = 0.75,
        Rise = 1.2;

    private PaddedPlane? _before;
    private PaddedPlane? _last;
    private double _usual;
    private double _usualBefore;
    private bool _wasCut;

    /// <summary>Takes the next picture, at half its size.</summary>
    /// <param name="picture">Its brightness.</param>
    /// <param name="wasFlash">Whether the picture before it was a flash, after which the scene goes on: it is no cut then.</param>
    /// <returns>Whether another scene begins with it.</returns>
    internal bool Add(PaddedPlane picture, out bool wasFlash)
    {
        wasFlash = false;
        bool isCut = false;
        if (_last is not null)
        {
            double own = GroupAnalysis.Differ(picture, _last, depth);
            isCut = own > Limit && own > Rise * _usual;
            if (_wasCut && own > Limit && _before is not null)
            {
                double across = GroupAnalysis.Differ(picture, _before, depth);
                wasFlash = across < Limit || across < Rise * _usualBefore;
            }

            if (wasFlash)
            {
                (isCut, _usual) = (false, _usualBefore);
            }
            else
            {
                _usualBefore = _usual;
                _usual = isCut ? own : (_usual + own) / 2;
            }
        }

        (_before, _last, _wasCut) = (_last, picture, isCut);
        return isCut;
    }
}
