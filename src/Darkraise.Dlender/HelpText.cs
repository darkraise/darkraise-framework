using System.Globalization;
using Darkraise.Models.Building;
using Darkraise.Models.Polygons;

namespace Darkraise.Dlender;

internal static class HelpText
{
    private const string MeshPage = "mesh";
    private const string AllPages = "all";

    // What an agent reads first: held short by a test.
    private const string Short = """
        dlender - makes, changes and animates 3D models for games from JSON files that are typed, and measures them

        dlender build <parts file>     a new model from shapes with a few numbers each, a figure or any object, as a GLB with a
                                       picture; held against reference pictures when the file names some
        dlender mesh <mesh file>       works on a finished model or a typed mesh: fewer triangles, normals, UVs, baked pictures,
                                       bones and weights, animations (typed, or of another file), pictures from any side; as GLB, FBX
        dlender look <pictures>        cuts a figure out of its reference pictures and measures it, before the first build
        dlender compare <model> …      holds any model against reference pictures
        dlender format <page> …        explains the parts file of build; dlender format mesh <page> … the mesh file. Both print a
                                       short page and a list of pages when none is named, and several pages at once
        dlender help <command> …       all options of build, mesh, look, compare or format, what each does
        dlender help answer            what the numbers of the answers mean

        Where to begin; what is named here is enough for most jobs, so read all of it in one call:
          a new object or figure       dlender format, then the pages of its shapes, as dlender format loft tube thickness
          a round hollow one, a pot    dlender format outlines: rings up the outside, over the rim, down the inside to the floor;
                                       as many points a ring as "columns", 24 to 48: with fewer it comes out lumpy; "steps": 1
                                       keeps the walls between the rings straight
          one thing in many sizes      dlender format named: names for what differs, then one build with --variant for each
          an animation, a clip         dlender format mesh typing animate ground check views: all that a clip needs, its call and
                                       its answer too, so help mesh and help answer can stay unread
          a model that is too heavy    dlender format mesh heavy
          a model that needs bones     dlender format mesh rig skeleton weights views
          repair of a parts file       dlender help build answer, then dlender build it --since last.json, each time: the answer
                                       has the gates that are missed, and the triangles of each part in "parts"; then the pages
                                       of those shapes. dlender format without a page, 19 KB, is needed only for "colours",
                                       "paint" and the keys that every part has, such as "colour" and "modifiers"

        Options most used:
          all     --since <file>: from the second call on only what changed is told, and all that is wrong
          build   --out <folder>, --only <part>, --strict, --zoom <view>:<left>,<top>,<right>,<bottom>
          mesh    --glb <file>, --fbx <file>, --clips <file>, --sheet <file> (all the file's "views" and moments in one PNG,
                  numbered), --picture <file> (a PNG for each of them)
          both    --set <name>=<value>: another value for a name of the file, which stays as it is; the page named explains names
          both    --variant <name>:<value>=<it>,…, often: several things of one file in one call; --seeds 1-8: draws of chance

        The answer is JSON. Exit code 0: the work was done, and "ok" says whether every gate holds. 1: a file is wrong. 2: the
        arguments are wrong. "errors" says what, and nothing is written then.
        """;

    private const string Look = """
        dlender look <views file> | front=<picture> left=<picture> back=<picture> right=<picture> name@<turn>=<picture>
            Cuts the figure out of each picture and measures it: box, middle, width row by row, colours, whether the
            views agree, and a "views" block to paste into a file.
            --views <views file> the same as the file named alone
            --height <metres>    how tall the figure is; gives pictures their scale (1.7)
            --rows <step>        print every so many rows (20)
            --zoom <view>:<left>,<top>,<right>,<bottom>
                                 an enlarged piece with the picture's columns above it, its rows beside it and the dots
                                 from the figure's middle below it; what is no figure is pink; may be given often
        """;

    private const string FormatOptions = """
        dlender format [<page> …] [mesh [<page> …]]
            Explains the parts file, that of dlender build: without a page an overview with a whole small figure, else the pages
            named, one after the other: of a shape, a modifier or a layer of paint, of the reference pictures (views), of the
            skeleton (rig), of how a part follows it (bones) or of how it walks (walk). Many pages end in what figures made with it
            have taught: read those of hair, strands, line and thickness before the first of such parts.
            mesh explains another file, that of dlender mesh. Behind it alone comes its short page, which names all others; pages
            named behind it are those of the mesh file, its steps and whole jobs; all prints every one of them, 50 KB. bones, views
            and rig are pages of both files, so dlender format bones mesh bones prints two.
        """;

