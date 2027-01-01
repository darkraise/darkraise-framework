namespace Darkraise.Web.Fonts;

/// <summary>What a style asks of the faces of a family.</summary>
internal readonly record struct FaceRequest(float Weight, float Stretch, float Slope);

/// <summary>
/// The faces of a family that a style gets (CSS Fonts 4 §5.2): of the nearest width those of the nearest slope, and of these
/// those of the nearest weight. Several that are equally near share the characters among them, the last one first.
/// </summary>
internal static class FontMatching
{
    private const float NormalWeight = 400;
    private const float MediumWeight = 500;
    internal const float BoldWeight = 600;

    internal static List<PageFontFace> Match(IReadOnlyList<PageFontFace> family, FaceRequest request)
    {
        List<PageFontFace> faces = Nearest([.. family], face => face.Stretch, StretchDistance, request.Stretch);
        faces = Nearest(faces, face => face.Slope, SlopeDistance, request.Slope);
        faces = Nearest(faces, face => face.Weight, WeightDistance, request.Weight);
        faces.Reverse();
        return faces;
    }

    internal static bool IsMadeBold(PageFontFace face, FaceRequest request) =>
        request.Weight >= BoldWeight && face.Weight.Most < BoldWeight;

    internal static bool IsMadeSlanted(PageFontFace face, FaceRequest request) =>
        request.Slope >= PageFontFace.ItalicAngle && face.Slope.Most == 0;

    private static List<PageFontFace> Nearest(
        List<PageFontFace> faces,
        Func<PageFontFace, FontRange> range,
        Func<float, FontRange, FontRange, float> distance,
        float wanted
    )
    {
        if (faces.Count < 2)
            return faces;
        var bounds = new FontRange(faces.Min(face => range(face).Least), faces.Max(face => range(face).Most));
        float nearest = faces.Min(face => distance(wanted, range(face), bounds));
        return [.. faces.Where(face => distance(wanted, range(face), bounds) == nearest)];
    }

    // A narrow width takes the narrower ones first, and a wide one the wider ones. What is on the other side is farther than all
    // on this one, by the bounds of the family.
    private static float StretchDistance(float wanted, FontRange range, FontRange bounds)
    {
        if (range.Includes(wanted))
            return 0;
        if (wanted > 100)
            return range.Least > wanted ? range.Least - wanted : Math.Max(wanted, bounds.Most) - range.Most;
        return range.Most < wanted ? wanted - range.Most : range.Least - Math.Min(wanted, bounds.Least);
    }

    private static float SlopeDistance(float wanted, FontRange range, FontRange bounds)
    {
        if (range.Includes(wanted))
            return 0;
        if (wanted < 0)
            return SlopeDistance(-wanted, new(-range.Most, -range.Least), new(-bounds.Most, -bounds.Least));
        if (wanted >= PageFontFace.ItalicAngle)
            return range.Least > wanted ? range.Least - wanted : Math.Max(wanted, bounds.Most) - range.Most;
        if (range.Most >= 0 && range.Most < wanted)
            return wanted - range.Most;
        return range.Least > wanted ? range.Least : Math.Max(wanted, bounds.Most) - range.Most;
    }

    private static float WeightDistance(float wanted, FontRange range, FontRange bounds)
    {
        if (range.Includes(wanted))
            return 0;
        if (wanted is >= NormalWeight and <= MediumWeight)
            return range.Least > wanted && range.Least <= MediumWeight ? range.Least - wanted
                : range.Most < wanted ? MediumWeight - range.Most
                : range.Least - Math.Min(wanted, bounds.Least);
        if (wanted < NormalWeight)
            return range.Most < wanted ? wanted - range.Most : range.Least - Math.Min(wanted, bounds.Least);
        return range.Least > wanted ? range.Least - wanted : Math.Max(wanted, bounds.Most) - range.Most;
    }
}
