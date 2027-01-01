using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Models.Building;
using Darkraise.Models.Polygons;
using Darkraise.Models.Rigging;

namespace Darkraise.Dlender;

/// <summary>What a command prints. Lengths are dots of the pictures unless the name says otherwise.</summary>
internal abstract class Answer
{
    /// <summary>The program's version and the commit it was built from.</summary>
    [JsonPropertyOrder(-9)]
    public string Dlender { get; } = Version;

    /// <summary>The program's version and the commit it was built from.</summary>
    internal static string Version { get; } =
        typeof(Answer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    [JsonPropertyOrder(-8)]
    public bool Ok { get; init; }

    /// <summary>With <c>--since</c>, why all is told; without it left out.</summary>
    [JsonPropertyOrder(-8)]
    public Raw? Since { get; set; }

    [JsonPropertyOrder(9)]
    public double? Seconds { get; set; }

    /// <summary>The seconds of each step.</summary>
    [JsonPropertyOrder(9)]
    public IReadOnlyDictionary<string, double>? Steps { get; init; }

    public abstract string ToJson();
}

internal sealed class Refusal : Answer
{
    public required IReadOnlyList<string> Errors { get; init; }

    public override string ToJson() => JsonSerializer.Serialize(this, AnswerJson.Plain.Refusal);
}

internal sealed class LookAnswer : Answer
{
    public required string ViewsHash { get; init; }

    /// <summary>The best outline mean the pictures allow, in percent.</summary>
    public required double Ceiling { get; init; }

    public required IReadOnlyList<OppositeAnswer> Opposites { get; init; }

    public required IReadOnlyList<string> Disagreements { get; init; }

    public required IReadOnlyList<PictureAnswer> Pictures { get; init; }

    /// <summary>The block to paste into a parts file or a file of its own.</summary>
    public required Raw Views { get; init; }

    public required IReadOnlyDictionary<string, string> Files { get; init; }

    public IReadOnlyList<string>? Notes { get; init; }

    public override string ToJson() => JsonSerializer.Serialize(this, AnswerJson.Plain.LookAnswer);
}

internal sealed record OppositeAnswer(string Views, double Share, double Ceiling);

internal sealed class PictureAnswer
{
    public required string View { get; init; }

    public required double Turn { get; init; }

    public required double Centre { get; init; }

    /// <summary>The picture's width and height.</summary>
    public required Raw Size { get; init; }

    /// <summary>The figure's first column, first row, last column and last row.</summary>
    public required Raw Box { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public required double HeightInMetres { get; init; }

    public required IReadOnlyList<string> Colours { get; init; }

    /// <summary>What the numbers of <see cref="Rows"/> count.</summary>
    public required string RowsCount { get; init; }

    /// <summary>For some rows, where the figure begins and ends: a pair for every stretch.</summary>
    public required IReadOnlyDictionary<string, Raw> Rows { get; init; }
}

/// <summary>What is said of a model, whether it was built here or not.</summary>
internal abstract class FigureAnswer : Answer
{
    [JsonPropertyOrder(-7)]
    public required IReadOnlyDictionary<string, FigureGate> Gates { get; init; }

    /// <summary>What was not measured, and why: <c>ok</c> says nothing about it.</summary>
    [JsonPropertyOrder(-7)]
    public required IReadOnlyDictionary<string, string> NotMeasured { get; init; }

    /// <summary>The mean of the views' outline agreement, in percent; missing without pictures, as all that needs them.</summary>
    [JsonPropertyOrder(-5)]
    public required double? Mean { get; init; }

    [JsonPropertyOrder(-5)]
    public required double? Ceiling { get; init; }

    [JsonPropertyOrder(-5)]
    public required string? ViewsHash { get; init; }

    [JsonPropertyOrder(-5)]
    public required IReadOnlyList<ViewAnswer>? Views { get; init; }

    [JsonPropertyOrder(-5)]
    public required ColoursAnswer? Colours { get; init; }

    [JsonPropertyOrder(-5)]
    public required FaceAnswer? Face { get; init; }