    private const string Build = """
        dlender build <parts file>
            Makes the figure of a parts file: a GLB, its faults, a picture of it from five sides, and when the file names
            pictures its outlines and the sheet of compare. Counts the round in the folder of --out, keeps its parts file
            in rounds/, and says whether it is better or worse than the best round before that had the same pictures and the
            same things measured. In the answer "number" counts every build in the folder and names its file in rounds/, and
            the verdict names rounds by it; "tries" counts the rounds of the whole figure alone, or with --only those of
            this part. A round is better with no bad edge, then with fewer gates missed, then when all numbers together are nearer to their bars: one that looks
            better may be told worse, so look at the sheets too. The first round with paint, a face or a walk has none to be
            held against, and is told as the first with it. Of a part alone the outlines do not count.
            --only <part>        one part alone, counted by itself and without a bar for the outlines, the colours and, with
                                 --strict, the share of its surface that is copied; it gets no walk, so nothing is said
                                 about that; the face has its bar only when the part covers the face's box. A head built
                                 without its hair may miss that bar, and so says nothing of the figure. "ok" of a
                                 part is less than "ok" of the figure: build the whole figure too
            --zoom <view>:<left>,<top>,<right>,<bottom>
                                 a piece of the picture and beside it the same piece of the figure, enlarged and in
                                 colour, in columns and rows of the picture; may be given often
            --over <mean>        the bar for the mean of the outlines in percent (95); "ok" needs more than it;
                                 for a whole figure with pictures, not with --only
            --strict             also: at most 5 % of the triangles from raw points, 300 numbers for the shape of a part, 4000
                                 for the whole file, which are all it holds but those of paint, bones and walk: shapes,
                                 modifiers and guides, and a views block typed into it too, but not one in a file of its
                                 own; of a painted figure at most 5 % of its surface copied (picture, table), and
                                 1000 numbers for paint, bones and walk together. Every number typed counts, and every
                                 key that is one, as the rows and shares of a table are; words and colours do not
        """;

    private const string Compare = """
        dlender compare <model> --views <views file> | front=<picture> …
            Holds a model (GLB, glTF, OBJ, FBX) against the pictures: the outline of each view, where it is too wide or
            too narrow, faults of the mesh, and a sheet with reference, model and difference. Of a model that has
            colours it also tells how far each part's colour is from the picture's under the same dots; a model of one
            mesh is taken apart into its connected pieces for that (figure#1, figure#2, …). The first clip of a model
            that has one is looked at in 32 moments: torn edges, how far the lowest point is from the ground, and parts
            hidden at rest that come through the part that hides them. walk.png shows eight of them, from the front and
            from its own left side.
            --over <mean>        the bar for the mean of the outlines in percent (95); "ok" needs more than it
            --part <name>        only the parts of this name, without a bar for outlines and colours
            --face <view>:<left>,<top>,<right>,<bottom>
                                 where the face is, from left to right in dots from the figure's middle, what lies to
                                 the left of it in the picture below 0, from top to bottom in rows: every small field of
                                 the picture's face is looked for in the model, so that a face without its eyes is told.
                                 The number is the difference 95 of 100 fields stay under: one eye or a mouth alone can be
                                 missing and it still holds, and in a box with a side under 60 dots both eyes can, so read
                                 "worst" of "face" in the answer and look at the zoom
            --zoom <view>:<left>,<top>,<right>,<bottom>
                                 a piece of the picture and beside it the same piece of the model, enlarged and in
                                 colour, in columns and rows of the picture; may be given often
        """;

