using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Polygons;

/// <summary>Does <see cref="BonesStep"/>.</summary>
[Experimental("DRMODEL001")]
internal static class BoneChange
{
    // Of a piece that stays, a point goes with the dropped bones when so much of it is theirs.
    private const double Stub = 0.5;

    public static PolygonMesh Change(
        PolygonMesh mesh,
        BonesStep step,
        PolygonLimits limits,
        CancellationToken cancellationToken,
        List<string>? notes = null
    )
    {
        ArgumentNullException.ThrowIfNull(mesh);
        PolygonSkin skin = mesh.Skin ?? throw new MalformedFileException(PolygonSkin.None);
        BonePlan plan;
        try
        {
            plan = BonePlan.Of(skin.Bones, step, limits.MaxBones);
        }
        catch (BoneException e)
        {
            throw new MalformedFileException($"{e.Place}: {e.Message}", e);
        }

        cancellationToken.ThrowIfCancellationRequested();
        bool[] gone = Gone(mesh, skin, plan.Dropped, step.Share, cancellationToken);
        PolygonClip[] clips = ClipsAfterBones.Of(mesh, skin, plan, gone, limits, notes, cancellationToken);
        return mesh.With(skin: Handed(skin, plan), clips: clips).Without(gone, cancellationToken);
    }