    /// <summary>What the model's clip does to it, or null when it has none.</summary>
    [JsonPropertyOrder(-5)]
    public required MotionAnswer? Motion { get; init; }

    /// <summary>Where a part comes through another at rest, or null when only one part was looked at.</summary>
    [JsonPropertyOrder(-5)]
    public required SpecksAnswer? Specks { get; init; }

    [JsonPropertyOrder(-5)]
    public required IReadOnlyList<string> MeshFaults { get; init; }

    [JsonPropertyOrder(-5)]
    public required int EmptyTriangles { get; init; }

    [JsonPropertyOrder(8)]
    public required IReadOnlyDictionary<string, string> Files { get; init; }
}

internal sealed class CompareAnswer : FigureAnswer
{
    /// <summary>The triangles of each part.</summary>
    public required IReadOnlyDictionary<string, int> Parts { get; init; }

    public override string ToJson() => JsonSerializer.Serialize(this, AnswerJson.Plain.CompareAnswer);
}

internal sealed class BuildAnswer : FigureAnswer
{
    /// <summary>What the round was, which is known once all is in place.</summary>
    [JsonPropertyOrder(-6)]
    public RoundAnswer? Round { get; set; }

    [JsonPropertyOrder(-6)]
    public required InputAnswer Input { get; init; }

    /// <summary>How a figure is painted: the sheet all its colours are on, and what was typed and copied for it.</summary>
    [JsonPropertyOrder(-5)]
    public required Raw? Paint { get; init; }

    /// <summary>The bones of a figure that has any, and what was typed for them.</summary>
    [JsonPropertyOrder(-5)]
    public required Raw? Rig { get; init; }

    /// <summary>The triangles of all parts: told of variants, of which many stand in one answer.</summary>
    [JsonIgnore]
    public int Triangles { get; init; }

    /// <summary>The triangles of each part and the numbers typed for it.</summary>
    public required IReadOnlyDictionary<string, Raw> Parts { get; init; }

    public override string ToJson() => JsonSerializer.Serialize(this, AnswerJson.Plain.BuildAnswer);
}

/// <summary>What <c>dlender build</c> has made of one file with several sets of values.</summary>
internal sealed class BuildVariantsAnswer : Answer
{
    public required IReadOnlyList<BuildVariantAnswer> Variants { get; init; }

    /// <summary>What was not measured, and why, of all variants alike or behind the name of one.</summary>
    public required IReadOnlyDictionary<string, string> NotMeasured { get; init; }

    /// <summary>What each number on the picture of all variants is.</summary>
    public required IReadOnlyDictionary<string, string> Sheet { get; init; }

    /// <summary>The files that belong to no variant.</summary>
    public required IReadOnlyDictionary<string, string> Files { get; init; }