    private const string Mesh = """
        dlender mesh <mesh file>
            Works on a mesh that is there already, of any kind and with faces of any size: does the "steps" of the file in
            their order and writes what is asked for. Nothing is counted or judged. The file is JSON: points in metres with
            Z up, faces, materials, UV and colour layers, normals, marks on faces and empty nodes; or it names a finished
            model, a GLB, glTF, FBX or OBJ file.
            steps: soften (rounds the mesh), evenNormals, shade (darkens the colours by rays), reduce (fewer triangles), split
            (one thing out of a row), turn, weld (joins points), mend (closes holes, takes fins), turnOut (faces outwards),
            keep and bake (the look of the mesh as it was, as pictures for what became of it), unwrap (a place for every
            triangle on one sheet), place (height and floor); for a mesh with bones bones (drops, merges, renames and adds
            them), pose (bends the mesh), cut (takes pieces out), mark (marks faces for a later step), smooth (normals by
            angle) and backs (faces seen from behind get a twin); for a two-legged figure without bones skeleton (bones from
            joints marked on a picture that this command drew) and weights (finds which bone moves which point); for clips
            animate (a clip typed as a few poses, or one that is here already, as "use": idle, walk, run, jump, hit, slash,
            thrust or die), clip (one of another file, as it is or moved from another skeleton), ground (soles on the ground,
            standing feet held) and check (what is wrong with it). A view may show moments of a clip.
            dlender format mesh lists the pages that explain every key, how to mark a figure, how to type and move a clip, each
            of these jobs with a whole file.
            --out-mesh <file>    the mesh as a mesh file again, without steps
            --fbx <file>         the mesh with its layers, materials and nodes as FBX, Y up and in metres; one with bones brings
                                 its skeleton under an empty node, the weights, the bind pose and its clips
            --clips <file>       one FBX for each clip, with the skeleton alone, as Unity takes them: guard.fbx gives
                                 guard@walk.fbx for the clip walk
            --humanoid           with --clips: puts a speck of skin at each bone into them, which Unity needs for a Humanoid. Write
                                 each character files of its own, and import them there with that character's avatar (Copy From
                                 Other Avatar): made from the clip's own file, it lifts or sinks the feet a little, and
                                 files of another character by far more
            --glb <file>         the same as GLB, with the pictures of its materials in the file; corners that are alike share a
                                 vertex, and of the colour layers the first alone is written; with bones and clips
            --picture <file>     a PNG of it, seen from above at an angle; or one for each of the file's "views", from any side,
                                 with the view's name behind that of the file
            --sheet <file>       the same pictures on one PNG, in the order of the file and each with a number in its corner; "sheet"
                                 in the answer tells what each number is. For all moments of a clip at one look; it stands alone
                                 or beside --picture. A sheet has at most 1900 x 1900 dots, which takes 9 pictures of the usual
                                 size 512, 16 of 470 or 25 of 370; what does not fit goes on <file>-2.png and so on
            --colour <file>      the picture of its colours that the step bake makes, a PNG
            --normals <file>     its normal map, a PNG with green up, for tangents as MikkTSpace gives them
            --mask <file>        a PNG, white where the other two hold something
        """;

    // The option that all but mesh have.
    private const string Out = """
            --out <folder>       where files are written (dlender-out; for look dlender-look). In that of build lie the newest figure
                                 and its sheets, and the rounds with their parts files in rounds/. compare writes its sheets into
                                 dlender-out too: give it a folder of its own when those of the last build are still wanted
        """;

    // Several things of one file, of mesh and of build.
    private const string MeshVariants = """
            --variant <name>:<value>=<it>,<value>=<it>
                                 one of several things made of the file in one call, each with other values for the names under
                                 "named": --variant tall:high=2,wide=0.3 --variant low:high=0.5 --glb pot.glb --sheet pots.png
                                 writes pot-tall.glb, pot-low.glb and one sheet with all of them. Up to 64. Each has an entry in
                                 "variants" of the answer; --set is for all. When one fails, nothing is written.
                                 To measure and see several finished models in one call, name the path: a file with "named":
                                 { "file": "a.glb" }, "model": "=file" and views, and --variant slim:file=out/slim/doll.glb
            --seeds <first>-<last>
                                 the same for draws of chance: --seeds 1-8 --glb rock.glb --sheet rocks.png makes seed1 to seed8.
                                 As each is done, a line on the error output says so. Many shells give a call two minutes:
                                 start one that takes longer in the background, or with fewer
        """;