    /// <summary>The largest share each bone has of the weight of a piece; those that no point goes with are left out.</summary>
    public static IReadOnlyDictionary<string, double> Carried(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        if (mesh.Skin is not PolygonSkin skin)
            return new Dictionary<string, double>();
        int[] piece = mesh.PieceOfPoints(out int pieces);
        double[] all = new double[pieces];
        var of = new Dictionary<(int Piece, int Bone), double>();
        for (int point = 0; point < piece.Length; point++)
        {
            if ((point & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            foreach ((int bone, float weight) in PolygonSkin.Of(skin.Weights.Span[point]))
            {
                if (weight <= 0)
                    continue;
                all[piece[point]] += weight;
                of[(piece[point], bone)] = of.GetValueOrDefault((piece[point], bone)) + weight;
            }
        }

        return of.GroupBy(one => one.Key.Bone)
            .OrderBy(bone => bone.Key)
            .ToDictionary(bone => skin.Bones[bone.Key].Name, bone => bone.Max(one => one.Value / all[one.Key.Piece]));
    }

    /// <summary>The points that go with the dropped bones.</summary>
    private static bool[] Gone(
        PolygonMesh mesh,
        PolygonSkin skin,
        bool[] dropped,
        double share,
        CancellationToken cancellationToken
    )
    {
        bool[] gone = new bool[skin.Weights.Length];
        if (!dropped.Contains(true))
            return gone;
        int[] piece = mesh.PieceOfPoints(out int pieces);
        double[] all = new double[pieces];
        double[] theirs = new double[pieces];
        double[] of = new double[gone.Length];
        for (int point = 0; point < gone.Length; point++)
        {
            if ((point & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            foreach ((int bone, float weight) in PolygonSkin.Of(skin.Weights.Span[point]))
            {
                all[piece[point]] += weight;
                of[point] += dropped[bone] ? weight : 0;
            }

            theirs[piece[point]] += of[point];
        }

        for (int point = 0; point < gone.Length; point++)
            gone[point] = of[point] >= Stub || theirs[piece[point]] > share * all[piece[point]];
        return gone;
    }

    /// <summary>The bones as they are from now on, each point's weight on one that goes handed to its heir.</summary>
    private static PolygonSkin Handed(PolygonSkin skin, BonePlan plan)
    {
        var weights = new JointInfluences[skin.Weights.Length];
        var mix = new SkinMix();
        for (int point = 0; point < weights.Length; point++)
        {
            JointInfluences at = skin.Weights.Span[point];
            bool same = true;
            foreach ((int bone, float weight) in PolygonSkin.Of(at))
                same &= weight == 0 || plan.Stays[bone];
            if (same)
            {
                // Not reckoned anew, which could change a last bit.
                weights[point] = at with
                {
                    Joint0 = Number(at.Joint0),
                    Joint1 = Number(at.Joint1),
                    Joint2 = Number(at.Joint2),
                    Joint3 = Number(at.Joint3),
                };
                continue;
            }

            foreach ((int bone, float weight) in PolygonSkin.Of(at))
            {
                if (plan.HeirOf[bone] >= 0)
                    mix.Add((ushort)plan.HeirOf[bone], weight);
            }

            weights[point] = mix.Take();
        }

        return new PolygonSkin
        {
            Bones = plan.Bones,
            Armature = skin.Armature,
            Weights = weights,
        };

        ushort Number(ushort bone) => (ushort)Math.Max(0, plan.HeirOf[bone]);
    }
}

/// <summary>What <see cref="BonesStep"/> makes of some bones, told before any point is looked at.</summary>
[Experimental("DRMODEL001")]
internal sealed class BonePlan
{
    /// <summary>The bones afterwards.</summary>
    public required PolygonBone[] Bones { get; init; }

    /// <summary>For each bone of before whether it goes with what it carries.</summary>
    public required bool[] Dropped { get; init; }

    /// <summary>For each bone of before whether it is still there.</summary>
    public required bool[] Stays { get; init; }

    /// <summary>For each bone of before the number of the one that has its weight now, or -1 when none is left above it.</summary>
    public required int[] HeirOf { get; init; }

    /// <exception cref="BoneException">The step asks for what cannot be.</exception>
    public static BonePlan Of(IReadOnlyList<PolygonBone> bones, BonesStep step, int most)
    {
        int[] order = PolygonSkin.ParentsFirst(bones);
        string[] names = [.. bones.Select(bone => bone.Name)];
        bool[] stays = [.. bones.Select(_ => true)];
        bool[] dropped = TakeOut("drop", step.Drop);
        TakeOut("merge", step.Merge);
        if (!stays.Contains(true))
            throw new BoneException(step.Drop.Count > 0 ? "drop" : "merge", "no bone would be left");

        int[] numberOf = new int[bones.Count];
        var left = new List<PolygonBone>();
        for (int i = 0; i < numberOf.Length; i++)
        {
            numberOf[i] = left.Count;
            if (stays[i])
                left.Add(bones[i]);
        }

        int[] heirOf = new int[bones.Count];
        foreach (int bone in order)
        {
            int parent = bones[bone].Parent;
            heirOf[bone] =
                stays[bone] ? numberOf[bone]
                : parent < 0 ? -1
                : heirOf[parent];
        }

        for (int i = 0; i < numberOf.Length; i++)
        {
            if (stays[i])
                left[numberOf[i]] = bones[i] with { Parent = bones[i].Parent < 0 ? -1 : heirOf[bones[i].Parent] };
        }

        Rename(left, step.Rename);
        foreach ((string name, string parent) in step.Parent)
        {
            string place = $"parent.{name}";
            int bone = Find(left, name, place);
            left[bone] = left[bone] with { Parent = Find(left, parent, place) };
            if (PolygonSkin.ParentsFirst(left).Length < left.Count)
                throw new BoneException(place, $"'{parent}' hangs on it already");
        }

        for (int i = 0; i < step.Add.Count; i++)
        {
            (string name, string? parent, var at, var turn) = step.Add[i];
            if (left.Any(bone => bone.Name == name))
                throw new BoneException($"add[{i}].name", "a bone of this name is there already");
            left.Add(new PolygonBone(name, parent is null ? -1 : Find(left, parent, $"add[{i}].parent"), at, turn));
        }

        most = Math.Min(most, PolygonSkin.MostBones);
        if (left.Count > most)
            throw new BoneException("add", $"there would be {left.Count} bones, allowed are {most}");
        return new BonePlan
        {
            Bones = [.. left],
            Dropped = dropped,
            Stays = stays,
            HeirOf = heirOf,
        };

        bool[] TakeOut(string key, IReadOnlyList<string> asked)
        {
            bool[] goes = new bool[bones.Count];
            for (int i = 0; i < asked.Count; i++)
            {
                int bone = Array.IndexOf(names, asked[i]);
                if (bone < 0)
                    throw Unknown(asked[i], names, $"{key}[{i}]");
                if (!stays[bone])
                    throw new BoneException($"{key}[{i}]", "this bone is dropped already");
                goes[bone] = true;
            }

            foreach (int bone in order)
                goes[bone] |= stays[bone] && bones[bone].Parent >= 0 && goes[bones[bone].Parent];
            for (int bone = 0; bone < goes.Length; bone++)
                stays[bone] &= !goes[bone];
            return goes;
        }
    }

    private static void Rename(List<PolygonBone> bones, IReadOnlyList<KeyValuePair<string, string>> asked)
    {
        // All at once, so that two may change their names with each other.
        int[] at = new int[asked.Count];
        for (int i = 0; i < at.Length; i++)
        {
            at[i] = Find(bones, asked[i].Key, $"rename.{asked[i].Key}");
            if (Array.IndexOf(at, at[i]) < i)
                throw new BoneException($"rename.{asked[i].Key}", "this bone is renamed twice");
        }

        for (int i = 0; i < at.Length; i++)
            bones[at[i]] = bones[at[i]] with { Name = asked[i].Value };
        var names = new HashSet<string>(
            bones.Where((_, bone) => !at.Contains(bone)).Select(bone => bone.Name),
            StringComparer.Ordinal
        );
        foreach ((string from, string to) in asked)
        {
            if (!names.Add(to))
                throw new BoneException($"rename.{from}", $"a bone named '{to}' is there already");
        }
    }

    private static int Find(List<PolygonBone> bones, string name, string place)
    {
        int found = bones.FindIndex(bone => bone.Name == name);
        return found >= 0 ? found : throw Unknown(name, [.. bones.Select(bone => bone.Name)], place);
    }

    private static BoneException Unknown(string name, string[] names, string place) =>
        new(place, $"there is no bone named '{name}'; the nearest is '{FileNode.Nearest(name, names)}'");
}

/// <summary>A step asks bones for what cannot be; it never leaves the module.</summary>
/// <param name="place">The place in the step, as a path of its keys.</param>
/// <param name="message">What is wrong there.</param>
internal sealed class BoneException(string place, string message) : Exception(message)
{
    public string Place { get; } = place;
}