    public override string ToJson() => JsonSerializer.Serialize(this, AnswerJson.Plain.BuildVariantsAnswer);
}

/// <param name="Name">What the variant is called.</param>
/// <param name="Ok">Whether it holds every gate.</param>
/// <param name="Gates">Those it misses, with number and bar.</param>
/// <param name="Round">Its round.</param>
/// <param name="Triangles">Its triangles.</param>
/// <param name="Files">Its files.</param>
internal sealed record BuildVariantAnswer(
    string Name,
    bool Ok,
    IReadOnlyDictionary<string, FigureGate> Gates,
    RoundAnswer Round,
    int Triangles,
    IReadOnlyDictionary<string, string> Files
);

/// <param name="Number">The round's number in its folder.</param>
/// <param name="Tries">How many rounds of the whole figure, or of this part alone, the folder holds.</param>
/// <param name="Verdict">Better or worse than the best round before, and in what.</param>
internal sealed record RoundAnswer(int Number, int Tries, string Verdict);

/// <param name="RawPercent">The share of the triangles that come from raw points.</param>
/// <param name="RawParts">The parts made of raw points.</param>
/// <param name="Numbers">The numbers typed for the shapes.</param>
/// <param name="MostNumbers">The part with the most numbers, and how many.</param>
internal sealed record InputAnswer(double RawPercent, IReadOnlyList<string> RawParts, int Numbers, string MostNumbers);

internal sealed record ViewAnswer(string View, double Agreement, long Extra, long Missing, IReadOnlyList<string> Faults);

/// <param name="Views">The mean difference of each view.</param>
/// <param name="Worst">The parts that add most to it, the worst first.</param>
internal sealed record ColoursAnswer(IReadOnlyDictionary<string, double> Views, IReadOnlyList<string> Worst);

/// <param name="Box">Where the face was looked for, as it is typed.</param>
/// <param name="Worst">The small fields the model has least of, the worst first.</param>
internal sealed record FaceAnswer(string Box, IReadOnlyList<string> Worst);

/// <param name="LongestStretch">How many times its length at rest the most drawn-out edge has.</param>
/// <param name="Torn">The parts with torn edges.</param>
/// <param name="LowestPoint">Between which heights above the ground the figure's lowest point goes, and when.</param>
/// <param name="Poking">The parts that come through others; missing when the model is one piece, as the next two.</param>
/// <param name="SinkingPercent">How much of the surface is inside other parts at the worst moment and was not at rest.</param>
/// <param name="Sinking">The parts that sink into others.</param>
internal sealed record MotionAnswer(
    double LongestStretch,
    IReadOnlyList<string> Torn,
    string LowestPoint,
    IReadOnlyList<string>? Poking,
    double? SinkingPercent,
    IReadOnlyList<string>? Sinking
);

/// <param name="Count">How many small places there are where a part comes through another.</param>
/// <param name="Worst">The largest of them, the largest first.</param>
internal sealed record SpecksAnswer(int Count, IReadOnlyList<string> Worst);

/// <param name="Name">The clip's name.</param>
/// <param name="Seconds">How long it is, from its first frame to its last.</param>
/// <param name="Frames">How many frames it has.</param>
internal sealed record ClipAnswer(string Name, double Seconds, int Frames);

/// <summary>What the step check found. Shares are 0 to 1, moments are seconds of the clip.</summary>
/// <param name="Clip">The clip's name.</param>
/// <param name="Seconds">How long it is.</param>
/// <param name="Speed">The speed that slides were measured by, in metres a second.</param>
/// <param name="Loop">Whether it runs round.</param>
/// <param name="Feet">Its feet.</param>
/// <param name="InTheAir">The longest time in which no foot stands, in seconds.</param>
/// <param name="Ground">How it stands on the ground.</param>
/// <param name="Torn">Edges of the skin that tear.</param>
/// <param name="Notes">What has to be known to read the numbers; left out when there is nothing.</param>
internal sealed record CheckAnswer(
    string Clip,
    double Seconds,
    double Speed,
    LoopAnswer Loop,
    IReadOnlyList<FootAnswer> Feet,
    double InTheAir,
    GroundAnswer Ground,
    TornAnswer Torn,
    IReadOnlyList<string>? Notes
)
{
    public static CheckAnswer Of(ClipCheck check)
    {
        MotionFaults skin = check.Skin;
        return new CheckAnswer(
            check.Clip.Name,
            Short(check.Clip.Seconds),
            Short(check.Feet.Speed),
            new LoopAnswer(check.Loop.IsClosed, Short(check.Loop.Ratio), check.Loop.Node),
            [
                .. check.Feet.Feet.Zip(
                    check.Standing.Feet,
                    (told, foot) =>
                        new FootAnswer(
                            told.Name,
                            Short(foot.Share),
                            [.. check.Standing.SpansOf(foot).Select(span => (double[])[Short(span.From), Short(span.To)])],
                            Short(told.MeanSlide),
                            Short(told.WorstSlide),
                            Short(told.WorstAt),
                            Short(foot.Strays)
                        )
                ),
            ],
            Short(check.Standing.LongestInTheAir),
            new GroundAnswer(
                Short(check.Feet.Depth),
                Short(check.Feet.Lift),
                Short(skin.Lowest.Metres),
                Short(skin.Lowest.Time),
                Short(skin.Highest.Metres),
                Short(skin.Highest.Time)
            ),
            skin.Torn.Count == 0
                ? new TornAnswer(0, Short(skin.LongestStretch), null, null)
                : new TornAnswer(skin.TornEdges, Short(skin.LongestStretch), check.TornAt, Short(skin.Torn[0].Time)),
            check.Notes.Count == 0 ? null : check.Notes
        );

        static double Short(double value) => double.IsFinite(value) ? Math.Round(value, 4) : 0;
    }
}

/// <param name="Closed">Whether the last frame is the first again.</param>
/// <param name="Seam">What jumps there, against the steps beside it.</param>
/// <param name="Bone">The bone that jumps most, or none.</param>
internal sealed record LoopAnswer(bool Closed, double Seam, string? Bone);

/// <param name="Bone">The foot's bone.</param>
/// <param name="Stands">Which share of the time it stands.</param>
/// <param name="From">From when to when.</param>
/// <param name="Slide">How far it slides meanwhile, on the mean of the time with a speed, else at the most.</param>
/// <param name="WorstSlide">The same for the worst two frames.</param>
/// <param name="WorstAt">When that is.</param>
/// <param name="Strays">How far it gets from where it came down at most, as a share of the height.</param>
internal sealed record FootAnswer(
    string Bone,
    double Stands,
    IReadOnlyList<double[]> From,
    double Slide,
    double WorstSlide,
    double WorstAt,
    double Strays
);

/// <param name="Depth">How far the lowest sole goes under the ground, as a share of the height.</param>
/// <param name="Lift">How far a standing foot hangs over it.</param>
/// <param name="Lowest">The lowest the figure's lowest point gets, in metres.</param>
/// <param name="LowestAt">When that is.</param>
/// <param name="Highest">The highest it gets.</param>
/// <param name="HighestAt">When that is.</param>
internal sealed record GroundAnswer(double Depth, double Lift, double Lowest, double LowestAt, double Highest, double HighestAt);

/// <param name="Edges">How many edges are torn at the worst moment.</param>
/// <param name="Stretch">How many times its length the most drawn-out edge has.</param>
/// <param name="Bone">The bone at the worst of them.</param>
/// <param name="At">When that is.</param>
internal sealed record TornAnswer(int Edges, double Stretch, string? Bone, double? At);

/// <summary>What <c>dlender mesh</c> has made.</summary>
internal sealed class MeshAnswer : Answer
{
    public required string Name { get; init; }