    private const string BuildVariants = """
            --variant <name>:<value>=<it>,<value>=<it>
                                 one of several figures made of the file in one call, each with other values for the names under
                                 "named": --variant slim:wide=14 --variant broad:wide=26,cloth=#AA5533. Up to 16. Each gets a
                                 folder of its name in that of --out and is a round of its own; variants.png in that of --out
                                 shows all at one scale, from the front and at 45°, with the numbers of "sheet" in the answer.
                                 "variants" there tells of each whether it is ok, the gates it misses, its verdict and its
                                 files. --set is for all. When one fails, nothing is written. Sizes in metres, open edges and
                                 a look from above come from one call of dlender mesh: see --variant in dlender help mesh
            --seeds <first>-<last>
                                 the same for draws of chance: --seeds 1-8 makes seed1 to seed8.
                                 As each is done, a line on the error output says so. A painted figure takes up to half a
                                 minute, and many shells give a call two: start more than four in the background
        """;

    // The option of the commands whose file may have a key named.
    private const string SetOption = """
            --set <name>=<value> another value for a name under "named" in the file, which stays as it is: --set wide=0.3 --set
                                 cloth=#AA5533. May be given often. A sum goes too, --set high==wide*2, and seed can always be
                                 set, for another draw of chance. dlender format named mesh named explains names, sums, chance
        """;

    // How a round of build with something set is built again.
    private const string SetRound = """
                                 A round keeps what was set as "set" in its line of rounds.jsonl. To build round 4 again, copy
                                 rounds/0004.json to where the parts file lies, for its pictures are looked for beside it, and
                                 give each value of that "set" again
        """;

    // The option that every command with an answer has.
    private const string SinceOption = """
            --since <file>       tells only what differs from the answer this file keeps, and then keeps the new one whole: name the
                                 same new file, as last.json, in every call of a job. The first call tells all, and so does one
                                 of another command or part. What is wrong is told each time, changed or not; "same" names
                                 what stayed as it was
        """;

    private const string FigureAnswers = """
        In the answer of build "parts" has the triangles and the typed numbers of each part: when "triangles", "partNumbers"
        or "fileNumbers" is missed, look there for the largest, and for one that has many for its size: its "steps" or
        "columns" may be too fine. "faults" are up to 12 places a view where the outline is off by most,
        and a finished figure still has some: work on them only while "outlineMean" is missed or a picture looks wrong. At the
        bottom of compare.png grey is where both are, red where the model alone is, too wide, blue where the picture alone is,
        too narrow, and a paler or darker box is a "leaveOut" of the views. When "groundGap" is missed, see whether each bone of
        a leg begins where the one above it ends.
        In the answer of build and compare "gates" are the numbers with their bars, and "notMeasured" says what has no
        number and why: "ok" says nothing about that; "model" there is what could not be read or drawn of a model, such as
        a missing picture. A colour's distance is that of CIELAB: 2 is hardly seen, 100 is
        white from black. "worst" of "colours" lists the parts that add most to it, not all; --only <part> tells those of
        one part, also where others hide it in the figure. compare.png and figure.png show a model in its colours when it
        has any, and compare.grey.png and figure.grey.png beside them its shape. "motion" is what the clip does, its places are those of the figure at
        rest: "poking" is a fault and has a bar, a part hidden at rest that comes out through the part that hides it, as a
        knee does through trousers; "sinking" is none, skin that goes into another part, as at the inside of a bent elbow.
        "specks" are small places where a part comes through another at rest, as the tip of a lock does that went through a
        collar: the part that comes through, the part round it, how large it is seen and from which turn, and where. They
        have no bar, and in hair some are meant: look at each with a zoom of the view whose turn is nearest, and at
        figure.png. A few dots mend one: end the part that comes through earlier, or bring it further under the other or
        out of it. "steps" are the seconds each step took.
        "badEdges" of build are those without exactly two faces, as "openEdges" of mesh are. "rawPercent" of "input" is the share of
        the triangles that come from points typed one by one; it has a bar only with --strict.
        """;

