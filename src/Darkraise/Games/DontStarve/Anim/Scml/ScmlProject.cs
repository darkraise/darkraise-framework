namespace Darkraise.Games.DontStarve.Anim.Scml;

/// <summary>A Spriter project as Klei's SCMLpp loads it: its defaults, document order, duplicates kept.</summary>
public sealed record ScmlProject(string GeneratorVersion, IReadOnlyList<ScmlFolder> Folders, IReadOnlyList<ScmlEntity> Entities);

public sealed record ScmlFolder(int Id, string Name, IReadOnlyList<ScmlFile> Files);

public sealed record ScmlFile(int Id, string Name, int Width, int Height, float PivotX, float PivotY, int OffsetX, int OffsetY);

public sealed record ScmlEntity(int Id, string Name, IReadOnlyList<ScmlAnimation> Animations);

public sealed record ScmlAnimation(
    int Id,
    string Name,
    int Length,
    bool Looping,
    int? Interval,
    IReadOnlyList<ScmlMainlineKey> Mainline,
    IReadOnlyList<ScmlTimeline> Timelines
);

public sealed record ScmlMainlineKey(int Id, int Time, IReadOnlyList<ScmlBoneRef> Bones, IReadOnlyList<ScmlObjectRef> Objects);

public sealed record ScmlBoneRef(int Id, int Parent, int Timeline, int Key);

public sealed record ScmlObjectRef(int Id, int Parent, int Timeline, int Key, int ZIndex);

public sealed record ScmlTimeline(int Id, string? Name, string ObjectType, IReadOnlyList<ScmlTimelineKey> Keys);

public sealed record ScmlTimelineKey(int Id, int Time, int Spin, ScmlObject? Object, ScmlBone? Bone);

public sealed record ScmlObject(
    int Folder,
    int File,
    float? X,
    float? Y,
    float? PivotX,
    float? PivotY,
    float Angle,
    float ScaleX,
    float ScaleY,
    float Alpha
);

public sealed record ScmlBone(float X, float Y, float Angle, float ScaleX, float ScaleY);