    public required int Points { get; init; }

    public required int Faces { get; init; }

    public required int Triangles { get; init; }

    /// <summary>The least and the greatest X, Y and Z, in metres.</summary>
    public required Raw From { get; init; }

    public required Raw To { get; init; }

    /// <summary>How large it is in X, Y and Z: told of variants, of which many stand in one answer.</summary>
    [JsonIgnore]
    public Vector3 Size { get; init; }

    public required int Edges { get; init; }

    /// <summary>The edges that have not exactly two faces: 0 on a closed mesh.</summary>
    public required int OpenEdges { get; init; }

    /// <summary>The share of the area that looks inwards, 0 to 1.</summary>
    public required double Inward { get; init; }

    /// <summary>The faces of each material.</summary>
    public required IReadOnlyDictionary<string, int> Materials { get; init; }

    /// <summary>The names of the empty nodes.</summary>
    public required IReadOnlyList<string> Nodes { get; init; }

    /// <summary>The names of the bones; left out for a mesh without any.</summary>
    public IReadOnlyList<string>? Bones { get; init; }

    /// <summary>How many points no bone moves; left out for a mesh without bones.</summary>
    public int? Unweighted { get; init; }

    /// <summary>Its clips; left out for a mesh without any.</summary>
    public IReadOnlyList<ClipAnswer>? Clips { get; init; }

    /// <summary>What the steps check have found; left out when there was none.</summary>
    public IReadOnlyList<CheckAnswer>? Checks { get; init; }

    /// <summary>After the step bones the largest share each bone has of the weight of a piece, 0 to 1.</summary>
    public IReadOnlyDictionary<string, double>? Carried { get; init; }

    /// <summary>What each number on the sheets is; left out without <c>--sheet</c>.</summary>
    public IReadOnlyDictionary<string, string>? Sheet { get; init; }