    private const string MeshAnswers = """
        In the answer "edges" are all its edges, "openEdges" those without exactly two faces, and "inward" is the share of
        the area that looks inwards: the last two are 0 on a mesh that is closed and seen from outside. "notes" tell what
        was left out, such as a picture that the model names and that is not there. A mesh with bones also has "bones", their
        names, and "unweighted", the number of points that none of them moves; after the step bones "carried" is the largest share
        each bone has of a piece. "clips" are its clips with their seconds and frames, and "checks" what the step check
        found in them.
        "from" and "to" are the two corners of its box, the least and the greatest x, y and z in metres, so the size is one less
        the other. "ok" says that the file was read and all was written, and nothing of how good the mesh or a clip is.
        With --variant or --seeds "variants" has an entry for each instead, with its "size" in x, y and z, what is wrong with it
        and its files; "files" beside it are the sheets.
        """;

    private const string SinceAnswers = """
        With --since:
        "since" names the input of the answer before, what was "set" for it, and under "variants" what each was given that is given
        something else now; or it says why all is told. "same" are the keys that
        did not change. In a list of names, or of sentences on faults, "new" are those that came, "gone" those that went and
        "still" the number of those that stayed; an entry of a list goes by its name, with "nth" 2 for the second of that name,
        and tells what changed in it.
        """;

    private const string Measures = """
        Measures: x in dots from the figure's middle towards its own left, y towards its back, r the picture's row,
        downwards. A turn is how far the viewer has walked round the figure: 0 front, 90 its own left side, 180 back,
        270 its right side.
        """;

    private const string ViewsFile = """
        The views file, whose keys dlender format views explains:
          { "metresPerDot": 0.0014, "groundRow": 1400, "distance": 8000, "eyeRow": 700,
            "front": { "picture": "front.png", "centre": 400, "turn": 0,
                       "fill": [[[10, 20], [14, 20], [12, 30]]], "cut": [], "leaveOut": [] } }
        fill adds areas to the figure the cut-out missed, cut takes areas away, leaveOut is not compared: polygons of
        [column, row] points. What the model has beyond a picture counts as too wide, unless leaveOut reaches out there; only
        below a picture that ends above groundRow, as a bust does, it does not count down to the ground.
        """;

    private const string Codes = """
        The answer is JSON. Exit code 0: the work was done, and "ok" says whether every gate holds. 1: a file is wrong.
        2: the arguments are wrong. "errors" says what.
        -1: dlender itself failed. It prints nothing; the error lies in the newest file of %LOCALAPPDATA%/dlender/crashes.
        """;

    private const string SeeAnswer = "dlender help answer tells what the numbers of the answer mean.";
    private const string Gap = "\n\n";

    /// <summary>What <c>dlender help</c> tells of, each with its text.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Topics = new Dictionary<string, string>
    {
        ["build"] =
            Build
            + "\n"
            + SetOption
            + "\n"
            + SetRound
            + "\n"
            + BuildVariants
            + "\n"
            + Out
            + "\n"
            + SinceOption
            + Gap
            + Measures
            + Gap
            + SeeAnswer,
        ["mesh"] = Mesh + "\n" + SetOption + "\n" + MeshVariants + "\n" + SinceOption + Gap + MeshAnswers,
        ["look"] = Look + "\n" + Out + "\n" + SinceOption + Gap + Measures + Gap + ViewsFile,
        ["compare"] = Compare + "\n" + Out + "\n" + SinceOption + Gap + Measures + Gap + ViewsFile + Gap + SeeAnswer,
        ["format"] = FormatOptions,
        ["answer"] =
            "Of build and compare:\n" + FigureAnswers + Gap + "Of mesh:\n" + MeshAnswers + Gap + SinceAnswers + Gap + Codes,
    };

    /// <summary>What <c>dlender help</c> prints: the short text, or all that is told of the commands named.</summary>
    /// <param name="args">All arguments: <c>help mesh</c>, or <c>mesh … --help</c>.</param>
    public static string Of(IReadOnlyList<string> args)
    {
        string[] topics = args is ["help", ..] ? [.. args.Skip(1).Where(arg => arg is not ("--help" or "-h"))] : [args[0]];
        // An option asks for help as such, whatever else was typed.
        if (args[0] != "help" && !Topics.ContainsKey(args[0]) || topics.Length == 0)
            return Short;
        if (topics.FirstOrDefault(topic => !Topics.ContainsKey(topic)) is string unknown)
            throw new ArgumentsException(
                $"there is no help on '{unknown}'; the nearest is '{Arguments.Nearest(unknown, Topics.Keys)}', and dlender format tells of shapes and steps"
            );
        return Join(topics.Distinct().Select(topic => Topics[topic]));
    }

