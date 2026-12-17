namespace Darkraise.Imaging.Codecs.Heic;

/// <summary>
/// How a depth map's samples map to depth: the depth representation information SEI (ITU-T H.265 F.14.2.6) a HEIC
/// file keeps in the depth item's <c>auxC</c> box. Each value is null when the SEI leaves it out.
/// </summary>
/// <param name="RepresentationType">
/// <c>depth_representation_type</c>: 0 uniform inverse Z, 1 uniform disparity, 2 uniform Z, 3 nonuniform disparity.
/// </param>
/// <param name="DisparityReferenceViewId">The view the disparity refers to, for representation types 1 and 3.</param>
/// <param name="ZNear">The nearest depth, in the units of the representation.</param>
/// <param name="ZFar">The farthest depth.</param>
/// <param name="DMin">The smallest disparity.</param>
/// <param name="DMax">The largest disparity.</param>
/// <param name="NonlinearModel">The piecewise-linear model of type 3, empty for the other types.</param>
public sealed record DepthRepresentation(
    int RepresentationType,
    int? DisparityReferenceViewId,
    double? ZNear,
    double? ZFar,
    double? DMin,
    double? DMax,
    IReadOnlyList<int> NonlinearModel
);