    public required IReadOnlyDictionary<string, string> Files { get; init; }

    /// <summary>What came out otherwise than the file asks for; left out when nothing did.</summary>
    public IReadOnlyList<string>? Notes { get; init; }

    public override string ToJson() => JsonSerializer.Serialize(this, AnswerJson.Plain.MeshAnswer);
}

/// <summary>What <c>dlender mesh</c> has made of one file with several sets of values.</summary>
internal sealed class MeshVariantsAnswer : Answer
{
    public required IReadOnlyList<MeshVariantAnswer> Variants { get; init; }

    /// <summary>What each number on the sheets is; left out without <c>--sheet</c>.</summary>
    public IReadOnlyDictionary<string, string>? Sheet { get; init; }

    /// <summary>The files that belong to no variant, the sheets; left out when there are none.</summary>
    public IReadOnlyDictionary<string, string>? Files { get; init; }

    public override string ToJson() => JsonSerializer.Serialize(this, AnswerJson.Plain.MeshVariantsAnswer);
}

/// <param name="Name">What the variant is called.</param>
/// <param name="Triangles">Its triangles.</param>
/// <param name="Size">How large it is in X, Y and Z, in metres.</param>
/// <param name="OpenEdges">The edges that have not exactly two faces.</param>
/// <param name="Inward">The share of the area that looks inwards, 0 to 1.</param>
/// <param name="Unweighted">How many points no bone moves; left out for a mesh without bones.</param>
/// <param name="Checks">What the steps check have found; left out when there was none.</param>
/// <param name="Notes">What came out otherwise than the file asks for; left out when nothing did.</param>
/// <param name="Files">Its files.</param>
internal sealed record MeshVariantAnswer(
    string Name,
    int Triangles,
    Raw Size,
    int OpenEdges,
    double Inward,
    int? Unweighted,
    IReadOnlyList<CheckAnswer>? Checks,
    IReadOnlyList<string>? Notes,
    IReadOnlyDictionary<string, string> Files
)
{
    public static MeshVariantAnswer Of(string name, MeshAnswer made, IReadOnlyDictionary<string, string> files) =>
        new(
            name,
            made.Triangles,
            MeshCommand.Place(made.Size),
            made.OpenEdges,
            made.Inward,
            made.Unweighted,
            made.Checks,
            made.Notes,
            files
        );
}

/// <summary>JSON put into the answer as it is, so that short lists stay on one line.</summary>
[JsonConverter(typeof(RawConverter))]
internal readonly record struct Raw(string Json)
{
    public static Raw Of(params ReadOnlySpan<double> numbers)
    {
        var texts = new string[numbers.Length];
        for (int i = 0; i < texts.Length; i++)
            texts[i] = Math.Round(numbers[i], 2).ToString(CultureInfo.InvariantCulture);
        return new Raw($"[{string.Join(", ", texts)}]");
    }

    public static Raw Of(IEnumerable<Raw> items) => new($"[{string.Join(", ", items.Select(item => item.Json))}]");
}

internal sealed class RawConverter : JsonConverter<Raw>
{
    public override Raw Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException();

    public override void Write(Utf8JsonWriter writer, Raw value, JsonSerializerOptions options) =>
        writer.WriteRawValue(value.Json);
}

[JsonSerializable(typeof(Refusal))]
[JsonSerializable(typeof(LookAnswer))]
[JsonSerializable(typeof(CompareAnswer))]
[JsonSerializable(typeof(BuildAnswer))]
[JsonSerializable(typeof(BuildVariantsAnswer))]
[JsonSerializable(typeof(MeshAnswer))]
[JsonSerializable(typeof(MeshVariantsAnswer))]
internal sealed partial class AnswerJson : JsonSerializerContext
{
    /// <summary>Indented, and with quotes and letters of any language as they are: it is read in a terminal, never in a page.</summary>
    public static AnswerJson Plain { get; } =
        new(
            new JsonSerializerOptions
            {
                WriteIndented = true,
                NewLine = "\n",
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }
        );
}