    /// <summary>
    /// The text of <c>dlender format</c>: the overview, or the pages named. Those behind the word mesh are pages of the mesh file.
    /// </summary>
    public static string Format(IReadOnlyList<string> names)
    {
        if (names.Count == 0)
            return Overview();
        string[] ofParts = [.. names.TakeWhile(name => name != MeshPage).Distinct()];
        string[] ofMesh = [.. names.SkipWhile(name => name != MeshPage).Skip(1).Distinct()];
        bool isMesh = names.Contains(MeshPage);
        if (ofParts.FirstOrDefault(name => !FigureFormat.Names.Contains(name)) is string noPart)
            throw new ArgumentsException(
                PolygonFormat.Names.Contains(noPart)
                    ? $"'{noPart}' is a page of the mesh file: dlender format mesh {string.Join(' ', names.SkipWhile(name => name != noPart).Where(name => name != MeshPage))}"
                    : $"there is no page '{noPart}'; the nearest is '{Arguments.Nearest(noPart, [.. FigureFormat.Names, MeshPage])}', and dlender format lists all"
            );
        if (ofMesh.FirstOrDefault(name => name != AllPages && !PolygonFormat.Names.Contains(name)) is string noMesh)
            throw new ArgumentsException(
                FigureFormat.Names.Contains(noMesh)
                    ? $"'{noMesh}' is a page of the parts file, named before the word mesh: dlender format {noMesh}"
                    : $"the mesh file has no page '{noMesh}'; the nearest is '{Arguments.Nearest(noMesh, [.. PolygonFormat.Names, AllPages])}', and dlender format mesh lists all"
            );
        IEnumerable<string> mesh =
            !isMesh ? []
            : ofMesh.Length == 0 ? [PolygonFormat.Overview]
            : ofMesh.Contains(AllPages) ? [PolygonFormat.Page]
            : ofMesh.Select(PolygonFormat.PageOf);
        return Join(ofParts.Select(PartsPage).Concat(mesh));
    }

    /// <summary>A page of the parts file; one that the mesh file has too says so in its first line.</summary>
    private static string PartsPage(string name)
    {
        string page = FigureFormat.Page(name);
        int line = page.IndexOf('\n', StringComparison.Ordinal);
        return PolygonFormat.Names.Contains(name)
            ? $"{page[..line]} of the parts file; that of the mesh file: dlender format mesh {name}{page[line..]}"
            : page;
    }

    private static string Join(IEnumerable<string> texts) => string.Join(Environment.NewLine + Environment.NewLine, texts);

    private static string Overview()
    {
        FigureBars bars = FigureBars.Default;
        return FigureFormat.Overview
            + string.Create(
                CultureInfo.InvariantCulture,
                $"""

                "ok" of dlender build needs all of these; the answer gives each with its number:
                  no bad edge, at most {bars.Triangles} triangles, and with pictures a mean of the outlines over {bars.OutlineMean} %
                  (--over <mean> sets another bar);
                  of a painted figure with pictures its colours by part at most {bars.Colours} from the pictures', and where paint
                  says where the face is, the face at most {bars.Face};
                  of a figure that moves no torn edge, its lowest point at most {bars.GroundGap} mm from the ground and at most
                  {bars.PokingPercent} % of its surface come through other parts.
                  With --strict also: at most {bars.RawPercent} % of the triangles from raw points, at most {bars.PartNumbers} numbers
                  for the shape of a part and {bars.FileNumbers} for the whole file without paint, bones and walk; and of a
                  painted figure at most {bars.CopiedPercent} % of the surface copied by the layers picture and table, and
                  {bars.PaintRigNumbers} numbers for paint, bones and walk together.
                  A part alone (--only) has no bar for outlines, colours and what is copied, and no walk.
                dlender format <page> … prints the pages of shapes, modifiers or layers, or of views, rig, bones or walk, several at
                once: dlender format loft thickness hair. Another file, that of dlender mesh, changes finished models, gives them
                bones and animates them: dlender format mesh.
                """
            );
    }
}
