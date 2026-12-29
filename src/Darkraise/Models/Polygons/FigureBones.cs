using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Which bone of a two-legged figure is its hips, its left forearm and so on, by the names the usual skeletons have: Mixamo's and
/// those like it, Unity's, Unreal's, the Biped's of 3ds Max and those of figures built from a parts file.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class FigureBones
{
    public const string Hips = "Hips";
    public const string Neck = "Neck";
    public const string Head = "Head";
    public const string Shoulder = "Shoulder";
    public const string Arm = "Arm";
    public const string ForeArm = "ForeArm";
    public const string Hand = "Hand";
    public const string UpLeg = "UpLeg";
    public const string Leg = "Leg";
    public const string Foot = "Foot";
    public const string Toe = "ToeBase";

    /// <summary>The two sides, as they begin a role's name.</summary>
    public static readonly string[] Sides = ["Left", "Right"];

    /// <summary>The fingers, the thumb first.</summary>
    public static readonly string[] Fingers = ["Thumb", "Index", "Middle", "Ring", "Pinky"];

    // What the usual skeletons call them, without the side, in small letters and without anything between.
    private static readonly Dictionary<string, string> s_middle = new(StringComparer.Ordinal)
    {
        ["hips"] = Hips,
        ["pelvis"] = Hips,
        ["neck"] = Neck,
        ["neck1"] = Neck,
        ["head"] = Head,
    };

    private static readonly Dictionary<string, string> s_sided = new(StringComparer.Ordinal)
    {
        ["shoulder"] = Shoulder,
        ["clavicle"] = Shoulder,
        ["arm"] = Arm,
        ["upperarm"] = Arm,
        ["upper"] = Arm,
        ["forearm"] = ForeArm,
        ["lowerarm"] = ForeArm,
        ["lower"] = ForeArm,
        ["hand"] = Hand,
        ["upleg"] = UpLeg,
        ["upperleg"] = UpLeg,
        ["thigh"] = UpLeg,
        ["leg"] = Leg,
        ["lowerleg"] = Leg,
        ["calf"] = Leg,
        ["shin"] = Leg,
        ["foot"] = Foot,
        ["toebase"] = Toe,
        ["toes"] = Toe,
        ["ball"] = Toe,
        ["toe0"] = Toe,
    };

    // A figure without one of these cannot be moved as another is; the others are told and do without.
    private static readonly string[] s_needed =
    [
        Hips,
        Head,
        .. Sides.SelectMany(side => ((string[])[Arm, ForeArm, Hand, UpLeg, Leg, Foot]).Select(part => side + part)),
    ];

    // Each hangs on the one before, with others between them or not.
    private static readonly string[][] s_chains =
    [
        [UpLeg, Leg, Foot, Toe],
        [Arm, ForeArm, Hand],
        [Shoulder, Arm],
    ];

    private readonly Dictionary<string, int> _boneOf;

    private FigureBones(Dictionary<string, int> boneOf, int[] spine) => (_boneOf, Spine) = (boneOf, spine);

    /// <summary>The bones between the hips and the neck, or the head where there is none, from below; whatever they are called.</summary>
    public IReadOnlyList<int> Spine { get; }

    /// <summary>The bone of a role, or -1.</summary>
    public int this[string role] => _boneOf.GetValueOrDefault(role, -1);

    /// <summary>The roles that have a bone.</summary>
    public IReadOnlyCollection<string> Roles => _boneOf.Keys;

    /// <summary>How long a leg is from hip to knee to ankle at rest, the mean of both.</summary>
    public double LegOf(PolygonSkin skin)
    {
        return Sides.Average(side => Between(side + UpLeg, side + Leg) + Between(side + Leg, side + Foot));

        double Between(string from, string to) =>
            (new Double3(skin.Bones[this[to]].Place) - new Double3(skin.Bones[this[from]].Place)).Length();
    }

    /// <summary>Whether this is what a role is called, such as LeftForeArm.</summary>
    public static bool IsRole(string name) => RoleOf(name) == name;

    /// <summary>The role that a bone's name tells, or null.</summary>
    public static string? RoleOf(string name) => RoleOrRoot(name) is string role && !role.EndsWith('0') ? role : null;

    /// <summary>The side that a bone's name tells: 1 for the left, -1 for the right, 0 for none.</summary>
    public static int SideOf(string name)
    {
        string own = name[(name.LastIndexOf(':') + 1)..];
        var words = Words(own);
        foreach ((string word, string letter, int side) in ((string, string, int)[])[("left", "l", 1), ("right", "r", -1)])
        {
            if (
                own.Contains(word, StringComparison.OrdinalIgnoreCase)
                || (words.Count > 1 && (words[0] == letter || words[^1] == letter))
            )
                return side;
        }

        return RoleOf(name) is string role && Sides.FirstOrDefault(role.StartsWith) is string whose
            ? (whose == Sides[0] ? 1 : -1)
            : 0;
    }

    /// <summary>The same, and joint 0 of a finger for the first of those who count from there.</summary>
    private static string? RoleOrRoot(string name)
    {
        string own = name[(name.LastIndexOf(':') + 1)..];
        // Some exporters number the nodes behind their names: "Hand__33".
        if (own.LastIndexOf("__", StringComparison.Ordinal) is > 0 and var number && IsNumber(own.AsSpan(number + 2)))
            own = own[..number];
        // "Bip001 L Finger12": the third joint of the index finger, the thumb being 0 and a first joint having no number.
        if (
            own.StartsWith("Bip", StringComparison.Ordinal)
            && own.IndexOf(' ') is > 3 and var space
            && IsNumber(own.AsSpan(3, space - 3))
        )
        {
            own = own[(space + 1)..];
            if (own.Length is 9 or 10 && own[1..8] == " Finger" && IsNumber(own.AsSpan(8)))
                own =
                    $"{own[0]} {Fingers[Math.Min(own[8] - '0', Fingers.Length - 1)]} {(own.Length == 9 ? 1 : own[9] - '0' + 1)}";
        }

        var words = Words(own);
        int left = Side("left", "l");
        int right = Side("right", "r");
        if (left >= 0 && right >= 0)
            return null;
        int side = Math.Max(left, right);
        if (side >= 0)
            words.RemoveAt(side);
        string said = string.Concat(words);
        if (side < 0)
            return s_middle.GetValueOrDefault(said);
        string whose = Sides[left >= 0 ? 0 : 1];
        if (s_sided.TryGetValue(said, out string? part))
            return whose + part;
        // hand index 1, index 01, thumb proximal
        if (words.Count == 3 && words[0] == "hand")
            words.RemoveAt(0);
        if (words.Count != 2)
            return null;
        int finger = Array.FindIndex(Fingers, one => one.Equals(words[0], StringComparison.OrdinalIgnoreCase));
        if (words[0] == "little")
            finger = Fingers.Length - 1;
        int joint = words[1] switch
        {
            "1" or "proximal" => 1,
            "2" or "intermediate" => 2,
            "3" or "distal" => 3,
            "0" or "00" => 0,
            _ => -1,
        };
        return finger >= 0 && joint >= 0 ? $"{whose}Hand{Fingers[finger]}{joint}" : null;

        static bool IsNumber(ReadOnlySpan<char> text) => text.Length > 0 && !text.ContainsAnyExceptInRange('0', '9');

        // At either end alone: the "l" in "ball_leaf_l", not one in the middle of a name.
        int Side(string word, string letter) =>
            words.Count < 2 ? -1
            : words[0] == word || words[0] == letter ? 0
            : words[^1] == word || words[^1] == letter ? words.Count - 1
            : -1;
    }

    /// <summary>Counts the joints of a finger from 1; a joint 0 before three others is a bone of the palm.</summary>
    private static void FromOne(Dictionary<string, int> found)
    {
        foreach (string finger in Sides.SelectMany(side => Fingers.Select(finger => $"{side}{Hand}{finger}")))
        {
            if (!found.Remove(finger + "0", out int root) || found.ContainsKey(finger + "3"))
                continue;
            for (int joint = 3; joint > 1; joint--)
            {
                if (found.Remove($"{finger}{joint - 1}", out int bone))
                    found[$"{finger}{joint}"] = bone;
            }

            found[finger + "1"] = root;
        }
    }

    /// <summary>Finds them.</summary>
    /// <param name="skin">The bones.</param>
    /// <param name="whose">Whose they are, as messages say it: "the mesh" or "the clip".</param>
    /// <param name="given">Roles whose bone is said; they go before what names tell.</param>
    /// <param name="notes">Takes the roles that are missing and can be.</param>
    /// <exception cref="MalformedFileException">A limb is missing, two bones have one role, or a limb does not hang together.</exception>
    public static FigureBones Of(
        PolygonSkin skin,
        string whose,
        IReadOnlyDictionary<string, int>? given = null,
        List<string>? notes = null
    ) => Of(skin, whose, s_needed, given, notes);

    /// <summary>The legs alone, of a figure that may lack all else.</summary>
    /// <exception cref="MalformedFileException">As <see cref="Of(PolygonSkin, string, IReadOnlyDictionary{string, int}?, List{string}?)"/>.</exception>
    public static FigureBones Legs(PolygonSkin skin, IReadOnlyList<string> sides, IReadOnlyDictionary<string, int> given) =>
        Of(
            skin,
            "the mesh",
            [.. sides.SelectMany(side => ((string[])[UpLeg, Leg, Foot]).Select(part => side + part))],
            given,
            null
        );

    /// <summary>Roles with the names of their bones, as numbers.</summary>
    /// <exception cref="MalformedFileException">There is no such role or bone, or one of them comes twice.</exception>
    public static Dictionary<string, int> Given(PolygonSkin skin, IReadOnlyList<KeyValuePair<string, string>> named)
    {
        var given = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach ((string role, string name) in named)
        {
            int bone = skin.Number(name);
            if (!IsRole(role))
                throw new MalformedFileException($"'{FileNode.Cut(role)}' is nothing that a bone can be, as LeftFoot is");
            if (bone < 0)
                throw new MalformedFileException(
                    $"there is no bone '{FileNode.Cut(name)}'; the nearest is '{FileNode.Nearest(name, [.. skin.Bones.Select(one => one.Name)])}'"
                );
            if (given.ContainsValue(bone) || !given.TryAdd(role, bone))
                throw new MalformedFileException($"'bones' says twice what '{FileNode.Cut(name)}' or which one {role} is");
        }

        return given;
    }

    private static FigureBones Of(
        PolygonSkin skin,
        string whose,
        IReadOnlyList<string> needed,
        IReadOnlyDictionary<string, int>? given,
        List<string>? notes
    )
    {
        IReadOnlyList<PolygonBone> bones = skin.Bones;
        var found = new Dictionary<string, int>(given ?? new Dictionary<string, int>(), StringComparer.Ordinal);
        var taken = found.Values.ToHashSet();
        for (int bone = 0; bone < bones.Count; bone++)
        {
            if (taken.Contains(bone) || RoleOrRoot(bones[bone].Name) is not string role || given?.ContainsKey(role) == true)
                continue;
            if (!found.TryAdd(role, bone))
                throw new MalformedFileException(
                    $"{whose} has two bones that could be {role}, '{bones[found[role]].Name}' and '{bones[bone].Name}'; 'bones' has to say which it is"
                );
        }

        FromOne(found);
        string[] missing = [.. needed.Where(role => !found.ContainsKey(role))];
        if (missing.Length > 0)
            throw new MalformedFileException(
                $"no bone of {whose} is known as {string.Join(", ", missing)}; 'bones' can say which it is, and there are {ModelClips.Some([.. bones.Select(bone => bone.Name)])}"
            );
        foreach (string side in Sides)
        {
            foreach (string[] chain in s_chains)
            {
                int above = -1;
                foreach (string part in chain)
                {
                    if (!found.TryGetValue(side + part, out int bone))
                        continue;
                    if (above >= 0 && !IsUnder(bones, bone, above))
                        throw new MalformedFileException(
                            $"the bone '{bones[bone].Name}' of {whose}, its {side}{part}, does not hang on '{bones[above].Name}'"
                        );
                    above = bone;
                }
            }
        }

        string[] lacks = [.. Others().Where(role => !found.ContainsKey(role))];
        if (lacks.Length > 0)
            notes?.Add($"no bone of {whose} is known as {string.Join(", ", Short(lacks))}, so nothing moves as that");
        return new FigureBones(found, SpineOf(bones, found));

        static IEnumerable<string> Others() =>
            Sides
                .SelectMany(side => ((string[])[Shoulder, Toe]).Select(part => side + part))
                .Prepend(Neck)
                .Concat(
                    Sides.SelectMany(side =>
                        Fingers.SelectMany(finger =>
                            Enumerable
                                .Range(1, 3)
                                .Select(joint => string.Create(CultureInfo.InvariantCulture, $"{side}Hand{finger}{joint}"))
                        )
                    )
                );

        // Thirty names of a hand that has none say no more than one word does.
        static IEnumerable<string> Short(string[] roles)
        {
            foreach (string role in roles.Where(role => !role.Contains(Hand, StringComparison.Ordinal)))
                yield return role;
            foreach (string side in Sides)
            {
                string[] own = [.. roles.Where(role => role.StartsWith(side + Hand, StringComparison.Ordinal))];
                if (own.Length == 3 * Fingers.Length)
                    yield return $"a finger of the {side} hand".Replace(side, side.ToLowerInvariant(), StringComparison.Ordinal);
                else
                    foreach (string role in own)
                        yield return role;
            }
        }
    }

    private static int[] SpineOf(IReadOnlyList<PolygonBone> bones, Dictionary<string, int> found)
    {
        var above = new HashSet<int>();
        for (int at = found[Hips]; at >= 0 && above.Add(at); )
            at = bones[at].Parent;
        var spine = new List<int>();
        int top = found.TryGetValue(Neck, out int neck) ? neck : found[Head];
        for (int at = bones[top].Parent; at >= 0 && !above.Contains(at) && spine.Count < bones.Count; at = bones[at].Parent)
            spine.Add(at);
        spine.Reverse();
        return [.. spine];
    }

    internal static bool IsUnder(IReadOnlyList<PolygonBone> bones, int bone, int above)
    {
        int steps = 0;
        for (int at = bones[bone].Parent; at >= 0 && steps++ < bones.Count; at = bones[at].Parent)
        {
            if (at == above)
                return true;
        }

        return false;
    }

    /// <summary>The words of a name in small letters, numbers as they count: "LeftHandIndex1" and "index_01_l" alike.</summary>
    private static List<string> Words(string name)
    {
        var words = new List<string>();
        int from = 0;
        for (int at = 0; at <= name.Length; at++)
        {
            bool isEnd = at == name.Length || !char.IsLetterOrDigit(name[at]);
            bool isNext =
                !isEnd
                && at > from
                && (
                    char.IsDigit(name[at]) != char.IsDigit(name[at - 1])
                    || (char.IsUpper(name[at]) && !char.IsUpper(name[at - 1]))
                );
            if (!isEnd && !isNext)
                continue;
            if (at > from)
            {
                string word = name[from..at].ToLowerInvariant();
                words.Add(char.IsDigit(word[0]) && word.TrimStart('0') is { Length: > 0 } number ? number : word);
            }

            from = isEnd ? at + 1 : at;
        }

        return words;
    }
}
